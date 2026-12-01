using Cyberpunk2077.Red;
using System.Diagnostics;

namespace Cyberpunk2077;

/// <summary>
/// Streams Night City's sectors in and out around the scene's camera, so the whole city can be explored in one scene.
/// </summary>
/// <remarks>
/// A sector loads while the camera is inside its streaming box, the volume the game itself loads it within, grown by
/// <see cref="StreamingScale"/>, and unloads a little further out. The game's sector levels do the rest: level 0 holds
/// small detail and each level up holds larger content with a larger box, so buildings and terrain appear from
/// kilometers away while props stream in nearby.
/// <para>
/// Sectors are read and their meshes decoded on worker threads. Models, materials and objects can only be created on the
/// main thread, which spends at most <see cref="FrameBudget"/> milliseconds a frame on them, nearest sectors first.
/// Models no streamed sector uses any more are released so they can be freed.
/// </para>
/// </remarks>
[Title( "Night City Streamer" ), Category( "Cyberpunk 2077" ), Icon( "location_city" )]
public sealed partial class NightCityStreamer : Component, Component.ExecuteInEditor
{
	/// <summary>
	/// Grows each sector's streaming box about its center: 1 loads sectors exactly where the game does, larger loads
	/// them earlier, before they come into view.
	/// </summary>
	[Property, Range( 0.5f, 3 )]
	public float StreamingScale { get; set; } = 0.5f;

	/// <summary>
	/// How far an object stays visible, as a multiple of its radius: 60 draws a prop 1 m across to 30 m and a building
	/// 80 m across to 2.4 km. Proxies use the game's own distances instead.
	/// </summary>
	[Property, Range( 10, 500 )]
	public float DrawDistanceScale { get; set; } = 60;

	/// <summary>
	/// Milliseconds of main thread time spent per frame building streamed sectors.
	/// </summary>
	[Property, Range( 1, 16 )]
	public float FrameBudget { get; set; } = 3;

	/// <summary>
	/// Sectors read on worker threads at the same time.
	/// </summary>
	[Property, Range( 1, 32 )]
	public int MaxConcurrentReads { get; set; } = 2;

	/// <summary>
	/// Sectors unload once outside their box grown this much further, so they don't churn at its edge.
	/// </summary>
	const float UnloadMargin = 1.2f;

	/// <summary>
	/// Sectors on this grid size or larger (exterior levels 5 and 6) are loaded everywhere and never unload: they hold
	/// the coarsest stand-ins for the whole map, the terrain and skyline seen from anywhere. Their stand-ins aren't
	/// hidden by distance either, since nothing coarser takes over beyond the game's far-hide distance.
	/// </summary>
	const float AlwaysLoadedSize = 2048;

	/// <summary>
	/// Seconds between recomputing which sectors are wanted.
	/// </summary>
	const float UpdateInterval = 0.25f;

	/// <summary>
	/// Placements created between checks of the frame budget.
	/// </summary>
	const int PlacementsPerCheck = 256;

	/// <summary>
	/// Seconds a sector waits after it's built before its reflection probes capture, so the neighbouring sectors they
	/// see have streamed in too.
	/// </summary>
	const float ProbeSettleTime = 3;

	/// <summary>
	/// Seconds between probe captures: each renders the city six times, so they're spread out.
	/// </summary>
	const float ProbeCaptureInterval = 0.2f;

	/// <summary>
	/// Objects are drawn at least this far (inches, about 25 m), however small.
	/// </summary>
	const float MinDrawDistance = 1000;

	/// <summary>
	/// Objects smaller than this radius (inches, about 1.5 m) don't cast shadows: each caster is drawn again into every
	/// shadow cascade, and small props barely show in them.
	/// </summary>
	const float MinShadowRadius = 60;

	/// <summary>
	/// Tag on every streamed scene object, so captures that should see only the sky can leave the city out.
	/// </summary>
	internal const string WorldTag = "cp2077_world";

	/// <summary>
	/// Grid size in meters of exterior level 0, the finest sectors.
	/// </summary>
	const int MinCellSize = 64;

	/// <summary>
	/// Side of the square areas a sector's copies of a model are batched over, inches (about 128 m): batches are
	/// culled as a whole, so they mustn't spread much wider than the view.
	/// </summary>
	const float BatchTileSize = 128 * RedSpace.MetersToInches;

