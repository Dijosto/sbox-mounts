using Sandbox.Resources;
using Sandbox.Volumes;

namespace RealVirtuality;

/// <summary>
/// An island as a scene: native terrain from the WRP's elevation grid, a streamer for its
/// placed objects, and the sea, sky and lighting around them.
/// </summary>
internal sealed class WorldSceneLoader( WorldSource source, string name, string material, bool hasEnvironment, float[] reflectionOvercast ) : SceneLoader<RvGameMount>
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

		var sea = CreateSea( terrain.Storage.TerrainSize );
		var lighting = Host.Definitions.Worlds.Lighting( source.WorldPath );

		var sky = CreateSky( lighting );
		if ( !Application.IsDedicatedServer )
			AddReflections( sea, sky, terrain.Storage.TerrainSize );

		var fog = CreateFog( lighting );

		var sun = CreateSun( lighting );
		var env = sun.GameObject.AddComponent<RvEnvironment>();
		env.WorldPath = source.WorldPath;
		env.MountIdent = Host.Ident;
		env.ConfigureFrom( EnvironmentConfig.From( Host, source.WorldPath ) );
		env.Sun = sun;
		env.Sky = sky;
		env.DistanceFog = fog;

		if ( !Application.IsDedicatedServer && placements.LampCells.Count > 0 )
		{
			var nightLights = stream.GameObject.AddComponent<RvNightLights>();
			nightLights.ScenePath = Path;
			nightLights.Environment = env;
			nightLights.Sun = sun;
		}

		if ( !Application.IsDedicatedServer )
		{
			var flare = sun.GameObject.AddComponent<RvLensFlare>();
			flare.MountIdent = Host.Ident;
			flare.Environment = env;
			flare.Sun = sun;
			if ( Host.Profile.SunHaloTexture is { } halo && Host.Find( halo ) is not null )
				flare.HaloTexturePath = Url( $"{halo}.vtex" );
			flare.GhostTexturePaths = Host.Profile.LensFlareTextures
				.Where( path => Host.Find( path ) is not null )
				.Select( path => Url( $"{path}.vtex" ) )
				.ToArray();
		}

		if ( !Application.IsDedicatedServer && Host.Definitions.EnvSounds.Count > 0 )
		{
			var soundscape = ground.AddComponent<RvSoundscape>();
			soundscape.Layers = Host.Definitions.EnvSounds;
			soundscape.Sun = sun;
		}

		foreach ( var flight in ground.Components.GetAll<RvAmbientFlight>( FindMode.EverythingInSelf ) )
			flight.Sun = sun;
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

	RvSea CreateSea( float terrainSize )
	{
		var sea = new GameObject( true, "Sea" ).AddComponent<RvSea>();
		sea.Extent = terrainSize * 1.5f;
		sea.Material = Host.HasSea
			? Material.Load( Url( $"environment/{name}_sea.vmat" ) )
			: Material.FromShader( "shaders/rv_sea.shader" );

		if ( Host.Definitions.Worlds.Sea( source.WorldPath ) is { } config )
		{
			sea.WaveHeight = config.WaveHeight * Metre;
			sea.WaveLength = config.WaveLength * Metre;
			sea.WaveWidth = config.WaveWidth * Metre;
			sea.WaveSteepness = 0.45f;
			sea.DetailSpeed = 0.8f;
			sea.UnderwaterFogColor = new Color( config.UnderwaterColor.x, config.UnderwaterColor.y, config.UnderwaterColor.z );
			sea.DeepWaterColor = new Color( config.DeepWaterColor.x, config.DeepWaterColor.y, config.DeepWaterColor.z );
			sea.DeepWaterDepth = config.DeepWaterDepth * Metre;
			sea.UnderwaterFogStart = config.WaterFogNear * Metre;
			sea.UnderwaterFogDistance = config.WaterFogDistance * Metre;
		}
		else
		{
			sea.WaveHeight = Profile.WaveHeightMetres * Metre;
			sea.WaveLength = 16 * Metre;
			sea.WaveWidth = hasEnvironment ? 9 * Metre : 27 * Metre;
			sea.WaveSteepness = hasEnvironment ? 0.25f : 0.4f;
			sea.DetailSpeed = 0.65f;
			sea.UnderwaterFogColor = new Color( 0.067f, 0.086f, 0.077f );
			sea.UnderwaterFogDistance = 320f;
		}

		return sea;
	}

	SkyBox2D CreateSky( WorldLighting lighting )
	{
		var sky = new GameObject( true, "Sky" ).AddComponent<SkyBox2D>();
		sky.SkyMaterial = Material.Load( Host.HasSky ? Url( "environment/sky.vmat" ) : "materials/skybox/skybox_day_01.vmat" );
		if ( (Profile.SkyTint ?? lighting?.SkyTint) is { } tint )
			sky.Tint = tint;

		return sky;
	}

	void AddReflections( RvSea sea, SkyBox2D sky, float terrainSize )
	{
		if ( !hasEnvironment && !Host.HasSky )
			return;

		var reflection = sea.GameObject.AddComponent<RvLandscapeReflection>();
		var probe = new GameObject( true, "Landscape reflections" ).AddComponent<EnvmapProbe>( false );
		probe.Mode = EnvmapProbe.EnvmapProbeMode.CustomTexture;
		probe.Bounds = BBox.FromPositionAndSize( Vector3.Zero, terrainSize * 2 );

		reflection.CubePath = Url( $"environment/{name}_reflection.vtex" );
		reflection.OvercastLevels = reflectionOvercast;
		reflection.WeatherCubePaths = reflectionOvercast.Select( (_, i) => i == 0 ? reflection.CubePath : Url( $"environment/{name}_reflection_{i}.vtex" ) ).ToArray();
		reflection.Probe = probe;
		reflection.Sky = sky;
	}

	Fog CreateFog( WorldLighting lighting )
	{
		var atmosphere = new GameObject( true, "Atmosphere" );
		atmosphere.AddComponent<PostProcessVolume>().SceneVolume = new SceneVolume { Type = SceneVolume.VolumeTypes.Infinite };
		var fog = atmosphere.AddComponent<Fog>();

		if ( (Profile.Fog ?? Host.Definitions.Worlds.Fog( source.WorldPath, lighting )) is { } authored )
		{
			fog.StartDistance = authored.StartMetres * Metre;
			fog.AttenuationDistance = authored.AttenuationMetres * Metre;
			fog.ColorSource = FogColorSource.Constant;
			fog.Color = authored.Color;
			fog.ColorScale = authored.ColorScale;
			fog.SkyAffect = authored.SkyAffect;
			return fog;
		}

		fog.StartDistance = 230 * Metre;
		fog.AttenuationDistance = 2400 * Metre;
		fog.SkyAffect = 0.22f;
		if ( !Host.HasSky )
		{
			fog.ColorSource = FogColorSource.Constant;
			fog.Color = new Color( 0.38f, 0.40f, 0.42f );
			return fog;
		}

		// As in the game, distant land and sea fade into the sky behind them, so the horizon has no seam.
		// A painted panorama's mountains would be projected onto real hillsides, so the fog samples the
		// same sky without them.
		if ( Host.HasPaintedHorizon )
		{
			fog.ColorSource = FogColorSource.CustomSky;
			fog.Sky = Material.Load( Url( "environment/sky_haze.vmat" ) );
		}
		else
		{
			fog.ColorSource = FogColorSource.SceneSky;
		}

		// The visible sky's tint, which the scene sky carries and the custom one doesn't.
		fog.Color = Host.HasPaintedHorizon ? Profile.SkyTint ?? lighting?.SkyTint ?? Color.White : Color.White;
		fog.ColorScale = 1;
		return fog;
	}

	/// <summary>
	/// How bright the light reaching shadows is. The configs give its colour, but their exposures are for RV's tone mapping.
	/// </summary>
	const float ShadowLuminance = 0.22f;

	/// <summary>
	/// The sun for an island whose config doesn't describe its lighting.
	/// </summary>
	static readonly Angles FallbackSun = new( 50, 30, 0 );
	const float FallbackSunTemperature = 5150;

	DirectionalLight CreateSun( WorldLighting lighting )
	{
		var sun = new GameObject( true, "Sun" );
		sun.WorldRotation = (lighting?.Sun ?? FallbackSun).ToRotation();

		var light = sun.AddComponent<DirectionalLight>();
		if ( lighting is not null )
		{
			light.LightColor = lighting.SunColor;
			float ambient = lighting.AmbientColor.Luminance;
			light.SkyColor = ambient > 0 ? lighting.AmbientColor * (ShadowLuminance / ambient) : lighting.AmbientColor;
		}
		else
		{
			light.Temperature = FallbackSunTemperature;
			if ( hasEnvironment )
				light.SkyColor = new Color( 0.22f, 0.22f, 0.21f );
		}

		if ( (Profile.SunIntensity ?? lighting?.SunIntensity) is { } intensity )
			light.Intensity = intensity;

		// Arma 3's Normal to Very High shadow quality, and the most a directional light here takes.
		light.ShadowCascadeCount = 4;

		// Screen-space contacts create dark wedges across close-up eyes and foliage cards.
		light.ContactShadows = false;
		return light;
	}

	protected override ResourceLoader ResolveChild( string name, out ResourceType type )
	{
		type = ResourceType.Model;
		if ( !name.EndsWith( ".vmdl", StringComparison.Ordinal ) )
			return null;

		// Collision is addressed by cell: cell_<east>_<north>.vmdl
		var parts = name[..^".vmdl".Length].Split( '_' );
		if ( parts.Length != 3 || !int.TryParse( parts[1], out int east ) || !int.TryParse( parts[2], out int north ) )
			return null;

		var placements = Placements;
		bool MayCollide( int x, int y ) => placements.Cells.TryGetValue( (x, y), out var cell ) && cell.MayHaveCollision;

		if ( parts[0] == CollisionCellPrefix && MayCollide( east, north ) )
			return new WorldCollisionLoader( east, north );

		if ( parts[0] != LegacyCollisionPrefix )
			return null;

		// Decided from the placement index alone, without reading any model's collision.
		for ( int y = 0; y < 2; y++ )
			for ( int x = 0; x < 2; x++ )
			{
				if ( MayCollide( east * 2 + x, north * 2 + y ) )
					return new WorldCollisionLoader( east * 2, north * 2, 2 );
			}

		return null;
	}
}
