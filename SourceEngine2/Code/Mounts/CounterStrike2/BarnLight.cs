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
			|| data.GetValue<Vector2>( "shear" ) != Vector2.Zero
			|| shape is not (0 or 1) ) return false;

		var cookie = data.GetResource<Texture>( "lightcookie" );
		if ( shape == 1 && cookie is null && (!size.x.AlmostEqual( size.y ) || !softX.AlmostEqual( softY )) ) return false;

		// The origin is the near plane of the beam. Brightness is exposure at 100 units past that plane.
		float near = 1f / size.z;
		// A projected cookie covers the rectangle, including the corners outside the inscribed cone.
		float halfWidth = cookie is null && shape == 1 ? size.x : new Vector2( size.x, size.y ).Length;
		float tangent = halfWidth * size.z;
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
		var scale = new Vector2( halfWidth / size.x, halfWidth / size.y );
		light.Cookie = cookie is null && shape == 1 ? CircularAperture( softX )
			: ProjectCookie( cookie, data.GetString( "lightcookie" ), scale, new Vector2( softX, softY ) );
		emitter.Enabled = true;
		return true;
	}

	// Fit the rectangular beam inside the square projection used by an engine spotlight.
	static Texture ProjectCookie( Texture source, string path, Vector2 scale, Vector2 softness )
	{
		if ( !Graphics.IsAvailable ) return source ?? Texture.White;
		bool procedural = source is null;
		if ( procedural ) path = $"aperture/{BitConverter.SingleToInt32Bits( softness.x ):x8}_{BitConverter.SingleToInt32Bits( softness.y ):x8}";
		var name = $"cs2/barn_cookie/{path}_{BitConverter.SingleToInt32Bits( scale.x ):x8}_{BitConverter.SingleToInt32Bits( scale.y ):x8}";
		if ( Texture.Find( name ) is { } existing ) return existing;

		var result = Texture.Create( source?.Width ?? 256, source?.Height ?? 256 ).WithFormat( ImageFormat.RGBA8888 )
			.WithUAVBinding().WithName( name ).Finish();
		var shader = new ComputeShader( "shaders/cs2/barn_cookie.shader" );
		shader.Attributes.Set( "Cookie", source ?? Texture.White );
		shader.Attributes.Set( "Procedural", procedural ? 1 : 0 );
		shader.Attributes.Set( "Softness", softness );
		shader.Attributes.Set( "Projected", result );
		shader.Attributes.Set( "UvScale", scale );
		shader.Dispatch( result.Width, result.Height, 1 );
		return result;
	}

	// A barn aperture has unit transmission throughout its inner disc. Project its radial
	// fade so a narrow feather doesn't amplify the center of the engine spotlight.
	static Texture CircularAperture( float softness )
	{
		softness = Math.Clamp( softness, 0, 1 );
		if ( softness == 0 ) return Texture.White;

		var name = $"cs2/barn_aperture_{BitConverter.SingleToInt32Bits( softness ):x8}";
		if ( Texture.Find( name ) is { } existing ) return existing;

		const int size = 128;
		var pixels = new byte[size * size * 4];
		for ( int y = 0; y < size; y++ )
		for ( int x = 0; x < size; x++ )
		{
			float u = (2 * x + 1f) / size - 1;
			float v = (2 * y + 1f) / size - 1;
			float t = Math.Clamp( (1 - MathF.Sqrt( u * u + v * v )) / softness, 0, 1 );
			int i = (y * size + x) * 4;
			pixels[i] = pixels[i + 1] = pixels[i + 2] = 255;
			pixels[i + 3] = (byte)MathF.Round( 255 * t * t * (3 - 2 * t) );
		}
		return Texture.Create( size, size ).WithName( name ).WithData( pixels ).Finish();
	}
}