	/// <summary>
	/// A placed object and the band of camera distances it's drawn within, squared inches around its bounds' center.
	/// It's a scene object of its own, or a copy in an <see cref="InstanceBatch"/>.
	/// </summary>
	sealed class Placed
	{
		readonly SceneModel _model;
		readonly InstanceBatch _batch;
		readonly int _index;
		readonly Vector3 _center;
		readonly Vector3 _gameCenter;
		readonly float _minSquared;
		readonly float _maxSquared;

		// Whether the far end of the band is where a coarser stand-in takes over, rather than where the object becomes
		// too small to matter
		readonly bool _handsOver;
		readonly WorldSector[] _replacements;

		public Placed( SceneModel model, InstanceBatch batch, int index, Vector3 center, float minSquared, float maxSquared, bool handsOver, WorldSector[] replacements )
		{
			_model = model;
			_batch = batch;
			_index = index;
			_center = center;
			_gameCenter = RedSpace.ToGame( center );
			_minSquared = minSquared;
			_maxSquared = maxSquared;
			_handsOver = handsOver;
			_replacements = replacements;
		}

		/// <summary>
		/// Show or hide it for the camera's distance; true if it's drawn. A swap only happens once what takes over is
		/// there: a proxy stays up close while the sectors replacing it are still to be built, and an object handing
		/// over to a coarser stand-in stays out far while that stand-in's sector is (<paramref name="standInPending"/>).
		/// A batched copy is only gathered: its batch draws it from the next commit.
		/// </summary>
		public bool Update( NightCityStreamer streamer, bool standInPending )
		{
			var distance = _center.DistanceSquared( streamer._camera );
			var visible = distance < _minSquared
				? streamer.ReplacementPending( _replacements, _gameCenter )
				: distance <= _maxSquared || (_handsOver && standInPending);

			if ( _batch is not null )
			{
				if ( visible ) _batch.Gather( _index, MathF.Sqrt( distance ) );
			}
			else if ( visible != _model.RenderingEnabled )
			{
				_model.RenderingEnabled = visible;
			}

			return visible;
		}

		public void Delete() => _model?.Delete();
	}

	/// <summary>
	/// A sector read on a worker thread: its placements, and its bended meshes already posed and decoded.
	/// </summary>
	sealed record SectorData( SectorContent Content, MeshConverter.MeshDescription[] Bended );

	sealed class StreamedSector( WorldSector sector, Task<SectorData> reading )
	{
		public WorldSector Sector { get; } = sector;
		public Task<SectorData> Reading { get; } = reading;

		/// <summary>
		/// The read has finished, or was lost to a hotload (which leaves the task null).
		/// </summary>
		public bool IsRead => Reading is null || Reading.IsCompleted;
		public float Distance;

		// Set once building starts, cleared once it's done
		public SectorContent Content;
		public MeshConverter.MeshDescription[] Bended;
		public Dictionary<ulong, Model> Models;

		// Unique meshes in build order; the first NextMesh of them hold a model reference
		public RedResourceRef[] Meshes;
		public int NextMesh;
		public int NextPlacement;
		public int NextBended;
		public int NextLight;
		public int NextProbe;

		/// <summary>
		/// Reflection probes not captured yet, enabled one at a time by <see cref="CaptureProbes"/>.
		/// </summary>
		public List<EnvmapProbe> Probes = [];

		/// <summary>
		/// Raised water patches the sector added to the shared <see cref="WorldWater"/>, once built.
		/// </summary>
		public List<WaterPlacement> Water;
		public TimeSince SinceBuilt;

		/// <summary>
		/// Holds the sector's lights. Meshes are bare scene objects: a GameObject and renderer per placement costs far
		/// more than drawing them, with hundreds of thousands in view. Copies of opaque models are batched by model,
		/// shadow casting and <see cref="BatchTileSize"/> tile.
		/// </summary>
		public GameObject Root;
		public List<Placed> Objects = [];
		public Dictionary<(ulong Mesh, bool Shadows, int X, int Y), InstanceBatch> Batches = [];
		public bool Built;

		/// <summary>
		/// <see cref="NightCityStreamer.StandInPending(WorldSector)"/> as of the last visibility pass.
		/// </summary>
		public bool StandInPending;
	}

