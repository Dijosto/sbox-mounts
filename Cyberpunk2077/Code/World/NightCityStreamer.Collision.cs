namespace Cyberpunk2077;

/// <summary>
/// The game's own collision, built around the camera so the city can be walked. Each collision entry a sector places
/// is built once the camera is within its distance of it, and removed again once the camera is a little further out.
/// </summary>
/// <remarks>
/// Entries are read with their sector, but their meshes only once they're wanted, on worker threads. Shapes can only
/// be created on the main thread, nearest entry first within the frame budget; a collider is created in one go, so
/// entries are split across colliders of bounded cost.
/// </remarks>
public sealed partial class NightCityStreamer
{
	/// <summary>
	/// Meters from the camera the city's collision is built within, or the game's own distance for it where that's
	/// nearer. The game keeps some of it a few hundred meters out, more than walking needs and slow to build.
	/// </summary>
	[Property, Range( 25, 500 )]
	public float CollisionDistance { get; set; } = 100;

	/// <summary>
	/// Main thread cost a collider's shapes may add up to, roughly in microseconds: a box or sphere costs about 8, a
	/// convex hull 15, a triangle mesh 1 per triangle. A single larger mesh gets a collider of its own.
	/// </summary>
	const int ColliderCost = 4000;

	const int PrimitiveCost = 8;
	const int HullCost = 15;

	/// <summary>
	/// A collision entry of a built sector: whether it's wanted, its meshes as they're read, and its colliders as
	/// they're built.
	/// </summary>
	sealed class StreamedCollision( StreamedSector sector, CollisionEntry entry )
	{
		public readonly StreamedSector Sector = sector;
		public readonly CollisionEntry Entry = entry;
		public float Distance;
		public Task<Dictionary<(ulong Sector, ulong Hash), CollisionMesh>> Reading;
		public readonly List<GameObject> Colliders = [];
		public int NextShape;

		public bool IsBuilt => NextShape >= Entry.Shapes.Length;
	}

	/// <summary>
	/// Entries the camera is in range of, nearest first, as of the last decision.
	/// </summary>
	readonly List<StreamedCollision> _wantedCollision = [];

	/// <summary>
	/// Decide which entries are wanted, start reading their meshes, and remove the colliders of those the camera has
	/// left. Goes over the built sectors' entries.
	/// </summary>
	void UpdateWantedCollision()
	{
		_wantedCollision.Clear();
		var reading = 0;

		foreach ( var sector in _drawing )
		{
			foreach ( var collision in sector.Collision )
			{
				collision.Distance = collision.Entry.Bounds.ClosestPoint( _camera ).Distance( _camera );
				var range = MathF.Min( collision.Entry.StreamingDistance, CollisionDistance * RedSpace.MetersToInches );

				if ( collision.Distance <= range ) _wantedCollision.Add( collision );
				else if ( collision.Distance > range * UnloadMargin ) RemoveCollision( collision );

				if ( collision.Reading is { IsCompleted: false } ) reading++;
			}
		}

		_wantedCollision.Sort( static ( a, b ) => a.Distance.CompareTo( b.Distance ) );

		var cache = _mount.Collision;
		foreach ( var collision in _wantedCollision )
		{
			if ( reading >= MaxConcurrentReads ) break;
			if ( collision.Reading is not null || collision.IsBuilt ) continue;

			var entry = collision.Entry;
			collision.Reading = GameTask.RunInThreadAsync( () => entry.ReadMeshes( cache ) );
			reading++;
		}
	}

	/// <summary>
	/// Build the wanted entries whose meshes have been read, nearest first, as far as the frame allows.
	/// </summary>
	void BuildCollision()
	{
		foreach ( var collision in _wantedCollision )
		{
			if ( OutOfTime ) return;
			if ( collision.IsBuilt || collision.Reading is not { IsCompleted: true } reading || !collision.Sector.Root.IsValid() ) continue;

			if ( !reading.IsCompletedSuccessfully )
			{
				Log.Warning( reading.Exception?.InnerException ?? reading.Exception, $"Couldn't read collision in {collision.Sector.Sector.Source.Sector}" );
				collision.NextShape = collision.Entry.Shapes.Length;
				continue;
			}

			var shapes = collision.Entry.Shapes;
			while ( collision.NextShape < shapes.Length && !OutOfTime )
			{
				var first = collision.NextShape;
				var cost = 0;
				do cost += Cost( shapes[collision.NextShape++], reading.Result );
				while ( collision.NextShape < shapes.Length && cost + Cost( shapes[collision.NextShape], reading.Result ) <= ColliderCost );

				collision.Colliders.Add( WorldCollider.Create( collision.Sector.Root, new ArraySegment<CollisionShape>( shapes, first, collision.NextShape - first ), reading.Result ) );
			}

			// The colliders keep the meshes they use
			if ( collision.IsBuilt ) collision.Reading = null;
		}
	}

	static int Cost( in CollisionShape shape, Dictionary<(ulong Sector, ulong Hash), CollisionMesh> meshes ) => shape.Kind switch
	{
		CollisionShapeKind.Convex => HullCost,
		CollisionShapeKind.Mesh => meshes.GetValueOrDefault( shape.Mesh )?.Indices.Length / 3 ?? 0,
		_ => PrimitiveCost,
	};

	static void RemoveCollision( StreamedCollision collision )
	{
		foreach ( var collider in collision.Colliders )
			collider.Destroy();

		collision.Colliders.Clear();
		collision.Reading = null;
		collision.NextShape = 0;
	}
}
