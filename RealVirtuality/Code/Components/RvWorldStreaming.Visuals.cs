using System.Diagnostics;

namespace RealVirtuality;

/// <summary>
/// Draws the cells within the draw distance of the camera. Cells are filled and emptied a little
/// at a time, so crossing a boundary never stalls a frame.
/// </summary>
public sealed partial class RvWorldStreaming
{
	/// <summary>
	/// How long each frame may spend planning, filling and emptying cells.
	/// </summary>
	const double FrameBudgetMilliseconds = 4;

	/// <summary>
	/// Placements handled between two checks of the frame budget.
	/// </summary>
	const int InstanceChunk = 32;

	/// <summary>
	/// Queued cells whose textures are decoded ahead of the one being filled.
	/// </summary>
	const int WarmAhead = 4;

	/// <summary>
	/// A prop is batched once a cell has this many of it, or its wider region repeats it.
	/// </summary>
	const int MinBatchInstances = 3;

	sealed class VisualCell
	{
		public readonly List<SceneObject> Objects = [];
		public readonly List<int> Batches = [];
	}

	readonly Dictionary<Vector2Int, VisualCell> visible = [];
	readonly Dictionary<int, PlacementBatch> batches = [];
	readonly HashSet<PlacementBatch> dirtyBatches = [];
	readonly Queue<Vector2Int> pending = [];
	readonly Queue<Vector2Int> removals = [];

	void FlushDirtyBatches( long? frameStart = null )
	{
		while ( dirtyBatches.Count > 0 )
		{
			if ( frameStart.HasValue && Stopwatch.GetElapsedTime( frameStart.Value ).TotalMilliseconds >= FrameBudgetMilliseconds )
				return;
			var batch = dirtyBatches.First();
			dirtyBatches.Remove( batch );
			batch.Publish();
		}
	}

	// The cell being filled or emptied, resumed across frames.
	IEnumerator<bool> work;
	Vector2Int workKey;
	bool removing;

	Vector3? lastEye;
	float lastDistance;

	/// <summary>
	/// Models whose textures have been sent to the workers.
	/// </summary>
	readonly HashSet<int> warmed = [];

	/// <summary>
	/// Missing cells in range, sorted nearest first. Kept between replans.
	/// </summary>
	readonly List<(float Distance, Vector2Int Key)> nearby = [];

	/// <summary>
	/// Where the main view is, for the batches' range culling.
	/// </summary>
	internal Vector3 ViewPosition { get; private set; }

	/// <summary>
	/// How far around a still picture's viewpoint the island is filled in, in metres. The haze hides what lies beyond.
	/// </summary>
	const float StillRange = 700;

	/// <summary>
	/// Set while cells are filled for a still picture, which has no later frame in which a worker could finish.
	/// </summary>
	bool immediate;

	/// <summary>
	/// Fill everything around a viewpoint before returning, however long that takes.
	/// </summary>
	void FillVisualsNow( Vector3 eye )
	{
		ViewPosition = eye;
		lastEye = MapPosition( eye ).WithZ( 0 );
		lastDistance = DrawRange;

		immediate = true;
		try
		{
			PlanVisuals( lastEye.Value, Math.Min( DrawRange, StillRange * RvUtility.Inches ) );
			while ( work is not null || StartNextCell() )
			{
				if ( work is null )
					continue;

				while ( work.MoveNext() )
				{
				}

				work.Dispose();
				work = null;
			}
		}
		finally
		{
			FlushDirtyBatches();
			immediate = false;
		}
	}

	void UpdateVisuals( Vector3 eye )
	{
		var start = Stopwatch.GetTimestamp();
		ViewPosition = eye;

		var position = MapPosition( eye ).WithZ( 0 );
		float range = DrawRange;

		// Replan once the view has moved a quarter of a cell.
		if ( lastEye is null || lastEye.Value.DistanceSquared( position ) > CellSize * CellSize / 16 || range != lastDistance )
		{
			lastEye = position;
			lastDistance = range;
			PlanVisuals( position, range );
		}

		// Finish last frame's deferred publications before producing more edits.
		FlushDirtyBatches( start );
		if ( Stopwatch.GetElapsedTime( start ).TotalMilliseconds < FrameBudgetMilliseconds )
			AdvanceBuildingPrefetch();

		// The same deadline covers queue planning, activation, retirement and batch publication.
		while ( Stopwatch.GetElapsedTime( start ).TotalMilliseconds < FrameBudgetMilliseconds )
		{
			if ( work is null && !StartNextCell() )
				break;

			if ( work is null )
				continue;

			if ( work.MoveNext() )
			{
				// The cell is waiting on a worker. Nothing more can be done for it this frame.
				if ( !work.Current )
					break;

				continue;
			}

			work.Dispose();
			work = null;

			// The view may have come back while the cell was being emptied.
			if ( removing && DistanceSquared( workKey, lastEye.Value ) <= range * range )
				pending.Enqueue( workKey );
		}

		FlushDirtyBatches( start );
	}