	GameMount _mount;
	readonly Dictionary<WorldSector, StreamedSector> _sectors = [];
	readonly List<(WorldSector Sector, float Distance)> _queue = [];

	/// <summary>
	/// Sectors streamed out, released a few per frame (and only once their read finishes) so leaving an area
	/// doesn't stall on deleting tens of thousands of objects at once.
	/// </summary>
	readonly List<StreamedSector> _leaving = [];

	readonly Dictionary<ulong, int> _modelUsers = [];

	/// <summary>
	/// Exterior sectors by grid size and the cell their box is centered in, for <see cref="SectorCells"/>.
	/// </summary>
	Dictionary<(int Size, int X, int Y), List<WorldSector>> _cells;
	IReadOnlyList<WorldSector> _cellsOf;
	int _maxCellSize;

	/// <summary>
	/// <see cref="Replacements"/> by the proxy's sector size and its 64 m cell, which fixes every coarser cell too.
	/// </summary>
	readonly Dictionary<(int Size, int X, int Y), WorldSector[]> _replacementsByCell = [];

	readonly WorldWater _water = new();
	readonly Stopwatch _frame = new();
	TimeSince _sinceUpdate;
	TimeSince _sinceCapture;
	int _nextQueued;
	Vector3 _camera;
	Vector3 _gameCamera;

	// For the overlay: objects placed and drawn as of the last visibility pass, and main thread time last frame
	int _objectCount;
	int _visibleCount;
	double _lastFrameMs;

	bool OutOfTime => _frame.Elapsed.TotalMilliseconds >= FrameBudget;

	protected override void OnEnabled()
	{
		_mount = Sandbox.Mounting.Directory.Get( "cyberpunk2077" ) as GameMount;
		_sinceUpdate = UpdateInterval;
	}

	protected override void OnDisabled() => UnloadAll();

	protected override void OnUpdate()
	{
		// A remount (after a code reload, say) replaces the mount and leaves this one unmounted: drop what came from it
		// and pick up the new one
		if ( _mount is not { IsMounted: true } )
		{
			UnloadAll();
			_mount = Sandbox.Mounting.Directory.Get( "cyberpunk2077" ) as GameMount;
			_sinceUpdate = UpdateInterval;
		}

		// While the game runs, its own copy of the scene streams; the editor's would only double the work and memory
		if ( _mount is not { IsMounted: true } || (Scene.IsEditor && Game.IsPlaying) )
		{
			UnloadAll();
			return;
		}

		if ( ViewCamera is not { } camera ) return;

		_camera = camera.WorldPosition;
		_gameCamera = RedSpace.ToGame( _camera );
		if ( _sinceUpdate >= UpdateInterval )
		{
			_sinceUpdate = 0;
			UpdateWanted( _gameCamera );
			UpdateVisibility();
		}

		_frame.Restart();
		ReleaseLeaving();
		StartReads();
		Build();
		CaptureProbes();
		_water.Update( GameObject );
		_lastFrameMs = _frame.Elapsed.TotalMilliseconds;
	}

	/// <summary>
	/// The camera to stream around: the editor's viewport while editing, the scene's main camera while playing.
	/// </summary>
	CameraComponent ViewCamera => Scene.IsEditor ? Application.Editor?.Camera : Scene.Camera;

	/// <summary>
	/// Unload sectors that are now too far, and queue the ones in range that aren't streamed yet, nearest first.
	/// </summary>
	void UpdateWanted( Vector3 camera )
	{
		_queue.Clear();
		_nextQueued = 0;

		foreach ( var sector in _mount.WorldSectors )
		{
			var center = Vector2.DistanceBetween( sector.Center, new Vector2( camera.x, camera.y ) );

			if ( _sectors.TryGetValue( sector, out var streamed ) )
			{
				streamed.Distance = center;
				if ( !IsAlwaysLoaded( sector ) && sector.Distance( camera, StreamingScale * UnloadMargin ) > 0 && !StandInPending( sector ) )
					Unload( streamed );
			}
			else if ( IsAlwaysLoaded( sector ) || sector.Distance( camera, StreamingScale ) <= 0 )
			{
				_queue.Add( (sector, center) );
			}
		}

		// Larger sectors first: their buildings and terrain proxies make up the skyline, and stand in until the
		// detail around the camera arrives
		_queue.Sort( ( a, b ) => (a.Distance / a.Sector.Size).CompareTo( b.Distance / b.Sector.Size ) is var order and not 0 ? order : b.Sector.Size.CompareTo( a.Sector.Size ) );
	}

