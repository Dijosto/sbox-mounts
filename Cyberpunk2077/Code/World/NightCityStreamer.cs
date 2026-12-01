using Cyberpunk2077.Red;
using System.Diagnostics;

namespace Cyberpunk2077;

/// <summary>
/// Streams Night City's sectors in and out around the scene's camera, so the whole city can be explored in one scene.
/// </summary>
/// <remarks>
/// A sector loads when the camera comes within <see cref="DistanceScale"/> times its own size of it, and unloads a little
/// further out. The game's sector levels do the rest: level 0 holds small detail on a 64 m grid and each level up doubles
/// the grid and holds larger content, so buildings and terrain appear from kilometers away while props stream in nearby.
/// <para>
/// Sectors are read and their meshes decoded on worker threads. Models, materials and objects can only be created on the
/// main thread, which spends at most <see cref="FrameBudget"/> milliseconds a frame on them, nearest sectors first.
/// Models no streamed sector uses any more are released so they can be freed.
/// </para>
/// </remarks>
[Title( "Night City Streamer" ), Category( "Cyberpunk 2077" ), Icon( "location_city" )]
public sealed class NightCityStreamer : Component
{
	/// <summary>
	/// How far away sectors load, as a multiple of their size: 3 loads 64 m detail sectors within 192 m.
	/// </summary>
	[Property, Range( 1, 8 )]
	public float DistanceScale { get; set; } = 3;

	/// <summary>
	/// Milliseconds of main thread time spent per frame building streamed sectors.
	/// </summary>
	[Property, Range( 1, 16 )]
	public float FrameBudget { get; set; } = 4;

	/// <summary>
	/// Sectors read on worker threads at the same time.
	/// </summary>
	[Property, Range( 1, 16 )]
	public int MaxConcurrentReads { get; set; } = 4;

	/// <summary>
	/// Sectors unload this much further out than they load, so they don't churn at the edge.
	/// </summary>
	const float UnloadMargin = 1.25f;

	/// <summary>
	/// Seconds between recomputing which sectors are wanted.
	/// </summary>
	const float UpdateInterval = 0.25f;

	/// <summary>
	/// Placements created between checks of the frame budget.
	/// </summary>
	const int PlacementsPerCheck = 64;

	sealed class StreamedSector( WorldSector sector, Task<SectorContent> reading )
	{
		public WorldSector Sector { get; } = sector;
		public Task<SectorContent> Reading { get; } = reading;
		public float Distance;

		// Set once building starts, cleared once it's done
		public SectorContent Content;
		public Dictionary<ulong, Model> Models;

		// Unique meshes in build order; the first NextMesh of them hold a model reference
		public RedResourceRef[] Meshes;
		public int NextMesh;
		public int NextPlacement;
		public int NextLight;

		public GameObject Root;
		public bool Built;
	}

	GameMount _mount;
	readonly Dictionary<WorldSector, StreamedSector> _sectors = [];
	readonly List<(WorldSector Sector, float Distance)> _queue = [];
	readonly List<StreamedSector> _abandoned = [];
	readonly Dictionary<ulong, int> _modelUsers = [];
	readonly Stopwatch _frame = new();
	TimeSince _sinceUpdate;
	int _nextQueued;

	bool OutOfTime => _frame.Elapsed.TotalMilliseconds >= FrameBudget;

	protected override void OnEnabled()
	{
		_mount = Sandbox.Mounting.Directory.Get( "cyberpunk2077" ) as GameMount;
		_sinceUpdate = UpdateInterval;
	}

	protected override void OnDisabled() => UnloadAll();

	protected override void OnUpdate()
	{
		if ( _mount is not { IsMounted: true } )
		{
			UnloadAll();
			return;
		}

		if ( Scene.Camera is not { } camera ) return;

		if ( _sinceUpdate >= UpdateInterval )
		{
			_sinceUpdate = 0;
			UpdateWanted( RedSpace.ToGame( camera.WorldPosition ) );
		}

		_frame.Restart();
		CollectAbandoned();
		StartReads();
		Build();
	}

