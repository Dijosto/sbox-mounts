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

	public override string Title => "Night City";

	protected override void BuildScene()
	{
		var sky = new GameObject( true, "Sky" ) { WorldRotation = Rotation.From( 50, 135, 0 ) };
		sky.AddComponent<DirectionalLight>();
		sky.AddComponent<AmbientLight>().Color = new Color( 0.3f, 0.3f, 0.3f );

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