	static bool IsAlwaysLoaded( WorldSector sector ) => sector.Size >= AlwaysLoadedSize;

	bool IsBuilt( WorldSector sector ) => _sectors.TryGetValue( sector, out var streamed ) && streamed.Built;

	static int Cell( float coordinate, int size ) => (int)MathF.Floor( coordinate / size );

	/// <summary>
	/// Exterior sectors indexed by grid size and cell. Sector names aren't a plain grid index, so the cell is the one
	/// the streaming box (the content grown evenly by its view distance) is centered in.
	/// </summary>
	Dictionary<(int Size, int X, int Y), List<WorldSector>> SectorCells
	{
		get
		{
			if ( _cellsOf == _mount.WorldSectors ) return _cells;

			_cells = [];
			_maxCellSize = MinCellSize;
			_replacementsByCell.Clear();
			foreach ( var sector in _mount.WorldSectors )
			{
				if ( sector.Source.Sector.Path?.Contains( @"\exterior_", StringComparison.Ordinal ) != true ) continue;

				var size = (int)sector.Size;
				var key = (size, Cell( sector.Box.Center.x, size ), Cell( sector.Box.Center.y, size ));
				if ( !_cells.TryGetValue( key, out var sectors ) ) _cells[key] = sectors = [];
				sectors.Add( sector );
				_maxCellSize = Math.Max( _maxCellSize, size );
			}

			_cellsOf = _mount.WorldSectors;
			return _cells;
		}
	}

	/// <summary>
	/// The finer exterior sectors whose cells hold a proxy's position: what the game shows in its place up close.
	/// Null when there are none, or the placement isn't a proxy.
	/// </summary>
	WorldSector[] Replacements( WorldSector owner, Vector3 point )
	{
		var cells = SectorCells;
		var key = ((int)owner.Size, Cell( point.x, MinCellSize ), Cell( point.y, MinCellSize ));
		if ( _replacementsByCell.TryGetValue( key, out var replacements ) ) return replacements;

		List<WorldSector> found = null;
		for ( var size = MinCellSize; size < owner.Size; size *= 2 )
		{
			if ( cells.TryGetValue( (size, Cell( point.x, size ), Cell( point.y, size )), out var sectors ) )
				(found ??= []).AddRange( sectors );
		}

		return _replacementsByCell[key] = found?.ToArray();
	}

	/// <summary>
	/// Whether a proxy at a game-space point must stay up: a sector replacing it loads there but isn't built yet.
	/// Sectors load wherever the camera is inside their box, so standing at the proxy always gets it replaced.
	/// </summary>
	bool ReplacementPending( WorldSector[] replacements, Vector3 point )
	{
		if ( replacements is null ) return false;

		foreach ( var sector in replacements )
		{
			if ( sector.Distance( point, StreamingScale ) <= 0 && !IsBuilt( sector ) )
				return true;
		}

		return false;
	}

	/// <summary>
	/// Whether a coarser sector covering this one is wanted but not built yet. Until it is, nothing stands in for the
	/// sector's content, so the sector neither unloads nor hides its objects by distance.
	/// </summary>
	bool StandInPending( WorldSector sector )
	{
		var cells = SectorCells;
		var center = sector.Box.Center;
		for ( var size = (int)sector.Size * 2; size <= _maxCellSize; size *= 2 )
		{
			if ( !cells.TryGetValue( (size, Cell( center.x, size ), Cell( center.y, size )), out var coarser ) ) continue;

			foreach ( var candidate in coarser )
			{
				if ( candidate.Distance( _gameCamera, StreamingScale ) <= 0 && !IsBuilt( candidate ) )
					return true;
			}
		}

		return false;
	}