	/// <summary>
	/// Unload sectors that are now too far, and queue the ones in range that aren't streamed yet, nearest first.
	/// </summary>
	void UpdateWanted( Vector3 camera )
	{
		_queue.Clear();
		_nextQueued = 0;

		foreach ( var sector in _mount.WorldSectors )
		{
			var distance = sector.Distance( camera.x, camera.y );
			var radius = sector.Size * DistanceScale;

			if ( _sectors.TryGetValue( sector, out var streamed ) )
			{
				streamed.Distance = distance;
				if ( distance > radius * UnloadMargin )
					Unload( streamed );
			}
			else if ( distance <= radius )
			{
				_queue.Add( (sector, distance) );
			}
		}

		_queue.Sort( ( a, b ) => a.Distance.CompareTo( b.Distance ) );
	}

	void StartReads()
	{
		var reading = _sectors.Values.Count( s => !s.Reading.IsCompleted ) + _abandoned.Count;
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
	/// Worker thread: read the sector's placements and decode the meshes it needs that aren't converted yet.
	/// </summary>
	static SectorContent Read( GameMount mount, WorldSector sector )
	{
		var content = SectorReader.Read( mount, sector.Source, Vector3.Zero, null );

		foreach ( var mesh in UniqueMeshes( content ) )
		{
			if ( !mount.HasModel( mesh ) )
				MeshConverter.Prefetch( mount, mesh );
		}

		return content;
	}

	static RedResourceRef[] UniqueMeshes( SectorContent content ) => content.Meshes.Select( p => p.Mesh ).DistinctBy( m => m.Hash ).ToArray();

	void Build()
	{
		var ready = _sectors.Values.Where( s => !s.Built && s.Reading.IsCompleted ).OrderBy( s => s.Distance ).ToList();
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
		if ( !sector.Reading.IsCompletedSuccessfully )
		{
			Log.Warning( sector.Reading.Exception?.InnerException ?? sector.Reading.Exception, $"Couldn't stream {sector.Sector.Source.Sector}" );
			sector.Built = true;
			return false;
		}

		sector.Content = sector.Reading.Result;
		sector.Meshes = UniqueMeshes( sector.Content );
		sector.Models = new( sector.Meshes.Length );

		sector.Root = new GameObject( GameObject, true, sector.Content.Name ) { NetworkMode = NetworkMode.Never };
		sector.Root.Flags |= GameObjectFlags.NotSaved;
		return true;
	}

	/// <summary>
	/// Build as much of a sector as the frame allows: its models, then its placements, then its lights.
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

			var go = new GameObject( sector.Root, true, Name( placement.Mesh ) ) { WorldTransform = placement.Transform };
			go.AddComponent<ModelRenderer>().Model = model;
		}

		for ( ; sector.NextLight < content.Lights.Count; sector.NextLight++ )
		{
			if ( OutOfTime ) return false;

			WorldLights.Create( sector.Root, content.Lights[sector.NextLight] );
		}

		sector.Built = true;
		sector.Content = null;
		sector.Models = null;
		return true;
	}

	void Unload( StreamedSector sector )
	{
		_sectors.Remove( sector.Sector );

		// A read can't be cancelled: let it finish, then drop what it prefetched
		if ( !sector.Reading.IsCompleted )
		{
			_abandoned.Add( sector );
			return;
		}

		Release( sector );
	}

	void CollectAbandoned()
	{
		for ( var i = _abandoned.Count - 1; i >= 0; i-- )
		{
			if ( !_abandoned[i].Reading.IsCompleted ) continue;

			Release( _abandoned[i] );
			_abandoned.RemoveAt( i );
		}
	}

	/// <summary>
	/// Destroy what a sector built, give back its models, and drop meshes prefetched for it that were never built.
	/// </summary>
	void Release( StreamedSector sector )
	{
		sector.Root?.Destroy();
		sector.Root = null;

		if ( sector.Meshes is not null )
		{
			for ( var i = 0; i < sector.Meshes.Length; i++ )
			{
				if ( i < sector.NextMesh )
					Unacquire( sector.Meshes[i].Hash );
				else
					MeshConverter.DiscardPrefetched( _mount, sector.Meshes[i] );
			}
		}
		else if ( sector.Reading.IsCompletedSuccessfully )
		{
			foreach ( var mesh in UniqueMeshes( sector.Reading.Result ) )
				MeshConverter.DiscardPrefetched( _mount, mesh );
		}

		sector.Content = null;
		sector.Models = null;
	}

	void UnloadAll()
	{
		foreach ( var sector in _sectors.Values.ToList() )
			Unload( sector );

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

	static string Name( RedResourceRef mesh ) => mesh.Path is { } path ? System.IO.Path.GetFileNameWithoutExtension( path ) : $"{mesh.Hash:x16}";
}
