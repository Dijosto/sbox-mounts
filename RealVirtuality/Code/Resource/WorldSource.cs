namespace RealVirtuality;

/// <summary>
/// One island's WRP and everything decoded from it. The scene, terrain material and ground cover
/// are separate resources that all need the same data, so it is cached here for as long as one of them holds it.
/// </summary>
internal sealed class WorldSource( ArchiveAsset asset, string worldPath, WorldProfile profile )
{
	public string WorldPath => worldPath;
	public WorldProfile Profile => profile;

	// Each resource can load on its own thread. The locks keep them to one parse of the WRP and one set of placements.
	(string MidDetail, string RoadShape, string PictureShot)? config;
	readonly object configLock = new();
	WeakReference<RvWorld> decoded;
	readonly object decodeLock = new();
	WeakReference<WorldPlacements> placements;
	readonly object placementLock = new();

	// The scene holds this through material loading and clutter setup. Both can then
	// release the road UVs and texture slots once their own resource has been built.
	WeakReference<WorldRoads> roads;
	readonly object roadLock = new();

	/// <summary>
	/// The island's own config, in the same folder as its WRP. Its surfaces take precedence over the shared ones.
	/// </summary>
	public ArchiveAsset FindConfig( RvGameMount mount ) => mount.Find( RvUtility.PathFolder( worldPath ) + "config.bin" );

	/// <summary>
	/// The few CfgWorlds values needed before the island is loaded.
	/// </summary>
	public (string MidDetail, string RoadShape, string PictureShot) Config( RvGameMount mount )
	{
		lock ( configLock )
		{
			if ( config.HasValue )
				return config.Value;

			var worlds = mount.Definitions.Worlds;
			config = (worlds.Path( worldPath, "midDetailTexture" ), worlds.Path( worldPath, "newRoadsShape" ), worlds.Path( worldPath, "pictureShot" ));
			return config.Value;
		}
	}

	public RvWorld Read()
	{
		lock ( decodeLock )
		{
			if ( decoded is not null && decoded.TryGetTarget( out var cached ) )
				return cached;

			using var stream = new MemoryStream( asset.Read(), writable: false );
			var world = RvWorld.Read( stream );
			decoded = new( world );
			return world;
		}
	}

	public WorldPlacements Placements( RvGameMount mount, RvWorld world )
	{
		lock ( placementLock )
		{
			if ( placements is not null && placements.TryGetTarget( out var cached ) )
				return cached;

			var result = new WorldPlacements( world, mount );
			placements = new( result );
			return result;
		}
	}

	public WorldRoads Roads( RvGameMount mount, RvWorld world )
	{
		lock ( roadLock )
		{
			if ( roads is not null && roads.TryGetTarget( out var cached ) )
				return cached;

			var result = new WorldRoads( mount, world, Placements( mount, world ), Config( mount ).RoadShape );
			roads = new( result );
			return result;
		}
	}
}
