using System.Diagnostics;
using System.Threading;

namespace RealVirtuality;

/// <summary>
/// Keeps collision resident around everything that can move. Each cell's mesh is assembled
/// on a worker, one cell at a time, and published as a child model of the scene.
/// </summary>
public sealed partial class RvWorldStreaming
{
	/// <summary>
	/// How long a cell whose collision failed to build is left alone.
	/// </summary>
	const double RetrySeconds = 5;

	/// <summary>
	/// A null piece marks a cell that is resident but has no static collision of its own.
	/// </summary>
	readonly Dictionary<Vector2Int, GameObject> collision = [];
	readonly HashSet<CollisionWindow.Interest> interests = [];
	readonly Dictionary<Vector2Int, long> failedAt = [];
	CollisionWindow collisionWindow;
	readonly HashSet<Vector2Int> solidCells = [];
	Vector2Int? partialCell;
	int nextResident;

	// The one cell being prepared on a worker.
	Task<(WorldCollisionLoader.Prepared Mesh, Exception Error)> preparing;
	WorldCollisionLoader preparingLoader;
	Vector2Int preparingKey;
	CancellationTokenSource preparationCancel;

	readonly record struct Motion( Vector3 Position, Vector2Int Direction );
	Dictionary<Component, Motion> lastMotion = [], currentMotion = [];

	void UpdateCollision( bool spawnOnly )
	{
		interests.Clear();
		currentMotion.Clear();

		if ( !spawnOnly )
		{
			foreach ( var player in Scene.GetAllComponents<PlayerController>() )
				TrackCollision( player );

			// A lamp post that hasn't been hit yet is a sleeping body. It needs nothing around it.
			foreach ( var body in Scene.GetAllComponents<Rigidbody>() )
			{
				if ( body.MotionEnabled && !(body.Sleeping && body.GameObject.Tags.Has( RvKnockablePost.Tag ) && body.GetComponent<RvKnockablePost>().IsValid()) )
					TrackCollision( body );
			}

			if ( !Application.IsDedicatedServer && Scene.Camera is { } camera )
				TrackCollision( camera );
		}

		if ( interests.Count == 0 )
		{
			var key = CellAt( Spawn + world.Origin );
			interests.Add( new( key, key ) );
		}

		(lastMotion, currentMotion) = (currentMotion, lastMotion);

		collisionWindow ??= new CollisionWindow( solidCells, HasCollision, ActivateCollision, RetireCollision );
		collisionWindow.Tick( interests );
		if ( partialCell is { } stale && !collisionWindow.Wants( stale ) )
			RetireCollision( stale );

		if ( preparing is not null && !collisionWindow.Wants( preparingKey ) )
		{
			preparationCancel.Cancel();
			if ( preparing.IsCompleted )
				ClearPreparation();
		}
	}

	/// <summary>
	/// Registers interest in the cell something is in, and the one it is about to enter.
	/// </summary>
	void TrackCollision( Component source )
	{
		var position = MapPosition( source.WorldPosition );
		var cell = CellAt( position );

		Vector2Int direction = default;
		if ( lastMotion.TryGetValue( source, out var last ) )
		{
			float dx = last.Position.y - position.y, dy = position.x - last.Position.x;
			direction = new( dx == 0 ? last.Direction.x : Math.Sign( dx ), dy == 0 ? last.Direction.y : Math.Sign( dy ) );
		}

		currentMotion[source] = new( position, direction );

		// In the last quarter of a cell, start filling the next neighborhood.
		static int Lead( float fraction, int sign ) =>
			(sign > 0 && fraction >= 0.75f) || (sign < 0 && fraction <= 0.25f) ? sign : 0;

		var ahead = new Vector2Int(
			cell.x + Lead( -position.y / CellSize - cell.x, direction.x ),
			cell.y + Lead( position.x / CellSize - cell.y, direction.y ) );

		interests.Add( new( cell, ahead ) );
	}

	bool HasStaticCollision( Vector2Int key ) => world.Cells.TryGetValue( (key.x, key.y), out var cell ) && cell.MayHaveCollision;

	bool HasLadders( Vector2Int key ) => world.LadderCells.ContainsKey( (key.x, key.y) );

	bool HasCollision( Vector2Int key ) => HasStaticCollision( key ) || HasLadders( key ) || residents.ContainsKey( key );