	/// <summary>
	/// Capture the nearest settled probe that hasn't been captured, at most one per interval. Not in the editor: the
	/// engine only renders realtime probes for game scenes, and an uncaptured probe blacks out ambient light.
	/// </summary>
	void CaptureProbes()
	{
		if ( Scene.IsEditor || _sinceCapture < ProbeCaptureInterval ) return;

		StreamedSector nearestSector = null;
		EnvmapProbe nearest = null;
		var nearestDistance = float.MaxValue;

		foreach ( var sector in _sectors.Values )
		{
			if ( !sector.Built || sector.SinceBuilt < ProbeSettleTime ) continue;

			foreach ( var probe in sector.Probes )
			{
				var distance = probe.WorldPosition.DistanceSquared( _camera );
				if ( distance >= nearestDistance ) continue;

				nearestSector = sector;
				nearest = probe;
				nearestDistance = distance;
			}
		}

		if ( nearest is null ) return;

		nearestSector.Probes.Remove( nearest );
		if ( nearest.IsValid() ) nearest.GameObject.Enabled = true;
		_sinceCapture = 0;
	}

	void UpdateVisibility()
	{
		_objectCount = 0;
		_visibleCount = 0;

		foreach ( var sector in _sectors.Values )
		{
			_objectCount += sector.Objects.Count;
			sector.StandInPending = StandInPending( sector.Sector );
			foreach ( var placed in sector.Objects )
			{
				if ( placed.Update( this, sector.StandInPending ) )
					_visibleCount++;
			}

			foreach ( var batch in sector.Batches.Values )
				batch.Commit();
		}
	}

	/// <summary>
	/// Place a model. Proxies are drawn between <paramref name="hideWithin"/> and <paramref name="hideBeyond"/> meters
	/// from the camera. Everything else is drawn out to the game's <paramref name="streamingDistance"/>, where it hands
	/// over to a proxy, but no further than a distance that grows with its size, so small props drop out sooner.
	/// Copies of an opaque <paramref name="mesh"/> join their area's batch, drawn from the next visibility pass.
	/// </summary>
	void Place( StreamedSector sector, Model model, Transform transform, RedResourceRef mesh = null, float hideWithin = 0, float hideBeyond = 0, float streamingDistance = 0 )
	{
		var bounds = model.Bounds.Transform( transform );
		var radius = bounds.Size.Length * 0.5f;
		var castShadows = radius >= MinShadowRadius;

		var bySize = MathF.Max( radius * DrawDistanceScale, MinDrawDistance );
		var min = hideWithin * RedSpace.MetersToInches;
		var handover = hideBeyond > 0 ? hideBeyond * RedSpace.MetersToInches
			: streamingDistance > 0 && streamingDistance * RedSpace.MetersToInches <= bySize ? streamingDistance * RedSpace.MetersToInches
			: 0;
		var max = handover > 0 ? handover : bySize;
		var replacements = min > 0 ? Replacements( sector.Sector, RedSpace.ToGame( bounds.Center ) ) : null;

		if ( _mount.GetModelDrawInfo( mesh ) is { Opaque: true } draw )
		{
			var key = (mesh.Hash, castShadows, (int)MathF.Floor( bounds.Center.x / BatchTileSize ), (int)MathF.Floor( bounds.Center.y / BatchTileSize ));
			if ( !sector.Batches.TryGetValue( key, out var batch ) )
			{
				sector.Batches[key] = batch = new InstanceBatch( Scene.SceneWorld, model, draw.LodSwitches, castShadows );
				batch.Tags.Add( WorldTag );
			}

			sector.Objects.Add( new Placed( null, batch, batch.Add( transform, bounds ), bounds.Center, min * min, max * max, handover > 0, replacements ) );
			return;
		}

		var scene = new SceneModel( Scene.SceneWorld, model, transform );
		scene.Flags.CastShadows = castShadows;
		scene.Tags.Add( WorldTag );

		var placed = new Placed( scene, null, 0, bounds.Center, min * min, max * max, handover > 0, replacements );
		placed.Update( this, sector.StandInPending );
		sector.Objects.Add( placed );
	}

	void StartReads()
	{
		var reading = _sectors.Values.Count( s => s.Reading is { IsCompleted: false } ) + _leaving.Count( s => !s.IsRead );
		var mount = _mount;

		for ( ; reading < MaxConcurrentReads && _nextQueued < _queue.Count; _nextQueued++ )
		{
			var (sector, distance) = _queue[_nextQueued];
			if ( _sectors.ContainsKey( sector ) ) continue;

			_sectors[sector] = new StreamedSector( sector, GameTask.RunInThreadAsync( () => Read( mount, sector ) ) ) { Distance = distance };
			reading++;
		}
	}

