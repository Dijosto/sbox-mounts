namespace Cyberpunk2077;

/// <summary>
/// An editor viewport overlay for finding where streaming's time and the city's quality go: frame and phase timings,
/// how fast sectors arrive, which levels are still missing around the camera, and what's being drawn. Drawn as a
/// gizmo, so it only ever shows in the editor, and only while gizmos are on.
/// </summary>
public sealed partial class NightCityStreamer
{
	/// <summary>
	/// Show streaming statistics in the editor viewport.
	/// </summary>
	[Property, Group( "Debug" )]
	public bool ShowOverlay { get; set; } = true;

	/// <summary>
	/// Seconds between recounting what's loaded and drawn, which goes over every streamed object.
	/// </summary>
	const float OverlayRecount = 0.5f;

	const string OverlayFont = "Roboto Mono";
	const float OverlayFontSize = 12;
	const float OverlayLineHeight = 16;
	const float OverlayCharWidth = 7.3f;

	static readonly Color OverlayTitle = Color.White;
	static readonly Color OverlayText = new( 1, 1, 1, 0.75f );
	static readonly Color OverlayDim = new( 1, 1, 1, 0.45f );
	static readonly Color OverlayWarning = new( 1, 0.72f, 0.3f );

	TimeSince _sinceRecount = OverlayRecount;
	List<(string Text, Color Color)> _counted = [];

	protected override void DrawGizmos()
	{
		if ( !ShowOverlay || !Scene.IsEditor ) return;

		if ( _sinceRecount >= OverlayRecount )
		{
			_sinceRecount = 0;
			_counted = Count();
		}

		var lines = new List<(string Text, Color Color)>();
		AddTimings( lines );
		lines.AddRange( _counted );

		var width = lines.Max( l => l.Text.Length ) * OverlayCharWidth + 24;
		var viewport = Gizmo.Camera.Size;
		var panel = new Rect( viewport.x - width - 16, 16, width, 16 + lines.Count * OverlayLineHeight );
		Gizmo.Draw.ScreenRect( panel, new Color( 0.07f, 0.075f, 0.09f, 0.9f ), new Vector4( 8 ) );

		for ( var i = 0; i < lines.Count; i++ )
		{
			Gizmo.Draw.Color = lines[i].Color;
			Gizmo.Draw.ScreenText( lines[i].Text, new Vector2( panel.Left + 12, panel.Top + 8 + i * OverlayLineHeight ), OverlayFont, OverlayFontSize, TextFlag.LeftTop );
		}
	}

	/// <summary>
	/// Frame and phase timings, averages and worsts over the last couple of seconds.
	/// </summary>
	void AddTimings( List<(string Text, Color Color)> lines )
	{
		lines.Add( ("World Streaming", OverlayTitle) );

		var frame = _frameStat.Average;
		lines.Add( ($"Frame      {frame,6:F1} ms  worst {_frameStat.Peak,6:F1}  ({1000 / Math.Max( frame, 0.001 ),3:0} fps)", frame > 33 ? OverlayWarning : OverlayText) );
		// The budget grows to a quarter of a slow frame (see FrameBudget), so the one in use is shown
		lines.Add( ($"Streamer   {_streamStat.Average,6:F1} ms  worst {_streamStat.Peak,6:F1}  budget {_budget:0}", _streamStat.Peak > _budget * 1.5 ? OverlayWarning : OverlayText) );

		for ( var i = 0; i < PhaseNames.Length; i++ )
		{
			var phase = _phaseStats[i];
			lines.Add( ($"  {PhaseNames[i],-10}{phase.Average,6:F2} ms  worst {phase.Peak,6:F2}", phase.Peak > _budget ? OverlayWarning : OverlayDim) );
		}

		lines.Add( ("", OverlayText) );
		lines.Add( ("Throughput", OverlayTitle) );
		lines.Add( ($"  built    {_builtRate.PerSecond,5:F1}/s   read {_readStat.Average,6:F1} ms  build {_buildStat.Average,6:F1} ms  per sector", OverlayText) );
		lines.Add( ($"  released {_releasedRate.PerSecond,5:F1}/s   {_leaving.Count:N0} waiting", OverlayText) );
		if ( _slowest.Name is not null )
			lines.Add( ($"  slowest  {_slowest.Name} {_slowest.Ms:F1} ms, {_slowest.Placements:N0} placements, {(float)_slowest.Since:0}s ago", _slowest.Ms > _budget * 4 ? OverlayWarning : OverlayDim) );
	}

