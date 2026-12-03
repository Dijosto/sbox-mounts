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
	/// Sunlight, from the sky's own sun: its irradiance over π, which keeps the sky's balance of sun to skylight (about
	/// 9 to 1 on open ground) against the skybox's image based lighting.
	/// </summary>
	static readonly Color SunLight = new( 1.0f, 1.0f, 1.0f );

	/// <summary>
	/// Volumetric haze over the whole map, which the sun lights into shafts near the camera. The engine only draws
	/// volumetric fog close by, so one volume covers everywhere rather than one following the camera.
	/// </summary>
	static readonly BBox HazeBounds = new( new Vector3( -20000, -20000, -200 ) * RedSpace.MetersToInches, new Vector3( 20000, 20000, 1500 ) * RedSpace.MetersToInches );
	const float HazeStrength = 0.03f;
	static readonly Color HazeColor = new( 0.87f, 0.87f, 0.86f );

	/// <summary>
	/// Distance fog past the haze: meters before it starts, meters at which it hides about 63% of the scene, and how
	/// much of the skyline it may hide. Night City's smog swallows the skyline within a couple of kilometers.
	/// </summary>
	const float FogStart = 60;
	const float FogVisibility = 820;
	const float FogOpacity = 0.93f;

	public override string Title => "Night City";

	protected override void BuildScene()
	{
		// One time of day, mid-morning under a clear sky: nothing about the lighting changes, so nothing updates it
		// every frame, and the look is tuned for it. Unlike the procedural sky, a skybox also lights the city and shows
		// in its reflections through the engine's image based lighting.
		var sky = new GameObject( true, "Sky" );
		var skyBox = sky.AddComponent<SkyBox2D>();
		skyBox.SkyMaterial = Cloud.Material( "scene.ph_table_mountain_2_puresky_2k" );
		skyBox.SkyIndirectLighting = true;

		// A touch of desert dust in the air, which the fog below picks up at the horizon
		skyBox.Tint = new Color( 1.0f, 0.95f, 0.88f );

		// The sky's sun sits 40 degrees up at 216 degrees round (where its image puts it, in the engine's lat-long
		// convention), so the light travels the other way: behind the classic view of downtown from the Badlands edge
		var sun = new GameObject( true, "Sun" ) { WorldRotation = Rotation.From( 29f, -36f, 0 ) };
		var light = sun.AddComponent<DirectionalLight>();
		light.LightColor = SunLight;
		light.Shadows = true;
		light.ShadowCascadeCount = 4;
		light.ContactShadows = true;
		light.Temperature = 4000;
		light.Intensity = 3.0f;
		sun.AddComponent<DistantSunShadows>();

		var haze = new GameObject( true, "Haze" ).AddComponent<VolumetricFogVolume>();
		haze.Bounds = HazeBounds;
		haze.Strength = HazeStrength;
		haze.Color = HazeColor;

		// Distant land fades into the colour of the sky at the horizon, so the two meet without a seam. A fixed colour,
		// matched to this sky: sampling the sky gives the darker sky below the horizon wherever the camera looks down
		// on the city, and the sun's scattering tints it orange.
		var fog = sky.AddComponent<Fog>();
		fog.SkyBlur = 0;
		fog.SkyBlurDistanceEnabled = false;
		fog.Mode = Sandbox.Rendering.FogMode.Exponential;
		fog.StartDistance = 10000f;
		fog.AttenuationDistance = 280000f;
		fog.MaximumOpacity = 0.85f;
		fog.MaxDistance = 10000000f;
		fog.SkyAffect = 0.0f;
		fog.SunLightingEnabled = false;
		fog.ColorSource = FogColorSource.Constant;
		fog.Color = new Color( 0.40f, 0.43f, 0.45f );

		CreatePostProcessing();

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
	/// Post processing for every camera in the scene, including a game's own player camera: a soft tonemap with auto
	/// exposure, ambient occlusion and bloom for the neon.
	/// </summary>
	static void CreatePostProcessing()
	{
		var go = new GameObject( true, "Post Processing" );
		var volume = go.AddComponent<PostProcessVolume>();
		volume.SceneVolume = new SceneVolume { Type = SceneVolume.VolumeTypes.Infinite };

		// A soft, neutral curve: shade stays open and bright surfaces keep their colour rather than washing out to white.
		// The exposure puts sunlit desert at its own colour, as the game shows it (the baked terrain colour and the
		// game's sand in daylight agree to within a few levels).
		var tonemapping = go.AddComponent<Tonemapping>();
		tonemapping.Mode = Tonemapping.TonemappingMode.ACES;
		tonemapping.MinimumExposure = 0.0f;
		tonemapping.MaximumExposure = 3.0f;
		tonemapping.ExposureCompensation = -0.4f;

		// Contact shading, not blackened corners
		var occlusion = go.AddComponent<AmbientOcclusion>();
		occlusion.Radius = 96;
		occlusion.Intensity = 0.6f;

		var bloom = go.AddComponent<Bloom>();
		bloom.Threshold = 1.0f;
		bloom.Strength = 0.25f;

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