	/// <summary>
	/// Worker thread: read the sector's placements, decode the meshes it needs that aren't converted yet, and pose its
	/// bended meshes. A bended mesh that can't be read is left out rather than failing the sector.
	/// </summary>
	static SectorData Read( GameMount mount, WorldSector sector )
	{
		var content = SectorReader.Read( mount, sector.Source, Vector3.Zero, null );

		foreach ( var mesh in UniqueMeshes( content ) )
		{
			if ( !mount.HasModel( mesh ) )
				MeshConverter.Prefetch( mount, mesh );
		}

		var bended = new MeshConverter.MeshDescription[content.Bended.Count];
		for ( var i = 0; i < bended.Length; i++ )
		{
			try
			{
				bended[i] = BendedMesh.Prepare( mount, content.Bended[i].Entry, content.Containers );
			}
			catch ( Exception e ) when ( e is InvalidDataException or FileNotFoundException or NotSupportedException )
			{
				Log.Warning( $"Couldn't bend {content.Bended[i].Entry.Mesh} in {content.Name}: {e.Message}" );
			}
		}

		content.Containers = [];
		return new SectorData( content, bended );
	}

	static RedResourceRef[] UniqueMeshes( SectorContent content ) => content.Meshes.Select( p => p.Mesh ).DistinctBy( m => m.Hash ).ToArray();

	void Build()
	{
		var ready = _sectors.Values.Where( s => !s.Built && s.IsRead ).OrderBy( s => s.Distance ).ToList();
		foreach ( var sector in ready )
		{
			if ( OutOfTime ) return;
			if ( sector.Content is null && !Begin( sector ) ) continue;
			if ( !Continue( sector ) ) return;
		}
	}

	/// <summary>
	/// Take a finished read and start building it. False if the read failed; the sector is kept as built and empty, so it
	/// isn't read again until it streams out and back in.
	/// </summary>
	bool Begin( StreamedSector sector )
	{
		if ( sector.Reading is not { IsCompletedSuccessfully: true } )
		{
			if ( sector.Reading?.Exception is { } failure )
				Log.Warning( failure.InnerException ?? failure, $"Couldn't stream {sector.Sector.Source.Sector}" );
			sector.Built = true;
			return false;
		}

		sector.Content = sector.Reading.Result.Content;
		sector.Bended = sector.Reading.Result.Bended;
		sector.Meshes = UniqueMeshes( sector.Content );
		sector.Models = new( sector.Meshes.Length );

		sector.Root = new GameObject( GameObject, true, sector.Content.Name ) { NetworkMode = NetworkMode.Never };
		sector.Root.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.Hidden;
		sector.StandInPending = StandInPending( sector.Sector );
		return true;
	}

	/// <summary>
	/// Build as much of a sector as the frame allows: its models, then its placements, bended meshes and lights.
	/// False when the budget ran out first.
	/// </summary>
	bool Continue( StreamedSector sector )
	{
		var content = sector.Content;

		for ( ; sector.NextMesh < sector.Meshes.Length; sector.NextMesh++ )
		{
			if ( OutOfTime ) return false;

			var mesh = sector.Meshes[sector.NextMesh];
			sector.Models[mesh.Hash] = _mount.GetModel( mesh );
			Acquire( mesh.Hash );
		}

		for ( ; sector.NextPlacement < content.Meshes.Count; sector.NextPlacement++ )
		{
			if ( sector.NextPlacement % PlacementsPerCheck == 0 && OutOfTime ) return false;

			var placement = content.Meshes[sector.NextPlacement];
			if ( sector.Models.GetValueOrDefault( placement.Mesh.Hash ) is not { IsError: false } model ) continue;

			// The game's far-hide hands a stand-in over to a coarser one; the coarsest have nothing to hand over to
			var hideBeyond = placement.HideBeyond > 0 && IsAlwaysLoaded( sector.Sector ) ? float.PositiveInfinity : placement.HideBeyond;
			Place( sector, model, placement.Transform, placement.Mesh, placement.HideWithin, hideBeyond, placement.StreamingDistance );
		}

		for ( ; sector.NextBended < sector.Bended.Length; sector.NextBended++ )
		{
			if ( OutOfTime ) return false;
			if ( sector.Bended[sector.NextBended] is not { } description ) continue;

			if ( MeshConverter.Build( _mount, description ) is { IsError: false } model )
				Place( sector, model, content.Bended[sector.NextBended].Transform );
		}

		for ( ; sector.NextLight < content.Lights.Count; sector.NextLight++ )
		{
			if ( OutOfTime ) return false;

			WorldLights.Create( sector.Root, content.Lights[sector.NextLight] );
		}

		for ( ; sector.NextProbe < content.Probes.Count; sector.NextProbe++ )
		{
			if ( OutOfTime ) return false;

			sector.Probes.Add( WorldProbes.Create( sector.Root, content.Probes[sector.NextProbe] ) );
		}

		sector.Water = content.Water;
		_water.Add( content.Water );

		sector.Built = true;
		sector.SinceBuilt = 0;
		sector.Content = null;
		sector.Bended = null;
		sector.Models = null;
		return true;
	}

