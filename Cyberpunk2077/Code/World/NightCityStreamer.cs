using System.Diagnostics;

namespace Cyberpunk2077;

/// <summary>
/// Streams Night City's sectors in and out around the scene's camera, so the whole city can be explored in one scene.
/// </summary>
/// <remarks>
/// A sector loads while the camera is in its streaming box, the volume the game itself loads it within, and unloads
/// once the camera is a little further out. The game's sector levels do the rest: level 0 holds small detail and each
/// level up holds larger content with a larger box, so buildings and terrain appear from kilometers away while props
/// stream in nearby. What a loaded sector draws follows the game's own distances (see
/// <see cref="NightCityStreamer.UpdateVisibility"/>), and its collision is built close to the camera (see
/// <see cref="NightCityStreamer.CollisionDistance"/>).
/// <para>
/// Sectors are read and their meshes decoded on worker threads. Models and scene objects can only be created on the
/// main thread, which spends a bounded slice of each frame on them (<see cref="FrameBudget"/>), nearest in view first.
/// A sector holds a share of every model it places from its read until it's released: models, materials and textures
/// no streamed sector uses any more are freed (<see cref="ModelCache"/>).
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
	/// Milliseconds of main thread time the streamer spends building and releasing sectors per frame. Slow frames get a
	/// quarter of their length instead, when that's more: a fixed few milliseconds of a slow frame would leave the city
	/// taking minutes to appear.
	/// </summary>
	[Property, Range( 1, 16 )]
	public float FrameBudget { get; set; } = 8;

	/// <summary>
	/// Sectors read on worker threads at the same time.
	/// </summary>
	[Property, Range( 1, 32 )]
	public int MaxConcurrentReads { get; set; } = 8;

	/// <summary>
	/// Interiors (what's inside buildings) load only within this many meters of their grid cell, rather than within
	/// their streaming box: there are thousands, and they can't be seen from outside.
	/// </summary>
	[Property, Range( 0, 100 )]
	public float InteriorDistance { get; set; } = 10;

	/// <summary>
	/// Sectors unload once the camera is outside their range grown this much further, so they don't churn at its edge.
	/// </summary>
	const float UnloadMargin = 1.2f;

	/// <summary>
	/// Seconds between deciding which sectors load and unload.
	/// </summary>
	const float UpdateInterval = 0.25f;

	/// <summary>
	/// Sectors that may wait, read and decoded, for the main thread to build them: reading further ahead than the
	/// builds keep up with would only pile up decoded meshes.
	/// </summary>
	const int MaxWaitingSectors = 16;

	/// <summary>
	/// Placements built between checks of the frame budget.
	/// </summary>
	const int PlacementsPerCheck = 256;

	/// <summary>
	/// Seconds a sector waits after it's built before its reflection probes capture, so the neighbouring sectors they
	/// see have streamed in too, and seconds between captures, each of which renders the city six times.
	/// </summary>
	const float ProbeSettleTime = 3;
	const float ProbeCaptureInterval = 0.2f;

	/// <summary>
	/// Tag on every streamed scene object, so a capture or render can include or leave out the city.
	/// </summary>
	internal const string WorldTag = "cp2077_world";

	/// <summary>
	/// A sector read on a worker thread: its placements, a share of the model of each mesh it places (null for a
	/// mesh that's missing), its bended meshes posed and decoded (null for one that couldn't be), and how long it took.
	/// </summary>
	sealed record SectorData( SectorContent Content, Dictionary<ulong, ModelAsset> Models, ModelAsset[] Bended, double ReadMs );

	sealed class StreamedSector( WorldSector sector, Task<SectorData> reading )
	{
		public WorldSector Sector { get; } = sector;
		public Task<SectorData> Reading { get; } = reading;

		/// <summary>
		/// The read has finished, or was lost to a hotload (which leaves the task null).
		/// </summary>
		public bool IsRead => Reading is null || Reading.IsCompleted;
		public float Distance;
		public float Priority;
		public bool Built;
		public TimeSince SinceBuilt;

		/// <summary>
		/// Main thread time its build has taken so far, over every frame it's been built across.
		/// </summary>
		public double BuildMs;

		// How far the build has got
		public ModelAsset[] Models;
		public int NextModel;
		public int NextPlacement;
		public int NextBended;

		/// <summary>
		/// Holds the sector's lights and probes. Meshes are bare scene objects, far lighter than a GameObject each.
		/// </summary>
		public GameObject Root;
		public readonly List<StreamedObject> Objects = [];
		public readonly List<InstanceBatch> Batches = [];
		public readonly Dictionary<(ModelAsset Model, bool Shadows, int X, int Y), InstanceBatch> BatchKeys = [];
		public StreamedLight[] Lights = [];
		public BBox LightBounds;
		public float LightReach;
		public int LightsLit;
		public readonly List<EnvmapProbe> Probes = [];
		public List<WaterPlacement> Water;
		public StreamedCollision[] Collision = [];
	}

	GameMount _mount;

	/// <summary>
	/// The mount's models as of the last frame. The mount replaces them when it mounts again, which frees what the
	/// streamed sectors were drawn with.
	/// </summary>
	ModelCache _models;

	readonly Dictionary<WorldSector, StreamedSector> _sectors = [];
	readonly List<StreamedSector> _unloading = [];

	/// <summary>
	/// Sectors in range that aren't streamed yet, in the order they stream (see <see cref="Priority"/>), and the next
	/// to start reading.
	/// </summary>
	readonly List<(WorldSector Sector, float Distance, float Priority)> _queue = [];
	int _nextQueued;

	/// <summary>
	/// Sectors streamed out, released a few per frame (and only once their read finishes) so leaving an area doesn't
	/// stall on deleting tens of thousands of objects at once.
	/// </summary>
	readonly List<StreamedSector> _leaving = [];

	readonly WorldWater _water = new();
	GroundCapture _ground;

	/// <summary>
	/// Time since this frame's update began, and since the last one did: the length of a frame.
	/// </summary>
	readonly Stopwatch _frame = new();
	readonly Stopwatch _sinceFrame = new();
	double _budget;
	double _lastFrameMs;
	TimeSince _sinceUpdate;
	TimeSince _sinceCapture;
	Vector3 _camera;
	Vector3 _gameCamera;
	Vector2 _gameForward;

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

		var frameLength = Math.Min( _sinceFrame.Elapsed.TotalMilliseconds, 200 );
		_sinceFrame.Restart();
		_frame.Restart();
		_budget = Math.Max( FrameBudget, frameLength * 0.25f );

		_camera = camera.WorldPosition;
		_gameCamera = RedSpace.ToGame( _camera );
		var ahead = RedSpace.ToGame( _camera + camera.WorldRotation.Forward * RedSpace.MetersToInches ) - _gameCamera;
		_gameForward = new Vector2( ahead.x, ahead.y ).Normal;

		_phaseStart = 0;
		if ( _sinceUpdate >= UpdateInterval )
		{
			_sinceUpdate = 0;
			UpdateWanted();
			UpdateWantedCollision();
		}
		Mark( Phase.Deciding );

		ReleaseLeaving();
		Mark( Phase.Releasing );
		StartReads();
		Mark( Phase.Reads );

		// What the player stands on comes before more of the view
		BuildCollision();
		Mark( Phase.Collision );
		Build();
		Mark( Phase.Building );
		UpdateVisibility();
		_ground ??= new GroundCapture( GameObject );
		_ground.Update( _camera );
		Mark( Phase.Visibility );
		UpdateLights();
		Mark( Phase.Lights );
		CaptureProbes();
		Mark( Phase.Probes );
		_water.FillOcean( GameObject );
		_water.Update( GameObject );
		Mark( Phase.Water );

		_lastFrameMs = _frame.Elapsed.TotalMilliseconds;
		RecordFrame( frameLength );
	}

	/// <summary>
	/// The camera to stream around: the editor's viewport while editing, the scene's main camera while playing.
	/// </summary>
	CameraComponent ViewCamera => Scene.IsEditor ? Application.Editor?.Camera : Scene.Camera;

	/// <summary>
	/// Unload the sectors the camera has left, and queue those it's in range of that aren't streamed yet.
	/// </summary>
	void UpdateWanted()
	{
		var position = new Vector2( _gameCamera.x, _gameCamera.y );

		foreach ( var streamed in _sectors.Values )
		{
			streamed.Distance = Vector2.DistanceBetween( streamed.Sector.Center, position );
			streamed.Priority = Priority( streamed.Sector, streamed.Distance );
			if ( !InRange( streamed.Sector, UnloadMargin ) ) _unloading.Add( streamed );
		}

		foreach ( var streamed in _unloading )
			Unload( streamed );
		_unloading.Clear();

		_queue.Clear();
		_nextQueued = 0;
		foreach ( var sector in _mount.WorldSectors )
		{
			if ( !_sectors.ContainsKey( sector ) && InRange( sector ) )
			{
				var distance = Vector2.DistanceBetween( sector.Center, position );
				_queue.Add( (sector, distance, Priority( sector, distance )) );
			}
		}

		// Nearest relative to size first, larger first at a tie: the larger sectors' buildings and terrain make up the
		// skyline, and stand in until the detail around the camera arrives
		_queue.Sort( static ( a, b ) => (a.Priority / a.Sector.Size).CompareTo( b.Priority / b.Sector.Size ) is var order and not 0 ? order : b.Sector.Size.CompareTo( a.Sector.Size ) );
	}

	/// <summary>
	/// A sector's distance as the camera sees it, which sets the order sectors read and build in: as it is ahead, half
	/// as far again to the side and twice as far behind, so what's in view arrives first. Only the order follows the
	/// view, never whether a sector loads, so turning around doesn't unload anything. A sector around the camera
	/// (within half its size) is as near as it is, whichever way the camera faces.
	/// </summary>
	float Priority( WorldSector sector, float distance )
	{
		if ( distance <= sector.Size * 0.5f ) return distance;

		var toward = (sector.Center - new Vector2( _gameCamera.x, _gameCamera.y )) / distance;
		return distance * (1.5f - 0.5f * Vector2.Dot( toward, _gameForward ));
	}

	/// <summary>
	/// Whether the camera is in a sector's range: its streaming box at <see cref="StreamingScale"/> (or anywhere above
	/// it), or for an interior, within <see cref="InteriorDistance"/> of its cell. <paramref name="margin"/> grows it.
	/// </summary>
	bool InRange( WorldSector sector, float margin = 1 ) => sector.IsInterior
		? sector.IsNear( _gameCamera, InteriorDistance * margin )
		: sector.InRange( _gameCamera, StreamingScale * margin );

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
			var (sector, distance, priority) = _queue[_nextQueued];
			if ( _sectors.ContainsKey( sector ) ) continue;

			_sectors[sector] = new StreamedSector( sector, GameTask.RunInThreadAsync( () => Read( mount, sector ) ) ) { Distance = distance, Priority = priority };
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
		var started = Stopwatch.GetTimestamp();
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
		return new SectorData( content, models, bended, ElapsedMs( started ) );
	}

	/// <summary>
	/// Build the sectors that have been read, nearest in view first (see <see cref="Priority"/>), as far as the frame allows.
	/// </summary>
	void Build()
	{
		StreamedSector next;
		while ( !OutOfTime && (next = NextToBuild()) is not null )
		{
			var started = _frame.Elapsed.TotalMilliseconds;
			var built = Continue( next );
			next.BuildMs += _frame.Elapsed.TotalMilliseconds - started;
			if ( !built ) return;

			RecordBuilt( next );
		}
	}

	StreamedSector NextToBuild()
	{
		StreamedSector nearest = null;
		foreach ( var sector in _sectors.Values )
		{
			if ( !sector.Built && sector.IsRead && (nearest is null || sector.Priority < nearest.Priority) )
				nearest = sector;
		}

		return nearest;
	}

	/// <summary>
	/// Build as much of a sector as the frame allows: its models, then its placements, bended meshes, probes, lights
	/// and water. False when the budget ran out first. A sector whose read failed is kept as built and empty, so it
	/// isn't read again until it streams out and back in.
	/// </summary>
	bool Continue( StreamedSector sector )
	{
		if ( sector.Reading is not { IsCompletedSuccessfully: true } )
		{
			if ( sector.Reading?.Exception is { } failure )
				Log.Warning( failure.InnerException ?? failure, $"Couldn't stream {sector.Sector.Source.Sector}" );

			sector.Built = true;
			return true;
		}

		var data = sector.Reading.Result;
		var content = data.Content;
		if ( sector.Models is null )
		{
			sector.Models = [.. data.Models.Values];
			sector.Root = new GameObject( GameObject, true, content.Name ) { NetworkMode = NetworkMode.Never };
			sector.Root.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.Hidden;
		}

		for ( ; sector.NextModel < sector.Models.Length; sector.NextModel++ )
		{
			if ( OutOfTime ) return false;
			if ( sector.Models[sector.NextModel] is { } asset ) _models.Build( asset );
		}

		for ( ; sector.NextPlacement < content.Meshes.Count; sector.NextPlacement++ )
		{
			if ( sector.NextPlacement % PlacementsPerCheck == 0 && OutOfTime ) return false;

			var placement = content.Meshes[sector.NextPlacement];
			if ( data.Models[placement.Mesh.Hash] is { Model.IsError: false } asset )
				Place( sector, asset, placement.Transform, placement.HideWithin, FarHide( sector.Sector, placement ), placement.StreamingDistance, ground: placement.IsGround );
		}

		for ( ; sector.NextBended < data.Bended.Length; sector.NextBended++ )
		{
			if ( OutOfTime ) return false;
			if ( data.Bended[sector.NextBended] is { } asset && _models.Build( asset ) is { IsError: false } )
				Place( sector, asset, content.Bended[sector.NextBended].Transform, batched: false );
		}

		foreach ( var batch in sector.Batches )
			batch.Finish();

		foreach ( var probe in content.Probes )
			sector.Probes.Add( WorldProbes.Create( sector.Root, probe ) );

		AddLights( sector, content.Lights );
		sector.Water = content.Water;
		_water.Add( content.Water );
		sector.Collision = [.. content.Collision.Select( entry => new StreamedCollision( sector, entry ) )];

		sector.Built = true;
		sector.SinceBuilt = 0;
		_drawing.Add( sector );
		Decide( sector );

		// The proxies it replaces can give way now: go round the rest again
		_visibilityLeft = _drawing.Count;
		return true;
	}

	void Unload( StreamedSector sector )
	{
		_sectors.Remove( sector.Sector );
		_drawing.Remove( sector );
		_leaving.Add( sector );

		// The proxies it replaced must show again
		_visibilityLeft = _drawing.Count;
	}

	/// <summary>
	/// Release streamed out sectors whose reads have finished: as many as the frame allows, or all of them. A read
	/// can't be cancelled, so a sector still reading waits for it before giving back the models it took.
	/// </summary>
	void ReleaseLeaving( bool all = false )
	{
		for ( var i = _leaving.Count - 1; i >= 0; i-- )
		{
			if ( !all && OutOfTime ) return;
			if ( !_leaving[i].IsRead ) continue;

			Release( _leaving[i] );
			_leaving.RemoveAt( i );
			_releasedRate.Add();
		}
	}

	/// <summary>
	/// Destroy what a sector built and give back its models, built or not.
	/// </summary>
	void Release( StreamedSector sector )
	{
		sector.Root?.Destroy();
		sector.Root = null;

		// A hotload that reshapes these types can leave entries it couldn't carry over empty
		foreach ( var drawn in sector.Objects )
			drawn?.Object?.Delete();
		sector.Objects.Clear();

		foreach ( var batch in sector.Batches )
			batch.Delete();
		sector.Batches.Clear();
		sector.BatchKeys.Clear();
		sector.Lights = [];
		sector.Probes.Clear();
		sector.Collision = [];

		if ( sector.Water is not null )
		{
			_water.Remove( sector.Water );
			sector.Water = null;
		}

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
		_ground?.Dispose();
		_ground = null;
		_wantedCollision.Clear();

		_queue.Clear();
		_nextQueued = 0;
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
}
