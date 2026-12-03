namespace Cyberpunk2077;

/// <summary>
/// Tells the city's shaders where the sun's shadow maps end, through a scene-wide attribute: past it they trace the
/// sun's shadows through the screen's depth instead (cyberpunk2077_common.slang). Without it they don't.
/// </summary>
public sealed class DistantSunShadows : Component, Component.ExecuteInEditor
{
	public const string Attribute = "Cp2077SunShadowDistance";

	protected override void OnUpdate()
	{
		Scene.RenderAttributes.Set( Attribute, ShadowMapReach() );
	}

	protected override void OnDisabled()
	{
		Scene.RenderAttributes.Set( Attribute, 0f );
	}

	/// <summary>
	/// The engine's sun shadow distance (r.shadows.csm.distance). With the sun's shadow maps off, every pixel traces.
	/// </summary>
	static float ShadowMapReach()
	{
		if ( ConsoleSystem.GetValue( "r.shadows.csm.enabled", "true" ) is "false" or "0" )
			return 1f;

		return MathF.Max( ConsoleSystem.GetValue( "r.shadows.csm.distance", "0" ).ToFloat(), 0f );
	}
}
