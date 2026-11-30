namespace RealVirtuality;

/// <summary>
/// Lights the island and its sea from one fixed picture of its surroundings, so the light never depends on where
/// the camera happens to be standing.
/// </summary>
public sealed class RvLandscapeReflection : Component
{
	[Property] public string CubePath { get; set; }
	[Property] public EnvmapProbe Probe { get; set; }
	[Property] public SkyBox2D Sky { get; set; }

	protected override void OnStart()
	{
		// Mounted runtime textures have no ResourcePath to round-trip through the map scene.
		if ( Application.IsDedicatedServer || !Probe.IsValid() || !Sky.IsValid() )
			return;
		var sea = GetComponent<RvSea>();
		if ( !sea.IsValid() )
			return;
		var cube = Texture.Load( CubePath );
		if ( !cube.IsValid() || cube.IsError )
			return;
		Probe.Texture = cube;
		Probe.Enabled = true;
		sea.ReflectionCube = cube;
		Sky.SkyIndirectLighting = false;
	}
}