	/// <summary>
	/// What's loaded per level, what's drawn and what it holds: goes over every streamed object, so it's recounted
	/// every <see cref="OverlayRecount"/> seconds rather than each frame.
	/// </summary>
	List<(string Text, Color Color)> Count()
	{
		var lines = new List<(string Text, Color Color)>();
		AddCoverage( lines );
		AddDrawing( lines );

		var colliders = _drawing.Sum( s => s.Collision.Sum( c => c.Colliders.Count ) );
		var pending = _wantedCollision.Count( c => !c.IsBuilt );
		lines.Add( ("", OverlayText) );
		lines.Add( ("Collision", OverlayTitle) );
		lines.Add( ($"  colliders  {colliders,8:N0},  {pending:N0} entries to build", pending > 0 ? OverlayWarning : OverlayText) );

		lines.Add( ("", OverlayText) );
		lines.Add( ("Memory", OverlayTitle) );
		lines.Add( ($"  models {_models?.Count ?? 0:N0}  textures {_mount?.Textures.Count ?? 0:N0}", OverlayText) );

		var used = Sandbox.Diagnostics.GpuProfilerStats.VideoMemoryUsed;
		var budget = Sandbox.Diagnostics.GpuProfilerStats.VideoMemoryBudget;
		if ( budget > 0 )
			lines.Add( ($"  video  {used / 1048576.0:N0} / {budget / 1048576.0:N0} MiB", used > budget * 0.9 ? OverlayWarning : OverlayText) );

		var camera = _gameCamera;
		lines.Add( ("", OverlayText) );
		lines.Add( ($"Camera {camera.x:N0}, {camera.y:N0}, {camera.z:N0} m", OverlayDim) );
		return lines;
	}

	/// <summary>
	/// Per level: sectors built, still loading (reading or building) and queued. A level lagging behind is where
	/// detail pops in late; the nearest missing sector is where it'll show first.
	/// </summary>
	void AddCoverage( List<(string Text, Color Color)> lines )
	{
		var levels = new SortedDictionary<int, (int Built, int Loading, int Queued)>();
		(int Level, float Distance) nearest = (0, float.MaxValue);

		foreach ( var streamed in _sectors.Values )
		{
			var level = Level( streamed.Sector );
			var counts = levels.GetValueOrDefault( level );
			if ( streamed.Built ) counts.Built++;
			else
			{
				counts.Loading++;
				if ( streamed.Distance < nearest.Distance ) nearest = (level, streamed.Distance);
			}
			levels[level] = counts;
		}

		for ( var i = _nextQueued; i < _queue.Count; i++ )
		{
			var (sector, distance, _) = _queue[i];
			var level = Level( sector );
			var counts = levels.GetValueOrDefault( level );
			counts.Queued++;
			levels[level] = counts;
			if ( distance < nearest.Distance ) nearest = (level, distance);
		}

		lines.Add( ("", OverlayText) );
		lines.Add( ("Sectors          built  loading  queued", OverlayTitle) );
		foreach ( var (level, counts) in levels )
		{
			var name = level < 0 ? "interiors" : $"{level} m";
			lines.Add( ($"  {name,-12}{counts.Built,8:N0}{counts.Loading,9:N0}{counts.Queued,8:N0}", counts.Loading + counts.Queued > 0 ? OverlayText : OverlayDim) );
		}

		lines.Add( nearest.Distance < float.MaxValue
			? ($"  nearest missing: {(nearest.Level < 0 ? "interior" : $"{nearest.Level} m sector")} {nearest.Distance:N0} m away", OverlayWarning)
			: ("  everything in range is built", OverlayDim) );
	}

