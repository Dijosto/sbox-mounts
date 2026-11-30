namespace RealVirtuality;

/// <summary>
/// Lights the island and its sea from one fixed picture of its surroundings, so the light never depends on where
/// the camera happens to be standing.
/// </summary>
public sealed class RvLandscapeReflection : Component
{
	[Property] public string CubePath { get; set; }
	[Property] public string[] WeatherCubePaths { get; set; } = [];
	[Property] public float[] OvercastLevels { get; set; } = [];
	[Property] public EnvmapProbe Probe { get; set; }
	[Property] public SkyBox2D Sky { get; set; }
	RvSea sea;
	(Texture Cube, Vector3 Sky)[] maps;
	float lastOvercast = float.NaN;

	protected override void OnStart()
	{
		// Mounted runtime textures have no ResourcePath to round-trip through the map scene.
		if ( Application.IsDedicatedServer || !Probe.IsValid() || !Sky.IsValid() )
			return;
		sea = GetComponent<RvSea>();
		if ( !sea.IsValid() )
			return;
		var cube = Texture.Load( CubePath );
		if ( !cube.IsValid() || cube.IsError )
			return;
		Probe.Texture = cube;
		Probe.Enabled = true;
		sea.ReflectionCube = cube;
		if ( MountUtility.FindLoader( CubePath ) is ReflectionLoader reflection )
			sea.ProbeSkyColor = reflection.UpperSky;
		Sky.SkyIndirectLighting = false;
		if ( WeatherCubePaths?.Length > 1 && WeatherCubePaths.Length == OvercastLevels?.Length )
		{
			maps = new (Texture, Vector3)[WeatherCubePaths.Length];
			maps[0] = (cube, sea.ProbeSkyColor);
			OnUpdate();
		}
	}

	protected override void OnUpdate()
	{
		if ( maps is null || !sea.IsValid() || lastOvercast == sea.Overcast )
			return;

		lastOvercast = sea.Overcast;
		int high = 0;
		while ( high < maps.Length - 1 && OvercastLevels[high] < lastOvercast )
			high++;
		int low = Math.Max( high - 1, 0 );
		float blend = high == low ? 0f : Math.Clamp( (lastOvercast - OvercastLevels[low]) / (OvercastLevels[high] - OvercastLevels[low]), 0f, 1f );
		var first = LoadMap( low );
		var second = LoadMap( high );
		sea.ReflectionCube = first.Cube;
		sea.WeatherReflectionCube = second.Cube;
		sea.ReflectionBlend = blend;
		sea.ProbeSkyColor = Vector3.Lerp( first.Sky, second.Sky, blend );
	}

	(Texture Cube, Vector3 Sky) LoadMap( int index )
	{
		if ( !maps[index].Cube.IsValid() )
		{
			var path = WeatherCubePaths[index];
			var cube = Texture.Load( path );
			maps[index] = cube.IsValid() && !cube.IsError && MountUtility.FindLoader( path ) is ReflectionLoader loader
				? (cube, loader.UpperSky) : maps[0];
		}
		return maps[index];
	}
}
