using Sandbox;
using System;

namespace CounterStrike2;

internal static class BarnLight
{
	public static bool TryCreate( GameObject entity, MapLoader.ObjectEntry data )
	{
		var mode = data.GetValue( "directlight", 2 );
		if ( mode is not (2 or 3) || !data.GetValue( "enabled", true ) ) return true;

		// The aperture defines the realtime beam, including for lights baked with an area source.
		var size = data.GetValue<Vector3>( "size_params" );
		var softX = data.GetValue( "soft_x", 0.25f );
		var softY = data.GetValue( "soft_y", 0.25f );
		var shape = data.GetValue<float>( "shape" );
		var range = data.GetValue( "range", 512f );
		if ( size.x <= 0 || size.y <= 0 || size.z <= 0 || range <= 0
			|| shape is < 0 or > 1 ) return false;

		var cookie = data.GetResource<Texture>( "lightcookie" );

		// The origin is the near plane of the beam. Brightness is exposure at 100 units past that plane.
		float near = 1f / size.z;
		// Shear is the lateral displacement at the far plane. Extrapolate that axis back to the apex.
		var shear = data.GetValue<Vector2>( "shear" );
		var center = shear * (near / range);
		// A projected cookie covers the rectangle, including the corners outside the inscribed cone.
		float halfWidth = cookie is null && shape == 1 ? Math.Max( size.x, size.y ) : new Vector2( size.x, size.y ).Length;
		if ( shear != Vector2.Zero )
			halfWidth = new Vector2( size.x + MathF.Abs( center.x ), size.y + MathF.Abs( center.y ) ).Length;
		float tangent = halfWidth * size.z;
		float outer = MathF.Atan( tangent );
		float intensity = MathF.Pow( 2, data.GetValue<float>( "brightness" ) ) * data.GetValue( "brightnessscale", 1f );
		entity.NetworkMode = NetworkMode.Never;
		var emitter = new GameObject( entity, false, "Spotlight" ) { LocalTransform = new Transform( new Vector3( -near, -center.x, -center.y ), Rotation.Identity ) };
		var light = emitter.Components.Create<SpotLight>();
		light.ConeOuter = outer.RadianToDegree();
		light.ConeInner = shear != Vector2.Zero ? light.ConeOuter : MathF.Atan( tangent * (1 - Math.Clamp( softX, 0f, 1f )) ).RadianToDegree();
		light.Radius = (near + range) / MathF.Cos( outer );
		light.Attenuation = 10000 / (near * near);
		light.LightColor = data.GetValue( "color", Color.White ).ToLinear();
		light.Intensity = intensity * MathF.Pow( (near + 100) / near, 2 );
		light.Shadows = data.GetValue( "castshadows", 1 ) == 1;
		light.FogMode = data.GetValue<int>( "fog" ) != 0 ? Light.FogInfluence.Enabled : Light.FogInfluence.Disabled;
		light.Contribution = (data.GetValue( "renderdiffuse", true ) ? Light.LightContribution.Diffuse : 0)
			| (data.GetValue( "renderspecular", 1 ) == 1 ? Light.LightContribution.Specular : 0)
			| (data.GetValue( "rendertransmissive", true ) ? Light.LightContribution.Transmissive : 0);
		var scale = new Vector2( halfWidth / size.x, halfWidth / size.y );
		var offset = new Vector2( -center.x / size.x, center.y / size.y ) * 0.5f;
		light.Cookie = ProjectCookie( cookie, data.GetString( "lightcookie" ), scale, offset, new Vector2( softX, softY ), shape );
		emitter.Enabled = true;
		return true;
	}

	// Fit the rectangular beam inside the square projection used by an engine spotlight.
	static Texture ProjectCookie( Texture source, string path, Vector2 scale, Vector2 offset, Vector2 softness, float shape )
	{
		if ( !Graphics.IsAvailable ) return source ?? Texture.White;
		if ( source is null && shape == 1 && scale == Vector2.One && offset == Vector2.Zero && softness == Vector2.Zero ) return Texture.White;
		if ( source is null ) path = $"aperture/{BitConverter.SingleToInt32Bits( shape ):x8}_{BitConverter.SingleToInt32Bits( softness.x ):x8}_{BitConverter.SingleToInt32Bits( softness.y ):x8}";
		var name = $"cs2/barn_cookie/{path}_{BitConverter.SingleToInt32Bits( scale.x ):x8}_{BitConverter.SingleToInt32Bits( scale.y ):x8}";
		if ( offset != Vector2.Zero )
			name += $"_{BitConverter.SingleToInt32Bits( offset.x ):x8}_{BitConverter.SingleToInt32Bits( offset.y ):x8}";
		if ( Texture.Find( name ) is { } existing ) return existing;

		var result = Texture.Create( source?.Width ?? 256, source?.Height ?? 256 ).WithFormat( ImageFormat.RGBA8888 )
			.WithUAVBinding().WithName( name ).Finish();
		var shader = new ComputeShader( "shaders/cs2/barn_cookie.shader" );
		shader.Attributes.Set( "Cookie", source ?? Texture.White );
		shader.Attributes.Set( "Roundness", source is null ? shape : -1f );
		shader.Attributes.Set( "Softness", softness );
		shader.Attributes.Set( "Projected", result );
		shader.Attributes.Set( "UvScale", scale );
		shader.Attributes.Set( "UvOffset", offset );
		shader.Dispatch( result.Width, result.Height, 1 );
		return result;
	}

}