	/// <summary>
	/// Queue the cells that left the draw distance for removal, and the missing ones nearest first.
	/// </summary>
	void PlanVisuals( Vector3 position, float range )
	{
		removals.Clear();
		foreach ( var key in visible.Keys )
		{
			// Keep cells a little past the range, so a view on the edge doesn't thrash them.
			if ( DistanceSquared( key, position ) <= (range + CellSize) * (range + CellSize) )
				continue;

			if ( work is not null && workKey == key )
			{
				// The cell is still being filled. Turn around and empty it instead.
				if ( removing )
					continue;

				work.Dispose();
				removing = true;
				work = RemoveVisuals( key ).GetEnumerator();
				continue;
			}

			removals.Enqueue( key );
		}

		pending.Clear();
		nearby.Clear();
		var center = CellAt( position );
		int radius = (int)Math.Ceiling( range / CellSize ) + 1;
		var warmRange = range + CellSize;
		buildingCandidates.Clear();

		for ( int y = center.y - radius; y <= center.y + radius; y++ )
			for ( int x = center.x - radius; x <= center.x + radius; x++ )
			{
				var key = new Vector2Int( x, y );
				if ( visible.ContainsKey( key ) || !world.Cells.ContainsKey( (x, y) ) )
					continue;

				float distance = DistanceSquared( key, position );
				if ( !immediate && distance <= warmRange * warmRange && buildingPaths.ContainsKey( key ) && !preparedBuildingCells.Contains( key ) )
					buildingCandidates.Add( (distance, key) );
				if ( distance <= range * range )
					nearby.Add( (distance, key) );
			}

		buildingCandidates.Sort( ( a, b ) => a.Distance.CompareTo( b.Distance ) );
		upcomingBuildings.Clear();
		foreach ( var cell in buildingCandidates )
			upcomingBuildings.Enqueue( cell.Key );

		nearby.Sort( ( a, b ) => a.Distance.CompareTo( b.Distance ) );
		foreach ( var item in nearby )
			pending.Enqueue( item.Key );
	}

	/// <summary>
	/// Begin emptying or filling the next cell, alternating between the two while both are queued
	/// so new cells keep appearing as old ones go. False when there is nothing left to do.
	/// </summary>
	bool StartNextCell()
	{
		if ( removals.Count > 0 && (!removing || pending.Count == 0) )
		{
			removing = true;
			workKey = removals.Dequeue();
			work = RemoveVisuals( workKey ).GetEnumerator();
			return true;
		}

		if ( !pending.TryDequeue( out workKey ) )
			return false;

		// A cell can be queued twice across replans.
		if ( visible.ContainsKey( workKey ) )
			return true;

		removing = false;
		var cell = new VisualCell();
		visible.Add( workKey, cell );
		work = AddVisuals( workKey, cell ).GetEnumerator();

		if ( immediate )
			return true;

		Warm( workKey );
		int ahead = 0;
		foreach ( var key in pending )
		{
			if ( ahead++ == WarmAhead )
				break;
			Warm( key );
		}

		return true;
	}

	/// <summary>
	/// Send the textures of a cell's models to the workers, so they are decoded by the time the cell is filled.
	/// </summary>
	void Warm( Vector2Int key )
	{
		if ( !world.Cells.TryGetValue( (key.x, key.y), out var cell ) )
			return;

		foreach ( var (modelIndex, _) in cell.VisualGroups )
			if ( warmed.Add( modelIndex ) )
				loader.WarmModel( world.Field.Models[modelIndex] );
	}

