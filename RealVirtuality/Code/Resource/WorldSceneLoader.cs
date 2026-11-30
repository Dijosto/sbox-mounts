using Sandbox.Resources;
using Sandbox.Volumes;

namespace RealVirtuality;

/// <summary>
/// An island as a scene: native terrain from the WRP's elevation grid, a streamer for its
/// placed objects, and the sea, sky and lighting around them.
/// </summary>
internal sealed class WorldSceneLoader( WorldSource source, string name, string material, bool hasEnvironment ) : SceneLoader<RvGameMount>
{
	const float Metre = RvUtility.Inches;

	const string CollisionCellPrefix = "cell";

	/// <summary>
	/// The tag the engine looks for when it photographs a mounted scene for its thumbnail.
	/// </summary>
	internal const string ThumbnailViewTag = "map_preview";

	/// <summary>
	/// Previously saved scenes reference collision in 256 m pieces, two cells to a side.
	/// </summary>
	const string LegacyCollisionPrefix = "solid";

	WorldProfile Profile => source.Profile;

	string Url( string path ) => $"mount://{Host.Ident}/{path}";

	internal WorldPlacements Placements => source.Placements( Host, source.Read() );
	internal string PlacedModelPath( string model ) => Url( $"{model}.vmdl/placed.vmdl" );

	/// <summary>
	/// Start decoding a placed model's textures on workers. Completes when they are ready to upload.
	/// </summary>
	internal Task WarmModel( string model ) => Host.WarmModel( model );

	protected override void BuildScene()
	{
		var field = source.Read();
		var placements = source.Placements( Host, field );
		var roads = source.Roads( Host, field );

		float lowest = field.Heights.Min();
		var terrain = CreateTerrain( field, roads, lowest );
		var ground = terrain.GameObject;

		var spawn = CreateSpawn( field, ground.WorldPosition, lowest );
		CreatePreview( spawn.WorldPosition );
		var stream = PlaceObjects( placements, spawn.WorldPosition );

	}

	static TerrainMaterial EmbeddedMaterial( Surface surface ) => new()
	{
		EmbeddedResource = new EmbeddedResource { ResourceCompiler = "embed" },
		Surface = surface
	};

	/// <param name="lowest">The lowest elevation in metres, which becomes the bottom of the heightfield.</param>
	Terrain CreateTerrain( RvWorld field, WorldRoads roads, float lowest )
	{
		int n = field.Resolution;
		float range = MathF.Max( field.Heights.Max() - lowest, 0.01f );
		float pitch = field.CellMetres * Metre;

		var storage = new TerrainStorage
		{
			EmbeddedResource = new EmbeddedResource { ResourceCompiler = "embed" },
			TerrainSize = n * pitch,
			TerrainHeight = range * Metre
		};

		if ( storage.Resolution != n )
			storage.SetResolution( n );

		// A mount can load before the optional Sandbox content package supplies its grass preset.
		storage.Materials.Add( ResourceLibrary.Get<TerrainMaterial>( "materials/sbox/terrain/grass/terrain_grass_a.tmat" )
			?? EmbeddedMaterial( Surface.FindByName( "grass" ) ) );

		// WRP rows run northward. In engine space north is +X and east is -Y.
		for ( int north = 0; north < n; north++ )
			for ( int east = 0; east < n; east++ )
			{
				float metres = field.Heights[north * n + east];
				storage.HeightMap[(n - 1 - east) * n + north] = (ushort)MathF.Round( (metres - lowest) / range * ushort.MaxValue );
			}

		var ground = new GameObject( false, $"{name} terrain" );
		float half = storage.TerrainSize / 2;
		ground.WorldPosition = new Vector3( -half, -half, lowest * Metre );

		var terrain = ground.AddComponent<Terrain>();
		terrain.Storage = storage;
		terrain.MaterialOverride = Material.Load( Url( $"{material}.vmat" ) );
		if ( !Application.IsDedicatedServer )
			ground.AddComponent<RvTerrainMasks>().MaterialPath = Url( $"{material}.vmat" );

		GroundCoverSource.Attach( ground, Host, field, source, roads );
		AttachOutsideTerrain( ground );

		ground.Enabled = true;
		return terrain;
	}

	void AttachOutsideTerrain( GameObject ground )
	{
		var config = Host.Definitions.Worlds.OutsideTerrain( source.WorldPath );
		if ( config is null )
			return;

		var outside = ground.AddComponent<RvOutsideTerrain>();
		outside.EnableTerrainSynth = config.EnableTerrainSynth;
		outside.FallbackColor = config.FallbackColor;

		string TextureUrl( string path ) => path is not null && Host.Find( path ) is not null ? Url( $"{path}.vtex" ) : null;

		outside.SatellitePath = TextureUrl( config.SatelliteTexture );
		outside.DetailPath = TextureUrl( config.DetailTexture );
		outside.DetailNormalPath = TextureUrl( config.DetailNormalTexture );
		if ( config.DetailNormalTexture is not null && Host.Find( config.DetailNormalTexture ) is not null )
			outside.DetailNormalInvertedRed = Host.ImageFor( config.DetailNormalTexture ).InvertedRedInAlpha;
		outside.MidDetailPath = TextureUrl( config.MidDetailTexture );
	}

