using Sandbox;
using System;

namespace CounterStrike2;

internal static class BarnLight
{
	public static bool TryCreate( GameObject entity, MapLoader.ObjectEntry data )
	{
		var mode = data.GetValue( "directlight", 2 );
		if ( mode is not (2 or 3) || !data.GetValue( "enabled", true ) ) return true;

		// A circular, unsheared perspective beam from a point luminaire fits a spotlight.
		var size = data.GetValue<Vector3>( "size_params" );
		var softX = data.GetValue( "soft_x", 0.25f );
		var softY = data.GetValue( "soft_y", 0.25f );
		var range = data.GetValue( "range", 512f );
		if ( size.x <= 0 || size.z <= 0 || range <= 0 || !size.x.AlmostEqual( size.y )
			|| !softX.AlmostEqual( softY ) || data.GetValue<Vector2>( "shear" ) != Vector2.Zero
			|| data.GetValue<float>( "shape" ) != 1 || data.GetValue<int>( "luminaire_shape" ) != 0 ) return false;

		// The origin is the near plane of the beam. Brightness is exposure at 100 units past that plane.
		float near = 1f / size.z;
		float tangent = size.x * size.z;
		float outer = MathF.Atan( tangent );
		float intensity = MathF.Pow( 2, data.GetValue<float>( "brightness" ) ) * data.GetValue( "brightnessscale", 1f );
		entity.NetworkMode = NetworkMode.Never;
		var emitter = new GameObject( entity, false, "Spotlight" ) { LocalTransform = new Transform( Vector3.Backward * near, Rotation.Identity ) };
		var light = emitter.Components.Create<SpotLight>();
		light.ConeOuter = outer.RadianToDegree();
		light.ConeInner = MathF.Atan( tangent * (1 - Math.Clamp( softX, 0f, 1f )) ).RadianToDegree();
		light.Radius = (near + range) / MathF.Cos( outer );
		light.Attenuation = 10000 / (near * near);
		light.LightColor = data.GetValue( "color", Color.White ).ToLinear();
		light.Intensity = intensity * MathF.Pow( (near + 100) / near, 2 );
		light.Shadows = data.GetValue( "castshadows", 1 ) == 1;
		light.FogMode = data.GetValue<int>( "fog" ) != 0 ? Light.FogInfluence.Enabled : Light.FogInfluence.Disabled;
		light.Contribution = (data.GetValue( "renderdiffuse", true ) ? Light.LightContribution.Diffuse : 0)
			| (data.GetValue( "renderspecular", 1 ) == 1 ? Light.LightContribution.Specular : 0)
			| (data.GetValue( "rendertransmissive", true ) ? Light.LightContribution.Transmissive : 0);
		light.Cookie = data.GetResource<Texture>( "lightcookie" );
		emitter.Enabled = true;
		return true;
	}
}
