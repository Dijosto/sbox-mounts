using Cyberpunk2077.Red;

namespace Cyberpunk2077;

/// <summary>
/// Approximates worldStaticLightNode with s&amp;box lights. Spot lights, and area lights limited to a cone, become spot
/// lights shining along the node's forward axis (+Y in game space, which RedSpace maps to forward); everything else
/// becomes a point light. Brightness is an empirical mapping, REDengine's photometric units have no s&amp;box equivalent.
/// </summary>
/// <remarks>
/// Missing properties take their class defaults, inferred from the values that never appear in the data:
/// type LT_Point, radius 5 m, intensity 100, EV 0, inner and outer angles 30 and 45 degrees, temperature -1 (unused),
/// autoHideDistance 5 m, shadowFadeDistance 10 m. Angles are the full cone, s&amp;box cones are half angles.
/// </remarks>
internal static class WorldLights
{
	const float IntensityScale = 1f / 250f;
	const float MaxIntensity = 16f;

	/// <summary>
	/// How far from the camera the game shows a light, in inches. Nearly every light sets one, mostly 20 to 100 m.
	/// </summary>
	public static float HideDistance( RedObject node ) => node.Float( "autoHideDistance", 5 ) * RedSpace.MetersToInches;

	/// <summary>
	/// How far from the camera a light casts shadows, in inches. 0 for the nine in ten that never do.
	/// </summary>
	public static float ShadowDistance( RedObject node ) =>
		node.Bool( "enableLocalShadows" ) ? node.Float( "shadowFadeDistance", 10 ) * RedSpace.MetersToInches : 0;

	public static Light Create( GameObject parent, LightPlacement placement )
	{
		var node = placement.Light;
		var go = new GameObject( parent, true, node.String( "debugName" ) ?? "Light" )
		{
			WorldPosition = placement.Transform.Position,
			WorldRotation = placement.Transform.Rotation,
		};

		var type = node.String( "type" ) ?? "LT_Point";
		var outerAngle = node.Float( "outerAngle", 45 );
		var radius = node.Float( "radius", 5 ) * RedSpace.MetersToInches;

		Light light;
		if ( type == "LT_Spot" || (type == "LT_Area" && outerAngle < 180) )
		{
			var spot = go.AddComponent<SpotLight>();
			spot.Radius = radius;
			spot.ConeOuter = Math.Clamp( outerAngle * 0.5f, 1, 89 );
			spot.ConeInner = Math.Clamp( node.Float( "innerAngle", 30 ) * 0.5f, 0, spot.ConeOuter );
			light = spot;
		}
		else
		{
			var point = go.AddComponent<PointLight>();
			point.Radius = radius;
			light = point;
		}

		light.LightColor = node.Object( "color" ) is { } color
			? new Color( color.Integer( "Red" ) / 255f, color.Integer( "Green" ) / 255f, color.Integer( "Blue" ) / 255f )
			: Color.White;

		var intensity = node.Float( "intensity", 100 ) * MathF.Pow( 2, node.Float( "EV" ) );
		light.Intensity = Math.Clamp( intensity * IntensityScale, 0, MaxIntensity );

		var temperature = node.Float( "temperature", -1 );
		if ( temperature > 0 )
			light.Temperature = temperature;

		light.Shadows = node.Bool( "enableLocalShadows" );
		return light;
	}
}
