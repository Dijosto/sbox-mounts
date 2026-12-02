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
/// Sectors are read and their meshes and textures decoded on worker threads. Models, materials and objects can only be
/// created on the main thread, which spends a bounded slice of each frame on them (<see cref="FrameBudget"/>), nearest
/// sectors first. A sector holds a share of every model it places, from its read until it's released: models,
/// materials and textures no streamed sector uses any more are freed (<see cref="ModelCache"/>).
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
	public float StreamingScale { get; set; } = 1;

	/// <summary>
	/// How far an object stays visible, as a multiple of its radius: 150 draws a prop 1 m across to 75 m and a building
	/// 40 m across to 3 km. Proxies use the game's own distances instead.
	/// </summary>
	[Property, Range( 10, 500 )]
	public float DrawDistanceScale { get; set; } = 150;

	/// <summary>
	/// Milliseconds of main thread time the streamer spends per frame: deciding what's drawn, then building streamed
	/// sectors with what's left. Slow frames get <see cref="SlowFrameShare"/> of their length instead, when that's more.
	/// </summary>
	[Property, Range( 1, 16 )]
	public float FrameBudget { get; set; } = 8;

	/// <summary>
	/// Sectors read on worker threads at the same time. The thread pool runs as many as the machine has cores to
	/// spare, so a high limit doesn't oversubscribe a small one.
	/// </summary>
	[Property, Range( 1, 32 )]
	public int MaxConcurrentReads { get; set; } = 8;

	/// <summary>
	/// Interiors (what's inside buildings) load only once the camera is this many meters from their content, and
	/// unload a little further out, rather than from their streaming box: there are thousands, and they can't be
	/// seen from outside.
	/// </summary>
	[Property, Range( 0, 100 )]
	public float InteriorDistance { get; set; } = 10;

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
	/// The share of a frame the streamer may take when frames run long. A fixed few milliseconds is next to nothing
	/// of a slow frame, and the city would take minutes to appear at the frame rates it loads at; this way building
	/// costs a slow frame a third more at most.
	/// </summary>
	const float SlowFrameShare = 0.25f;

	/// <summary>
	/// The longest frame <see cref="SlowFrameShare"/> is taken of, milliseconds: a hitch mustn't buy an even longer
	/// frame after it.
	/// </summary>
	const float LongestSharedFrame = 200;

	/// <summary>
	/// Seconds between recomputing which sectors are wanted.
	/// </summary>
	const float UpdateInterval = 0.25f;

	/// <summary>
	/// Sectors that may wait, read and decoded, for the main thread to build them. Reads pause at that many: decoded
	/// meshes and textures are large, and reading further ahead than the build keeps up with would only pile them up.
	/// </summary>
	const int MaxWaitingSectors = 16;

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
	/// Objects are drawn at least this far (inches, about 50 m), however small.
	/// </summary>
	const float MinDrawDistance = 2000;

	/// <summary>
	/// Objects smaller than this radius (inches, about 1.5 m) don't cast shadows: each caster is drawn again into every
	/// shadow cascade, and small props barely show in them.
	/// </summary>
	const float MinShadowRadius = 60;

	/// <summary>
	/// Tag on every streamed scene object, so a capture or render can include or leave out the city.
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
	/// A sector read on a worker thread: its placements, a share of the model of each mesh it places (null for a mesh
	/// that's missing), its bended meshes posed and decoded (null for one that couldn't be), and where it places things
	/// in game space (<see cref="WorldSector.Content"/>). The models are decoded, ready to build.
	/// </summary>
	sealed class SectorData( SectorContent content, Dictionary<ulong, ModelAsset> models, ModelAsset[] bended, BBox? placed )
	{
		/// <summary>
		/// Dropped once the sector is built.
		/// </summary>
		public SectorContent Content = content;

		public Dictionary<ulong, ModelAsset> Models { get; } = models;
		public ModelAsset[] Bended { get; } = bended;
		public BBox? Placed { get; } = placed;
	}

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
		public ModelAsset[] Unbuilt;

		// How far the build has got
		public int NextMesh;
		public int NextPlacement;
		public int NextBended;
		public int NextProbe;

		/// <summary>
		/// The sector's lights, lit by <see cref="NightCityStreamer.UpdateLights"/> while the camera is near them.
		/// </summary>
		public StreamedLight[] Lights = [];

		/// <summary>
		/// The box around the lights' positions, and the furthest any of them is lit from: beyond that from the box,
		/// the whole sector's lights are skipped.
		/// </summary>
		public BBox LightBounds;
		public float LightReach;
		public int LightsLit;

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
		/// Holds the sector's lights and probes. Meshes are bare scene objects: a GameObject and renderer per placement
		/// costs far more than drawing them, with hundreds of thousands in view. Copies of opaque models are batched by
		/// model, shadow casting and <see cref="BatchTileSize"/> tile; the rest are scene objects of their own.
		/// </summary>
		public GameObject Root;
		public PlacementSet Placements = new();
		public List<SceneObject> Objects = [];
		public List<InstanceBatch> Batches = [];
		public List<float[]> BatchLods = [];
		public Dictionary<(ModelAsset Model, bool Shadows, int X, int Y), int> BatchKeys = [];
		public bool Built;

		/// <summary>
		/// <see cref="NightCityStreamer.StandInPending(WorldSector)"/> as of the last wanted pass.
		/// </summary>
		public bool StandInPending;

		/// <summary>
		/// Revisit every placement in the next visibility pass: something that decides them changed without the
		/// camera moving.
		/// </summary>
		public bool ForceVisibility;

		/// <summary>
		/// <see cref="_streamingChanges"/> as of the sector's last visibility pass.
		/// </summary>
		public int SeenStreamingChanges;
	}

	GameMount _mount;

	/// <summary>
	/// The mount's models as of the last frame. The mount replaces them when it mounts again, which frees what the
	/// streamed sectors were drawn with.
	/// </summary>
	ModelCache _models;
	readonly Dictionary<WorldSector, StreamedSector> _sectors = [];
	readonly List<(WorldSector Sector, float Distance)> _queue = [];

	/// <summary>
	/// Sectors streamed out, released a few per frame (and only once their read finishes) so leaving an area
	/// doesn't stall on deleting tens of thousands of objects at once.
	/// </summary>
	readonly List<StreamedSector> _leaving = [];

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

	/// <summary>
	/// Side of the cells sectors are indexed by for the wanted pass, meters.
	/// </summary>
	const float WantedCellSize = 256;

	/// <summary>
	/// Sectors whose loading box spans more cells than this are tested on every wanted pass instead of indexed.
	/// </summary>
	const int MaxIndexedCells = 256;

	/// <summary>
	/// Sectors by the cells of <see cref="WantedCellSize"/> their loading box at <see cref="StreamingScale"/> covers,
	/// so a wanted pass only tests those around the camera. See <see cref="WantedCells"/>.
	/// </summary>
	Dictionary<(int X, int Y), List<WorldSector>> _wantedCells;
	IReadOnlyList<WorldSector> _wantedCellsOf;
	float _wantedCellsScale;
	float _wantedCellsInteriorDistance;

	/// <summary>
	/// Sectors every wanted pass tests: the always loaded ones, and those too large to index.
	/// </summary>
	readonly List<WorldSector> _alwaysTested = [];

	readonly List<StreamedSector> _unloading = [];
	readonly List<StreamedSector> _ready = [];

	readonly WorldWater _water = new();

	/// <summary>
	/// Time since this frame's update began, and since the last one did: the length of a frame.
	/// </summary>
	readonly Stopwatch _frame = new();
	readonly Stopwatch _sinceFrame = new();
	double _budget;
	TimeSince _sinceUpdate;
	TimeSince _sinceCapture;
	int _nextQueued;
	Vector3 _camera;
	Vector3 _gameCamera;

	// For the overlay: objects placed and drawn as of the last wanted pass, and main thread time last frame
	int _objectCount;
	int _visibleCount;
	double _lastFrameMs;

	/// <summary>
	/// Every enabled streamer: the editor's, and the game's while it plays.
	/// </summary>
	static readonly List<NightCityStreamer> Streamers = [];

	bool OutOfTime => _frame.Elapsed.TotalMilliseconds >= _budget;

	protected override void OnEnabled()
	{
		FindMount();
		Streamers.Add( this );

		// The editor's scene stops updating while the game plays, so its streamer never gets to unload what it holds
		// (see OnUpdate): the game's streamer has it make room as it starts
		if ( Scene.IsEditor ) return;

		foreach ( var streamer in Streamers )
			if ( streamer.Scene.IsEditor ) streamer.UnloadAll();
	}

	void FindMount()
	{
		_mount = Sandbox.Mounting.Directory.Get( GameMount.MountIdent ) as GameMount;
		_models = _mount?.Models;
		_sinceUpdate = UpdateInterval;
	}

	protected override void OnDisabled()
	{
		Streamers.Remove( this );
		UnloadAll();
	}

	protected override void OnUpdate()
	{
		// A remount (after a code reload, say) replaces the mount or its models, and frees what the sectors were drawn
		// with: drop them and start over. Reads still running belong to the old mount, and a code reload can leave them
		// never finishing: forget them, or they'd count against the read limit for good.
		if ( _mount is not { IsMounted: true } || _mount.Models != _models )
		{
			UnloadAll();
			_leaving.Clear();
			FindMount();
		}

		// While the game runs, its own copy of the scene streams; the editor's would only double the work and memory
		if ( _mount is not { IsMounted: true } || (Scene.IsEditor && Game.IsPlaying) )
		{
			UnloadAll();
			return;
		}

		if ( ViewCamera is not { } camera ) return;

		var frameLength = Math.Min( _sinceFrame.Elapsed.TotalMilliseconds, LongestSharedFrame );
		_sinceFrame.Restart();
		_frame.Restart();
		_budget = Math.Max( FrameBudget, frameLength * SlowFrameShare );

		Travel( camera.WorldPosition );
		if ( _sinceUpdate >= UpdateInterval )
		{
			_sinceUpdate = 0;
			UpdateWanted( _gameCamera );
		}

		UpdateVisibility();
		UpdateLights();
		ReleaseLeaving();
		StartReads();
		Build();
		CaptureProbes();
		_water.FillOcean( GameObject );
		_water.Update( GameObject );
		_lastFrameMs = _frame.Elapsed.TotalMilliseconds;
	}

	/// <summary>
	/// The camera to stream around: the editor's viewport while editing, the scene's main camera while playing.
	/// </summary>
	CameraComponent ViewCamera => Scene.IsEditor ? Application.Editor?.Camera : Scene.Camera;

	/// <summary>
	/// Unload sectors that are now too far, and queue the ones in range that aren't streamed yet, nearest first.
	/// Only the sectors indexed around the camera are tested for loading.
	/// </summary>
	void UpdateWanted( Vector3 camera )
	{
		var cells = WantedCells;
		var position = new Vector2( camera.x, camera.y );

		_queue.Clear();
		_nextQueued = 0;
		_objectCount = 0;
		_visibleCount = 0;

		foreach ( var streamed in _sectors.Values )
		{
			var sector = streamed.Sector;
			streamed.Distance = Vector2.DistanceBetween( sector.Center, position );
			_objectCount += streamed.Placements.Count;
			_visibleCount += streamed.Placements.Drawn;

			var standInPending = StandInPending( sector );
			if ( standInPending != streamed.StandInPending )
			{
				streamed.StandInPending = standInPending;
				streamed.ForceVisibility = true;
			}

			if ( !IsAlwaysLoaded( sector ) && !standInPending && !InLoadRange( sector, camera, UnloadMargin ) )
				_unloading.Add( streamed );
		}

		foreach ( var streamed in _unloading )
			Unload( streamed );
		_unloading.Clear();

		foreach ( var sector in _alwaysTested )
			Want( sector, camera, position );

		if ( cells.TryGetValue( (WantedCell( camera.x ), WantedCell( camera.y )), out var candidates ) )
		{
			foreach ( var sector in candidates )
				Want( sector, camera, position );
		}

		// Larger sectors first: their buildings and terrain proxies make up the skyline, and stand in until the
		// detail around the camera arrives
		_queue.Sort( static ( a, b ) => (a.Distance / a.Sector.Size).CompareTo( b.Distance / b.Sector.Size ) is var order and not 0 ? order : b.Sector.Size.CompareTo( a.Sector.Size ) );
	}

	void Want( WorldSector sector, Vector3 camera, Vector2 position )
	{
		if ( _sectors.ContainsKey( sector ) ) return;
		if ( !IsAlwaysLoaded( sector ) && !InLoadRange( sector, camera ) ) return;

		_queue.Add( (sector, Vector2.DistanceBetween( sector.Center, position )) );
	}

	/// <summary>
	/// Whether the camera is close enough for a sector to load, or with <paramref name="margin"/> above 1, to stay:
	/// inside its streaming box at <see cref="StreamingScale"/> or above it, or for an interior, within
	/// <see cref="InteriorDistance"/> of its content.
	/// </summary>
	bool InLoadRange( WorldSector sector, Vector3 camera, float margin = 1 ) => sector.IsInterior
		? sector.IsNear( camera, InteriorDistance * margin )
		: sector.InRange( camera, StreamingScale * margin );

	/// <summary>
	/// Half the extents of the region <see cref="InLoadRange"/> loads a sector within.
	/// </summary>
	Vector3 LoadReach( WorldSector sector ) => sector.IsInterior ? sector.Reach( InteriorDistance ) : sector.Box.Size * 0.5f * StreamingScale;

	static int WantedCell( float coordinate ) => (int)MathF.Floor( coordinate / WantedCellSize );

	/// <summary>
	/// The sector index for wanted passes, rebuilt when the sectors, <see cref="StreamingScale"/> or
	/// <see cref="InteriorDistance"/> change.
	/// </summary>
	Dictionary<(int X, int Y), List<WorldSector>> WantedCells
	{
		get
		{
			if ( _wantedCellsOf == _mount.WorldSectors && _wantedCellsScale == StreamingScale && _wantedCellsInteriorDistance == InteriorDistance ) return _wantedCells;

			_wantedCells = [];
			_alwaysTested.Clear();
			foreach ( var sector in _mount.WorldSectors )
			{
				var center = sector.Box.Center;
				var extents = LoadReach( sector );
				var (minX, maxX) = (WantedCell( center.x - extents.x ), WantedCell( center.x + extents.x ));
				var (minY, maxY) = (WantedCell( center.y - extents.y ), WantedCell( center.y + extents.y ));

				if ( IsAlwaysLoaded( sector ) || (long)(maxX - minX + 1) * (maxY - minY + 1) > MaxIndexedCells )
				{
					_alwaysTested.Add( sector );
					continue;
				}

				for ( var x = minX; x <= maxX; x++ )
				{
					for ( var y = minY; y <= maxY; y++ )
					{
						if ( !_wantedCells.TryGetValue( (x, y), out var sectors ) ) _wantedCells[(x, y)] = sectors = [];
						sectors.Add( sector );
					}
				}
			}

			_wantedCellsOf = _mount.WorldSectors;
			_wantedCellsScale = StreamingScale;
			_wantedCellsInteriorDistance = InteriorDistance;
			return _wantedCells;
		}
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
	/// Where the detail replacing a proxy at a game-space point stands. Pending while a sector replacing it there is
	/// wanted (streaming, or the camera is in its range) but not built yet; sectors the camera won't load from where it
	/// is don't hold it up, or a proxy would linger over detail that has long arrived. Built once every sector of the
	/// level just finer than the proxy's there is: that's where the buildings a proxy stands in for live (a 256 m
	/// sector's proxies cover 128 m sectors' detail), while finer levels hold props, which can't replace a building.
	/// </summary>
	PlacementSet.Replacement ReplacementState( WorldSector[] replacements, Vector3 point )
	{
		if ( replacements is null ) return PlacementSet.Replacement.None;

		var level = 0f;
		foreach ( var sector in replacements )
			level = Math.Max( level, sector.Size );

		var covered = false;
		var levelBuilt = true;
		foreach ( var sector in replacements )
		{
			if ( !sector.Contains( point, StreamingScale ) ) continue;

			var isBuilt = _sectors.TryGetValue( sector, out var streamed ) && streamed.Built;
			if ( !isBuilt && (streamed is not null || sector.InRange( _gameCamera, StreamingScale )) ) return PlacementSet.Replacement.Pending;

			if ( sector.Size != level ) continue;
			covered = true;
			levelBuilt &= isBuilt;
		}

		return covered && levelBuilt ? PlacementSet.Replacement.Built : PlacementSet.Replacement.None;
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
				if ( candidate.InRange( _gameCamera, StreamingScale ) && !IsBuilt( candidate ) )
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

	/// <summary>
	/// Place a built model. Proxies are drawn between <paramref name="hideWithin"/> and <paramref name="hideBeyond"/>
	/// meters from the camera, and those that <paramref name="yieldsToDetail"/> give way to their detail wherever it's
	/// built. Everything else is drawn out to the game's <paramref name="streamingDistance"/>, where it hands over to a
	/// proxy, but no further than a distance that grows with its size, so small props drop out sooner. Copies of an
	/// opaque model that's <paramref name="shared"/> join their area's batch. Drawn from the next visibility pass.
	/// </summary>
	void Place( StreamedSector sector, ModelAsset asset, Transform transform, bool shared, float hideWithin = 0, float hideBeyond = 0, float streamingDistance = 0, bool yieldsToDetail = false )
	{
		var bounds = asset.Model.Bounds.Transform( transform );
		var radius = bounds.Size.Length * 0.5f;
		var castShadows = radius >= MinShadowRadius;

		var bySize = MathF.Max( radius * DrawDistanceScale, MinDrawDistance );
		var min = hideWithin * RedSpace.MetersToInches;
		var handover = hideBeyond > 0 ? hideBeyond * RedSpace.MetersToInches
			: streamingDistance > 0 && streamingDistance * RedSpace.MetersToInches <= bySize ? streamingDistance * RedSpace.MetersToInches
			: 0;
		var max = handover > 0 ? handover : bySize;
		var replacements = min > 0 ? Replacements( sector.Sector, RedSpace.ToGame( bounds.Center ) ) : null;

		int group;
		int target;
		if ( shared && asset.Draw.Opaque )
		{
			var key = (asset, castShadows, (int)MathF.Floor( bounds.Center.x / BatchTileSize ), (int)MathF.Floor( bounds.Center.y / BatchTileSize ));
			if ( !sector.BatchKeys.TryGetValue( key, out group ) )
			{
				var batch = new InstanceBatch( Scene.SceneWorld, asset.Model, asset.Draw.LodDistances.Length, castShadows );
				batch.Tags.Add( WorldTag );

				group = sector.Batches.Count;
				sector.Batches.Add( batch );
				sector.BatchLods.Add( asset.Draw.LodDistances );
				sector.BatchKeys[key] = group;
			}

			target = sector.Batches[group].Add( transform, bounds );
		}
		else
		{
			var scene = new SceneObject( Scene.SceneWorld, asset.Model, transform ) { RenderingEnabled = false };
			scene.Flags.CastShadows = castShadows;
			scene.Tags.Add( WorldTag );

			group = -1;
			target = sector.Objects.Count;
			sector.Objects.Add( scene );
		}

		sector.Placements.Add( bounds.Center, min, max, handover > 0, replacements, yieldsToDetail, group, target );
	}

	void StartReads()
	{
		if ( _nextQueued >= _queue.Count ) return;

		var reading = 0;
		var waiting = 0;
		foreach ( var sector in _sectors.Values )
		{
			if ( !sector.IsRead ) reading++;
			else if ( !sector.Built ) waiting++;
		}

		foreach ( var sector in _leaving )
			if ( !sector.IsRead ) reading++;

		if ( waiting >= MaxWaitingSectors ) return;

		var mount = _mount;
		for ( ; reading < MaxConcurrentReads && _nextQueued < _queue.Count; _nextQueued++ )
		{
			var (sector, distance) = _queue[_nextQueued];
			if ( _sectors.ContainsKey( sector ) ) continue;

			_sectors[sector] = new StreamedSector( sector, GameTask.RunInThreadAsync( () => Read( mount, sector ) ) ) { Distance = distance };
			_visibilityOrderChanged = true;
			_streamingChanges++;
			reading++;
		}
	}

	/// <summary>
	/// Worker thread: read the sector's placements, take a share of each model it places, which decodes those that
	/// weren't in use yet, and pose its bended meshes. A bended mesh that can't be read is left out rather than failing
	/// the sector.
	/// </summary>
	static SectorData Read( GameMount mount, WorldSector sector )
	{
		var content = SectorReader.Read( mount, sector.Source, Vector3.Zero, null );
		var cache = mount.Models;

		var models = new Dictionary<ulong, ModelAsset>();
		foreach ( var placement in content.Meshes )
		{
			if ( !models.ContainsKey( placement.Mesh.Hash ) )
				models[placement.Mesh.Hash] = cache.Acquire( placement.Mesh );
		}

		var bended = new ModelAsset[content.Bended.Count];
		for ( var i = 0; i < bended.Length; i++ )
		{
			try
			{
				bended[i] = cache.Hold( BendedMesh.Prepare( mount, content.Bended[i].Entry, content.Containers ) );
			}
			catch ( Exception e ) when ( e is InvalidDataException or FileNotFoundException or NotSupportedException )
			{
				Log.Warning( $"Couldn't bend {content.Bended[i].Entry.Mesh} in {content.Name}: {e.Message}" );
			}
		}

		content.Containers = [];
		return new SectorData( content, models, bended, PlacedBounds( content ) );
	}

	static BBox? PlacedBounds( SectorContent content )
	{
		var count = 0;
		var mins = new Vector3( float.MaxValue );
		var maxs = new Vector3( float.MinValue );

		void Add( Vector3 position )
		{
			var point = RedSpace.ToGame( position );
			mins = new Vector3( MathF.Min( mins.x, point.x ), MathF.Min( mins.y, point.y ), MathF.Min( mins.z, point.z ) );
			maxs = new Vector3( MathF.Max( maxs.x, point.x ), MathF.Max( maxs.y, point.y ), MathF.Max( maxs.z, point.z ) );
			count++;
		}

		foreach ( var placement in content.Meshes ) Add( placement.Transform.Position );
		foreach ( var placement in content.Bended ) Add( placement.Transform.Position );
		foreach ( var light in content.Lights ) Add( light.Transform.Position );
		foreach ( var probe in content.Probes ) Add( probe.Transform.Position );

		return count == 0 ? null : new BBox( mins, maxs );
	}

	void Build()
	{
		_ready.Clear();
		foreach ( var sector in _sectors.Values )
			if ( !sector.Built && sector.IsRead ) _ready.Add( sector );

		if ( _ready.Count == 0 ) return;
		_ready.Sort( static ( a, b ) => a.Distance.CompareTo( b.Distance ) );

		foreach ( var sector in _ready )
		{
			if ( OutOfTime ) return;
			if ( sector.Content is null )
			{
				if ( OutOfReach( sector ) )
				{
					Unload( sector );
					continue;
				}

				if ( !Begin( sector ) ) continue;
			}

			if ( !Continue( sector ) ) return;
		}
	}

	/// <summary>
	/// Whether a read interior turns out not to be near the camera once where it places things is known: it's then
	/// dropped without being built, and not wanted again until the camera comes close.
	/// </summary>
	bool OutOfReach( StreamedSector sector )
	{
		var world = sector.Sector;
		if ( !world.IsInterior || sector.Reading is not { IsCompletedSuccessfully: true } reading ) return false;

		if ( !world.IsContentKnown ) world.LearnContent( reading.Result.Placed );
		return !InLoadRange( world, _gameCamera, UnloadMargin );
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
			_streamingChanges++;
			return false;
		}

		sector.Content = sector.Reading.Result.Content;
		sector.Unbuilt = [.. sector.Reading.Result.Models.Values.Where( m => m is not null )];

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
		var data = sector.Reading.Result;

		for ( ; sector.NextMesh < sector.Unbuilt.Length; sector.NextMesh++ )
		{
			if ( OutOfTime ) return false;

			_models.Build( sector.Unbuilt[sector.NextMesh] );
		}

		for ( ; sector.NextPlacement < content.Meshes.Count; sector.NextPlacement++ )
		{
			if ( sector.NextPlacement % PlacementsPerCheck == 0 && OutOfTime ) return false;

			var placement = content.Meshes[sector.NextPlacement];
			if ( data.Models[placement.Mesh.Hash] is not { Model.IsError: false } asset ) continue;

			// The game's far-hide hands a stand-in over to a coarser one. The coarsest buildings and roads have nothing
			// to hand over to; terrain is covered at every level, the coarsest reaching past the far end of the map.
			var hideBeyond = placement.HideBeyond > 0 && IsAlwaysLoaded( sector.Sector ) && !placement.IsTerrain ? float.PositiveInfinity : placement.HideBeyond;
			Place( sector, asset, placement.Transform, shared: true, placement.HideWithin, hideBeyond, placement.StreamingDistance, placement.YieldsToDetail );
		}

		for ( ; sector.NextBended < data.Bended.Length; sector.NextBended++ )
		{
			if ( OutOfTime ) return false;
			if ( data.Bended[sector.NextBended] is not { } asset ) continue;

			if ( _models.Build( asset ) is { IsError: false } )
				Place( sector, asset, content.Bended[sector.NextBended].Transform, shared: false );
		}

		for ( ; sector.NextProbe < content.Probes.Count; sector.NextProbe++ )
		{
			if ( OutOfTime ) return false;

			sector.Probes.Add( WorldProbes.Create( sector.Root, content.Probes[sector.NextProbe] ) );
		}

		AddLights( sector, content.Lights );
		sector.Water = content.Water;
		_water.Add( content.Water );

		sector.Built = true;
		_streamingChanges++;
		sector.SinceBuilt = 0;
		sector.Content = null;
		sector.Unbuilt = null;
		data.Content = null;
		return true;
	}

	void Unload( StreamedSector sector )
	{
		_sectors.Remove( sector.Sector );
		_leaving.Add( sector );
		_visibilityOrderChanged = true;
		_streamingChanges++;
	}

	/// <summary>
	/// Release streamed out sectors whose reads have finished: as many as the frame allows, or all of them.
	/// A read can't be cancelled, so a sector still reading waits for it before giving back the models it took.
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
	/// Destroy what a sector built and give back its models, built or not.
	/// </summary>
	void Release( StreamedSector sector )
	{
		sector.Root?.Destroy();
		sector.Root = null;
		sector.Lights = [];
		sector.LightsLit = 0;

		foreach ( var scene in sector.Objects )
			scene.Delete();
		sector.Objects.Clear();

		foreach ( var batch in sector.Batches )
			batch.Delete();
		sector.Batches.Clear();
		sector.BatchLods.Clear();
		sector.BatchKeys.Clear();
		sector.Placements = new();
		sector.Probes.Clear();

		if ( sector.Water is not null )
		{
			_water.Remove( sector.Water );
			sector.Water = null;
		}

		sector.Content = null;
		sector.Unbuilt = null;

		if ( sector.Reading is not { IsCompletedSuccessfully: true } reading ) return;

		foreach ( var asset in reading.Result.Models.Values )
			if ( asset is not null ) _models.Release( asset );

		foreach ( var asset in reading.Result.Bended )
			if ( asset is not null ) _models.Release( asset );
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
}