	CollisionWindow.Activation ActivateCollision( Vector2Int key )
	{
		if ( failedAt.TryGetValue( key, out var stamp ) && Stopwatch.GetElapsedTime( stamp ).TotalSeconds < RetrySeconds )
			return CollisionWindow.Activation.RetryLater;

		if ( partialCell is { } previous )
		{
			if ( previous == key )
				return ActivateResidentSlice( key );
			RetireCollision( previous );
		}

		Model model = null;
		if ( HasStaticCollision( key ) )
		{
			try
			{
				var state = PrepareCollision( key, out model );
				if ( state != CollisionWindow.Activation.Ready )
					return state;
			}
			catch ( Exception e )
			{
				failedAt[key] = Stopwatch.GetTimestamp();
				Log.Warning( $"Collision {ScenePath} cell {key} failed: {e.GetBaseException().Message}" );
				return CollisionWindow.Activation.RetryLater;
			}
		}

		GameObject piece = null;
		if ( model.IsValid() && !model.IsError && model.Physics is not null )
		{
			piece = new GameObject( GameObject, false, $"Collision {key.x} {key.y}" );
			// Every peer streams its own collision, and none of it belongs in a saved scene.
			piece.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
			var collider = piece.AddComponent<ModelCollider>();
			collider.Static = true;
			collider.Model = model;
			piece.Enabled = true;
		}

		if ( world.LadderCells.TryGetValue( (key.x, key.y), out var ladders ) && ladders.Count > 0 )
		{
			if ( piece is null )
			{
				piece = new GameObject( GameObject, false, $"Collision {key.x} {key.y}" );
				piece.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
			}

			foreach ( var ladder in ladders )
			{
				var volume = new GameObject( piece, true, "Ladder" );
				volume.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
				volume.WorldPosition = ladder.Center;
				volume.WorldRotation = ladder.Rotation;
				volume.Tags.Add( "ladder" );

				var box = volume.AddComponent<BoxCollider>();
				box.IsTrigger = true;
				box.Static = true;
				box.Scale = new Vector3( 24f, 36f, ladder.Height + 16f );
			}

			piece.Enabled = true;
		}

		collision.Add( key, piece );
		failedAt.Remove( key );
		partialCell = key;
		nextResident = 0;
		return ActivateResidentSlice( key );
	}

	CollisionWindow.Activation ActivateResidentSlice( Vector2Int key )
	{
		var start = Stopwatch.GetTimestamp();
		int count = 0;
		if ( residents.TryGetValue( key, out var props ) )
		{
			while ( nextResident < props.Count )
			{
				var prop = props[nextResident];
				if ( prop.IsValid() )
				{
					if ( prop is RvStaticBuilding && !AdvanceBuilding( prop.StreamModel ) )
						return CollisionWindow.Activation.Pending;
					prop.SetSolid( true );
				}
				nextResident++;
				if ( ++count >= 3 || Stopwatch.GetElapsedTime( start ).TotalMilliseconds >= 2 )
					break;
			}
			if ( nextResident < props.Count )
				return CollisionWindow.Activation.Pending;
		}

		solidCells.Add( key );
		partialCell = null;
		return CollisionWindow.Activation.Ready;
	}

	/// <summary>
	/// Advances the build of one cell's collision model. Only one cell is prepared at a time,
	/// so asking for a different one cancels whatever is in flight.
	/// </summary>
	CollisionWindow.Activation PrepareCollision( Vector2Int key, out Model model )
	{
		model = null;

		if ( preparing is not null )
		{
			if ( key != preparingKey )
				preparationCancel.Cancel();

			if ( !preparing.IsCompleted )
				return CollisionWindow.Activation.Pending;

			try
			{
				if ( key == preparingKey && !preparationCancel.IsCancellationRequested && !preparing.IsCanceled )
				{
					var result = preparing.Result;
					if ( result.Error is not null )
						throw new InvalidOperationException( "Collision preparation failed.", result.Error );

					// The mount was reloaded while the worker ran.
					if ( MountUtility.FindLoader( preparingLoader.Path ) != preparingLoader )
						return CollisionWindow.Activation.Pending;

					model = preparingLoader.Publish( result.Mesh );
					if ( !model.IsValid() || model.IsError )
						throw new InvalidOperationException( "Could not publish collision model." );

					return CollisionWindow.Activation.Ready;
				}
			}
			finally
			{
				ClearPreparation();
			}
		}

		var path = $"{ScenePath}/cell_{key.x}_{key.y}.vmdl";
		var resource = MountUtility.FindLoader( path ) as WorldCollisionLoader
			?? throw new InvalidOperationException( $"Missing collision loader {path}" );

		if ( resource.Built.IsValid() && !resource.Built.IsError )
		{
			model = resource.Built;
			return CollisionWindow.Activation.Ready;
		}

		preparationCancel = new CancellationTokenSource();
		preparingKey = key;
		preparingLoader = resource;
		preparing = PrepareOnWorker( resource, world, preparationCancel.Token );
		return CollisionWindow.Activation.Pending;
	}

	static async Task<(WorldCollisionLoader.Prepared Mesh, Exception Error)> PrepareOnWorker(
		WorldCollisionLoader resource, WorldPlacements placements, CancellationToken token )
	{
		// A disabled scene may discard this task. Keep errors as results until the owner polls.
		try
		{
			return (await GameTask.RunInThreadAsync( () => resource.Prepare( placements, token ) ), null);
		}
		catch ( Exception error )
		{
			return (null, error);
		}
	}

	void ClearPreparation()
	{
		preparing = null;
		preparingLoader = null;
		preparationCancel?.Dispose();
		preparationCancel = null;
	}

	void RetireCollision( Vector2Int key )
	{
		collision[key]?.Destroy();
		collision.Remove( key );
		solidCells.Remove( key );
		if ( partialCell == key )
			partialCell = null;
		if ( residents.TryGetValue( key, out var props ) )
			foreach ( var prop in props )
				if ( prop.IsValid() ) prop.SetSolid( false );
	}

	void ReleaseCollision()
	{
		foreach ( var piece in collision.Values )
			piece?.Destroy();

		collision.Clear();
		solidCells.Clear();
		partialCell = null;
		collisionWindow = null;
		preparationCancel?.Cancel();
		ClearPreparation();
		failedAt.Clear();
		lastMotion.Clear();
		currentMotion.Clear();
	}
}