	GameObject CreateSpawn( RvWorld field, Vector3 terrainOrigin, float lowest )
	{
		int n = field.Resolution;
		float pitch = field.CellMetres * Metre;

		// Spawn at the same sample centre used by the native heightfield collider.
		// Prefer an explicit override, then CfgWorlds' centerPosition (when dry), then a dry cell near the centre.
		var (eastMetres, northMetres) = Profile.SpawnMetres
			?? DryCenterPosition( field, Host.Definitions.Worlds.CenterPosition( source.WorldPath ) )
			?? FindSpawn( field );
		int east = Math.Clamp( (int)(eastMetres / field.CellMetres), 0, n - 1 );
		int north = Math.Clamp( (int)(northMetres / field.CellMetres), 0, n - 1 );

		var spawn = new GameObject( true, $"{name} spawn" );
		spawn.WorldPosition = terrainOrigin + new Vector3( (north + 0.5f) * pitch, (n - east - 0.5f) * pitch,
			(field.Heights[north * n + east] - lowest) * Metre + 8 );
		spawn.AddComponent<SpawnPoint>();
		return spawn;
	}

	/// <summary>
	/// Where the island's thumbnail is photographed from: high behind the spawn, looking down at it.
	/// Placed objects arrive over time, so the picture has to read from the terrain alone.
	/// </summary>
	static void CreatePreview( Vector3 spawn )
	{
		var preview = new GameObject( true, "Thumbnail view" );
		// Much further away and the haze hides the island.
		preview.WorldRotation = new Angles( 38, 225, 0 );
		preview.WorldPosition = spawn - preview.WorldRotation.Forward * (420 * Metre);
		preview.Tags.Add( ThumbnailViewTag );
	}

	/// <summary>
	/// Uses CfgWorlds' centerPosition when it lands on dry ground, otherwise null so FindSpawn picks a safe spot.
	/// </summary>
	static (int East, int North)? DryCenterPosition( RvWorld field, (float East, float North)? center )
	{
		if ( center is not { } pos )
			return null;

		int n = field.Resolution;
		int east = Math.Clamp( (int)(pos.East / field.CellMetres), 0, n - 1 );
		int north = Math.Clamp( (int)(pos.North / field.CellMetres), 0, n - 1 );
		return field.Heights[north * n + east] >= 1f ? ((int)pos.East, (int)pos.North) : null;
	}

	/// <summary>
	/// The closest gently sloping dry cell to the centre.
	/// </summary>
	static (int East, int North) FindSpawn( RvWorld field )
	{
		int n = field.Resolution, best = 0;
		float score = float.MaxValue;

		for ( int i = n + 1; i < field.Heights.Length - n; i++ )
		{
			if ( field.Heights[i] < 1 || i % n == 0 )
				continue;

			float slope = MathF.Abs( field.Heights[i] - field.Heights[i - 1] ) + MathF.Abs( field.Heights[i] - field.Heights[i - n] );
			float distance = MathF.Abs( i % n - n / 2 ) + MathF.Abs( i / n - n / 2 ) + slope * n;
			if ( distance < score )
			{
				score = distance;
				best = i;
			}
		}

		return ((int)(best % n * field.CellMetres), (int)(best / n * field.CellMetres));
	}

	/// <summary>
	/// The streamer manages individual game objects for buildings with detailed shells
	/// and lamp posts that can be knocked over.
	/// </summary>
	RvWorldStreaming PlaceObjects( WorldPlacements placements, Vector3 spawn )
	{
		var root = new GameObject( false, "World objects" );
		var stream = root.AddComponent<RvWorldStreaming>();
		stream.ScenePath = Path;
		stream.Spawn = spawn;

		var field = placements.Field;
		stream.WorldWidthMetres = field.Resolution * field.CellMetres;
		foreach ( int index in placements.StreamedProps )
		{
			var placed = field.Objects[index];
			string model = field.Models[placed.Model];
			string url = Url( $"{model}.vmdl" );

			var frame = new GameObject( root, false, model );
			frame.LocalTransform = placements.TransformOf( placed );

			if ( placements.Shapes[placed.Model].Knockable )
			{
				frame.AddComponent<RvKnockablePost>().StreamModel = url;
				frame.Enabled = true;
				continue;
			}

			frame.IsStatic = true;
			frame.AddComponent<RvStaticBuilding>().StreamModel = url + "/building.vmdl";
			frame.Enabled = true;
		}

		root.Enabled = true;
		return stream;
	}

}
