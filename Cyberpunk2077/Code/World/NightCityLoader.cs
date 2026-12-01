using Sandbox.Volumes;

namespace Cyberpunk2077;

/// <summary>
/// The whole of Night City as one scene: lighting, a fly camera above downtown and a <see cref="NightCityStreamer"/>
/// that loads the city around whichever camera is active. Placements are in game space, not recentered.
/// </summary>
internal sealed class NightCityLoader : SceneLoader<GameMount>
{
	/// <summary>
	/// Meters above the game's zero height the camera starts at, clear of most rooftops.
	/// </summary>
	const float StartHeight = 150;

	/// <summary>
	/// Far enough to see the largest sectors, which load 12 km out.
	/// </summary>
	const float ViewDistance = 500000;

	/// <summary>
	/// The engine's procedural sky. REDengine also renders a physically based atmosphere that follows the sun.
	/// </summary>
	const string SkyMaterial = "materials/sky/atmosphere_sky.vmat";

	/// <summary>
	/// Meters across the volumetric haze around the camera: wider than the engine draws volumetric fog, so its edge
	/// never shows.
	/// </summary>
	const float HazeSize = 400;

	public override string Title => "Night City";

	protected override void BuildScene()
	{
		// Afternoon sun from the west south west, 40 degrees up: the light of the game's views over the Badlands edge
		var sun = new GameObject( true, "Sun" ) { WorldRotation = Rotation.From( 40, 24, 0 ) };
		var light = sun.AddComponent<DirectionalLight>();
		light.Shadows = true;
		light.ShadowCascadeCount = 4;
		light.ContactShadows = true;

		var sky = new GameObject( true, "Sky" );
		var skyBox = sky.AddComponent<SkyBox2D>();
		skyBox.SkyMaterial = Material.Load( SkyMaterial );

		// The procedural sky has no cubemap to light with; the captured one below stands in for it
		skyBox.SkyIndirectLighting = false;

		var ambient = sky.AddComponent<AmbientLight>();

		var atmosphere = sky.AddComponent<NightCityAtmosphere>();
		atmosphere.Sun = light;
		atmosphere.Ambient = ambient;
		atmosphere.SkyReflection = CreateSkyReflection();
		atmosphere.Haze = new GameObject( true, "Haze" ).AddComponent<VolumetricFogVolume>();
		atmosphere.Haze.Bounds = BBox.FromPositionAndSize( 0, HazeSize * RedSpace.MetersToInches );
		atmosphere.Fog = sky.AddComponent<Fog>();

		CreatePostProcessing();

		// Nearly all of the game's water patches tile the sea at height 0; an endless ocean stands in for them
		var ocean = new GameObject( true, "Ocean" ) { WorldPosition = Vector3.Up * SectorReader.SeaLevel * RedSpace.MetersToInches };
		ocean.AddComponent<WaterBody>().Ocean = true;
		ocean.GetComponent<WaterBody>().Material = Material.Load( "materials/water/dark.water.vmat" );

		var start = StartPoint( Host.WorldSectors );
		var camera = new GameObject( true, "Camera" )
		{
			WorldPosition = RedSpace.Position( start.x, start.y, StartHeight ),
			WorldRotation = Rotation.From( 20, 0, 0 ),
		};
		camera.Tags.Add( "map_preview" );

		var view = camera.AddComponent<CameraComponent>();
		view.ZNear = 4;
		view.ZFar = ViewDistance;
		camera.AddComponent<NightCityFlyCamera>();

		new GameObject( true, "Night City" ).AddComponent<NightCityStreamer>();
	}

	/// <summary>
	/// The sky alone, captured as the lowest priority reflection everywhere: the game's probes cover the city, this
	/// covers whatever they don't. The city is left out so it doesn't reflect wherever the capture happened to be.
	/// </summary>
	static EnvmapProbe CreateSkyReflection()
	{
		var probe = new GameObject( true, "Sky Reflection" ) { WorldPosition = Vector3.Up * StartHeight * RedSpace.MetersToInches }
			.AddComponent<EnvmapProbe>();

		probe.Mode = EnvmapProbe.EnvmapProbeMode.Realtime;
		probe.UpdateStrategy = EnvmapProbe.CubemapDynamicUpdate.OnEnabled;
		probe.Resolution = EnvmapProbe.CubemapResolution.Medium;
		probe.MultiBounce = false;
		probe.Projection = SceneCubemap.ProjectionMode.Sphere;
		probe.Bounds = BBox.FromPositionAndSize( 0, ViewDistance * 4 );
		probe.Priority = -1;
		probe.RenderExcludeTags.Add( NightCityStreamer.WorldTag );
		return probe;
	}

	/// <summary>
	/// Post processing for every camera in the scene, including a game's own player camera: filmic tonemapping with
	/// auto exposure, ambient occlusion, bloom for the neon, and a slightly richer, contrastier grade.
	/// </summary>
	static void CreatePostProcessing()
	{
		var go = new GameObject( true, "Post Processing" );
		var volume = go.AddComponent<PostProcessVolume>();
		volume.SceneVolume = new SceneVolume { Type = SceneVolume.VolumeTypes.Infinite };

		// AgX rolls highlights off gently and keeps shade open, a cleaner, more modern response than ACES's crushed
		// filmic curve
		var tonemapping = go.AddComponent<Tonemapping>();
		tonemapping.Mode = Tonemapping.TonemappingMode.AgX;
		tonemapping.MinimumExposure = 0.5f;
		tonemapping.MaximumExposure = 2.5f;
		tonemapping.ExposureCompensation = -0.3f;

		// Contact shading, not blackened corners
		var occlusion = go.AddComponent<AmbientOcclusion>();
		occlusion.Radius = 96;
		occlusion.Intensity = 0.6f;

		var bloom = go.AddComponent<Bloom>();
		bloom.Threshold = 1.1f;
		bloom.Strength = 1.0f;

		// AgX's look already carries the contrast; ease it back so shade keeps its detail
		var grade = go.AddComponent<ColorAdjustments>();
		grade.Saturation = 1.05f;
		grade.Contrast = 0.95f;

		var vignette = go.AddComponent<Vignette>();
		vignette.Intensity = 0.05f;
	}

	/// <summary>
	/// The middle of the city's small detail sectors, which lands downtown rather than out in the Badlands.
	/// </summary>
	static Vector2 StartPoint( IReadOnlyList<WorldSector> sectors )
	{
		var centers = sectors.Where( s => s.Size <= 64 ).Select( s => s.Center ).ToList();
		if ( centers.Count == 0 ) return Vector2.Zero;

		return new Vector2( Median( centers.Select( c => c.x ) ), Median( centers.Select( c => c.y ) ) );
	}

	static float Median( IEnumerable<float> values )
	{
		var sorted = values.Order().ToList();
		return sorted[sorted.Count / 2];
	}
}
