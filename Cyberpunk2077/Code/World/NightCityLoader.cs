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
	/// Seconds between reflection captures, and how far they see, in inches (about 1.3 km).
	/// </summary>
	const float ReflectionInterval = 5;
	const float ReflectionDistance = 50000;

	public override string Title => "Night City";

	protected override void BuildScene()
	{
		// Late afternoon from the south west, low enough for long shadows and a warm haze
		var sun = new GameObject( true, "Sun" ) { WorldRotation = Rotation.From( 30, 60, 0 ) };
		var light = sun.AddComponent<DirectionalLight>();
		light.Shadows = true;
		light.ShadowCascadeCount = 4;

		var sky = new GameObject( true, "Sky" );
		sky.AddComponent<SkyBox2D>().SkyMaterial = Material.Load( SkyMaterial );
		var ambient = sky.AddComponent<AmbientLight>();
		var fog = sky.AddComponent<Fog>();

		var atmosphere = sky.AddComponent<NightCityAtmosphere>();
		atmosphere.Sun = light;
		atmosphere.Ambient = ambient;
		atmosphere.Fog = fog;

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
		camera.AddComponent<Tonemapping>();
		camera.AddComponent<Bloom>();
		camera.AddComponent<NightCityFlyCamera>();

		// The procedural sky has no cubemap of its own, so without this metal and glass reflect nothing and the city
		// looks flat. A low resolution capture around the camera, refreshed every few seconds, is enough for that.
		var reflections = camera.AddComponent<EnvmapProbe>();
		reflections.Mode = EnvmapProbe.EnvmapProbeMode.Realtime;
		reflections.UpdateStrategy = EnvmapProbe.CubemapDynamicUpdate.TimeInterval;
		reflections.DelayBetweenUpdates = ReflectionInterval;
		reflections.Resolution = EnvmapProbe.CubemapResolution.Medium;
		reflections.Bounds = BBox.FromPositionAndSize( 0, ViewDistance * 2 );
		reflections.ZFar = ReflectionDistance;
		reflections.MaxDistance = ViewDistance;

		new GameObject( true, "Night City" ).AddComponent<NightCityStreamer>();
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
