namespace Cyberpunk2077;

/// <summary>
/// Deciding what's drawn: every frame, each sector's <see cref="PlacementSet"/> revisits the placements the camera may
/// have moved across a band edge or LOD switch of, within <see cref="VisibilityBudget"/>.
/// </summary>
public sealed partial class NightCityStreamer
{
	/// <summary>
	/// Milliseconds of main thread time the visibility pass may take a frame. A sector it doesn't reach in time is
	/// visited first next frame; only a teleport or a change of settings leaves that much to do.
	/// </summary>
	const float VisibilityBudget = 1;

	readonly List<PlacementSet.Change> _changes = [];
	readonly List<InstanceBatch> _dirtyBatches = [];

	/// <summary>
	/// Streamed sectors in the order passes visit them, from <see cref="_visibilityCursor"/> round.
	/// </summary>
	readonly List<StreamedSector> _visibilityOrder = [];
	bool _visibilityOrderChanged;
	int _visibilityCursor;

	/// <summary>
	/// How far the camera has moved in total, inches: placements compare it with where they next need a look.
	/// </summary>
	float _travel;
	Vector3 _travelledFrom;
	bool _travelling;

	/// <summary>
	/// Counts sectors starting to stream, finishing their build or unloading, which can release or hold back the
	/// proxies they replace.
	/// </summary>
	int _streamingChanges;

	/// <summary>
	/// The streaming scale placements were last decided under: it decides which sectors replace a proxy.
	/// </summary>
	float _visibilityScale;

	Func<WorldSector[], Vector3, PlacementSet.Replacement> _replacementState;

	void Travel( Vector3 camera )
	{
		if ( _travelling ) _travel += camera.Distance( _travelledFrom );

		_travelling = true;
		_travelledFrom = camera;
		_camera = camera;
		_gameCamera = RedSpace.ToGame( camera );
	}

	void UpdateVisibility()
	{
		if ( _visibilityOrderChanged )
		{
			_visibilityOrder.Clear();
			_visibilityOrder.AddRange( _sectors.Values );
			_visibilityOrderChanged = false;
		}

		var count = _visibilityOrder.Count;
		if ( count == 0 ) return;

		if ( _visibilityScale != StreamingScale )
		{
			_visibilityScale = StreamingScale;
			foreach ( var sector in _visibilityOrder )
				sector.ForceVisibility = true;
		}

		_replacementState ??= ReplacementState;

		var start = _frame.Elapsed.TotalMilliseconds;
		_visibilityCursor %= count;

		for ( var visited = 0; visited < count; visited++ )
		{
			var sector = _visibilityOrder[_visibilityCursor];
			var force = sector.ForceVisibility || (sector.Placements.DependsOnStreaming && sector.SeenStreamingChanges != _streamingChanges);
			var pass = new PlacementSet.Pass( _camera, _travel, force, sector.StandInPending, sector.BatchLods, _replacementState, StreamingScale );

			if ( sector.Placements.IsDue( pass ) )
			{
				if ( _frame.Elapsed.TotalMilliseconds - start >= VisibilityBudget ) break;

				sector.ForceVisibility = false;
				sector.SeenStreamingChanges = _streamingChanges;
				sector.Placements.Update( pass, _changes );
				Apply( sector );
			}

			_visibilityCursor = (_visibilityCursor + 1) % count;
		}

		foreach ( var batch in _dirtyBatches )
			if ( batch.IsValid() ) batch.Commit();
		_dirtyBatches.Clear();
	}

	/// <summary>
	/// Show, hide and re-LOD what a sector's pass changed.
	/// </summary>
	void Apply( StreamedSector sector )
	{
		foreach ( var change in _changes )
		{
			if ( change.Group >= 0 )
			{
				var batch = sector.Batches[change.Group];
				if ( batch.Set( change.Target, change.State ) ) _dirtyBatches.Add( batch );
			}
			else
			{
				sector.SceneModels[change.Target].RenderingEnabled = change.State != PlacementSet.Hidden;
			}
		}

		_changes.Clear();
	}
}