	IEnumerable<bool> AddVisuals( Vector2Int key, VisualCell cell )
	{
		foreach ( var (modelIndex, members) in world.Cells[(key.x, key.y)].VisualGroups )
		{
			var shape = world.Shapes[modelIndex];

			batches.TryGetValue( modelIndex, out var batch );

			// A model seen for the first time waits for its textures to be decoded off this thread.
			if ( batch is null && !immediate )
			{
				var warm = loader.WarmModel( world.Field.Models[modelIndex] );
				while ( !warm.IsCompleted )
					yield return false;
			}

			var model = batch?.InstanceModel ?? Model.Load( loader.PlacedModelPath( world.Field.Models[modelIndex] ) );
			yield return true;

			if ( !model.IsValid() || model.IsError )
				continue;

			// Vegetation is always batched. Other models are batched where they repeat,
			// as long as nothing in them needs sorting for alpha blending.
			bool repeats = members.Length >= MinBatchInstances || world.RepeatsInRegion( key, modelIndex );
			bool instanced = shape.Vegetation || (repeats
				&& (batch is not null || model.MeshInfo.Meshes.All( mesh => mesh.DrawCalls.All( draw => !draw.AlphaBlended ) )));

			var instances = instanced ? new Transform[members.Length] : null;
			var instanceBounds = instanced ? new BBox[members.Length] : null;
			var local = model.Bounds;
			BBox bounds = default;
			BBox origins = default;
			bool collectOrigins = instanced && shape.Vegetation && members.Length >= PlacementBatch.MinRangeCullInstances;

			for ( int i = 0; i < members.Length; i++ )
			{
				var transform = WorldTransform.ToWorld( world.TransformOf( world.Field.Objects[members[i]] ) );
				if ( instanced )
				{
					instances[i] = transform;
					instanceBounds[i] = local.Transform( transform );
					bounds = i == 0 ? instanceBounds[i] : bounds.AddBBox( instanceBounds[i] );
					if ( collectOrigins )
						origins = i == 0 ? new BBox( transform.Position, transform.Position ) : origins.AddPoint( transform.Position );
				}
				else
				{
					var placed = new SceneObject( Scene.SceneWorld, model, transform );
					cell.Objects.Add( placed );
				}

				if ( !instanced || (i + 1) % InstanceChunk == 0 )
					yield return true;
			}

			if ( instanced )
			{
				yield return true;

				// PlacementBatch culls its 4x4 regions before collecting visible instances.
				// Submit each surviving LOD together across all resident regions.
				if ( batch is null )
					batches.Add( modelIndex, batch = new PlacementBatch( Scene.SceneWorld, model, this, shape.Vegetation ) );

				batch.SetCell( key, instances, instanceBounds, bounds, origins, deferPublish: true );
				dirtyBatches.Add( batch );
				cell.Batches.Add( modelIndex );
			}

			yield return true;
		}

		foreach ( var step in RefreshVisualResidents( key, true ) )
			yield return step;
	}

	IEnumerable<bool> RemoveVisuals( Vector2Int key )
	{
		var cell = visible[key];
		foreach ( var step in RefreshVisualResidents( key, false ) )
			yield return step;

		yield return true;

		while ( cell.Objects.Count > 0 )
		{
			cell.Objects[^1].Delete();
			cell.Objects.RemoveAt( cell.Objects.Count - 1 );
			yield return true;
		}

		foreach ( var id in cell.Batches )
		{
			var batch = batches[id];
			if ( !batch.RemoveCell( key, deferPublish: true ) )
			{
				// That was the batch's last cell.
				dirtyBatches.Remove( batch );
				batch.Release();
				batches.Remove( id );
			}
			else
			{
				dirtyBatches.Add( batch );
			}

			yield return true;
		}

		visible.Remove( key );
	}

	/// <summary>
	/// Show or hide a cell's props one per step. A prop may disappear while the iterator
	/// is waiting for its model to finish preparing.
	/// </summary>
	IEnumerable<bool> RefreshVisualResidents( Vector2Int key, bool draw )
	{
		if ( !residents.TryGetValue( key, out var props ) )
			yield break;

		foreach ( var prop in props.ToArray() )
		{
			if ( draw && !immediate && prop.IsValid() && prop is RvStaticBuilding )
			{
				while ( !AdvanceBuilding( prop.StreamModel ) )
					yield return false;
			}
			if ( prop.IsValid() )
				prop.SetVisual( draw );

			yield return true;
		}
	}

	void ReleaseVisuals()
	{
		foreach ( var cell in visible.Values )
		{
			foreach ( var placed in cell.Objects )
				placed.Delete();
		}

		foreach ( var batch in batches.Values )
			batch.Release();

		batches.Clear();
		work?.Dispose();
		work = null;
		removals.Clear();
		pending.Clear();
		visible.Clear();
		warmed.Clear();
		foreach ( var job in buildingJobs.Values )
			job.Dispose();
		buildingJobs.Clear();
		finishedBuildings.Clear();
		preparedBuildingCells.Clear();
		upcomingBuildings.Clear();
		backgroundBuilding = null;
		lastEye = null;
	}
}