	void Unload( StreamedSector sector )
	{
		_sectors.Remove( sector.Sector );
		_leaving.Add( sector );
	}

	/// <summary>
	/// Release streamed out sectors whose reads have finished: as many as the frame allows, or all of them.
	/// A read can't be cancelled, so a sector still reading waits for it before what it prefetched is dropped.
	/// </summary>
	void ReleaseLeaving( bool all = false )
	{
		for ( var i = _leaving.Count - 1; i >= 0; i-- )
		{
			if ( !_leaving[i].IsRead ) continue;

			Release( _leaving[i] );
			_leaving.RemoveAt( i );

			if ( !all && OutOfTime ) return;
		}
	}

	/// <summary>
	/// Destroy what a sector built, give back its models, and drop meshes prefetched for it that were never built.
	/// </summary>
	void Release( StreamedSector sector )
	{
		sector.Root?.Destroy();
		sector.Root = null;

		foreach ( var placed in sector.Objects )
			placed.Delete();
		sector.Objects.Clear();

		foreach ( var batch in sector.Batches.Values )
			batch.Delete();
		sector.Batches.Clear();
		sector.Probes.Clear();

		if ( sector.Water is not null )
		{
			_water.Remove( sector.Water );
			sector.Water = null;
		}

		if ( sector.Meshes is not null )
		{
			for ( var i = 0; i < sector.Meshes.Length; i++ )
			{
				if ( i < sector.NextMesh )
					Unacquire( sector.Meshes[i].Hash );
				else
					MeshConverter.DiscardPrefetched( _mount, sector.Meshes[i] );
			}

			DiscardBended( sector.Bended, sector.NextBended );
		}
		else if ( sector.Reading is { IsCompletedSuccessfully: true } )
		{
			foreach ( var mesh in UniqueMeshes( sector.Reading.Result.Content ) )
				MeshConverter.DiscardPrefetched( _mount, mesh );

			DiscardBended( sector.Reading.Result.Bended, 0 );
		}

		sector.Content = null;
		sector.Bended = null;
		sector.Models = null;
	}

	/// <summary>
	/// Drop posed bended meshes that were never built, and the textures prefetched for them.
	/// </summary>
	void DiscardBended( MeshConverter.MeshDescription[] bended, int from )
	{
		if ( bended is null ) return;

		for ( var i = from; i < bended.Length; i++ )
		{
			if ( bended[i] is { } description )
				MeshConverter.Discard( _mount, description );
		}
	}

	void UnloadAll()
	{
		foreach ( var sector in _sectors.Values.ToList() )
			Unload( sector );

		ReleaseLeaving( all: true );
		_water.Update( GameObject );

		_queue.Clear();
		_nextQueued = 0;
	}

	void Acquire( ulong hash ) => _modelUsers[hash] = _modelUsers.GetValueOrDefault( hash ) + 1;

	void Unacquire( ulong hash )
	{
		var users = _modelUsers.GetValueOrDefault( hash ) - 1;
		if ( users > 0 )
		{
			_modelUsers[hash] = users;
			return;
		}

		_modelUsers.Remove( hash );
		_mount?.ReleaseModel( hash );
	}
}