	/// <summary>
	/// What streaming hands the renderer, before the engine culls it and before shadows draw it again: enabled scene
	/// objects and instance batches, the instances by LOD, and their triangles and draw calls.
	/// </summary>
	void AddDrawing( List<(string Text, Color Color)> lines )
	{
		int objects = 0, objectsDrawn = 0, held = 0, batches = 0, batchesDrawn = 0, lightsLit = 0, lights = 0;
		long instances = 0, triangles = 0, drawCalls = 0;
		var lodInstances = new long[8];

		// Per model and LOD, for this count only: kept, the dictionary would keep freed models alive
		var costs = new Dictionary<(Model, int), (long Triangles, int DrawCalls)>();
		(long Triangles, int DrawCalls) Cost( Model model, int lod )
		{
			if ( model is null || model.IsError ) return default;
			if ( !costs.TryGetValue( (model, lod), out var cost ) )
				costs[(model, lod)] = cost = (model.GetIndexCountForLod( lod ) / 3, model.Materials.Length);
			return cost;
		}

		foreach ( var sector in _drawing )
		{
			foreach ( var drawn in sector.Objects )
			{
				if ( drawn is null ) continue;
				objects++;
				if ( !drawn.Visible ) continue;

				objectsDrawn++;
				if ( drawn.Near > 0 && Reach( drawn.Center, _camera ) < drawn.Near ) held++;

				// The engine picks a scene object's LOD itself: counted at its finest
				var cost = Cost( drawn.Object?.Model, 0 );
				triangles += cost.Triangles;
				drawCalls += cost.DrawCalls;
			}

			foreach ( var batch in sector.Batches )
			{
				batches++;
				if ( !batch.IsDrawn ) continue;

				batchesDrawn++;
				instances += batch.Count;
				lodInstances[Math.Min( batch.Lod, lodInstances.Length - 1 )] += batch.Count;

				var cost = Cost( batch.BatchedModel, batch.Lod );
				triangles += cost.Triangles * batch.Count;
				drawCalls += cost.DrawCalls;
			}

			lightsLit += sector.LightsLit;
			lights += sector.Lights.Length;
		}

		lines.Add( ("", OverlayText) );
		lines.Add( ("Drawing (before culling and shadows)", OverlayTitle) );
		lines.Add( ($"  objects    {objectsDrawn,8:N0} of {objects:N0}", OverlayText) );
		lines.Add( ($"  proxies held up close for detail still loading: {held:N0}", held > 0 ? OverlayWarning : OverlayDim) );
		lines.Add( ($"  batches    {batchesDrawn,8:N0} of {batches:N0},  {instances:N0} instances", OverlayText) );

		var lodShares = Enumerable.Range( 0, lodInstances.Length )
			.Where( lod => lodInstances[lod] > 0 )
			.Select( lod => $"{lod}: {lodInstances[lod] * 100.0 / Math.Max( instances, 1 ):0}%" );
		lines.Add( ($"  LODs       {string.Join( "  ", lodShares )}", OverlayDim) );

		lines.Add( ($"  triangles  {triangles / 1e6,8:F1} M   draws ~{drawCalls:N0} (a material each)", OverlayText) );
		lines.Add( ($"  lights     {lightsLit,8:N0} lit of {lights:N0}", OverlayText) );
	}

	/// <summary>
	/// A sector's level by its size in meters; interiors are -1.
	/// </summary>
	static int Level( WorldSector sector ) => sector.IsInterior ? -1 : (int)sector.Size;
}
