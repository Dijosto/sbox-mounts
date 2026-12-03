#ifndef CYBERPUNK2077_GROUND_HLSL
#define CYBERPUNK2077_GROUND_HLSL

//
// Meshes blending into the terrain where they meet it: a rock's foot, a wall's base, a pipe half sunk in the sand take
// on the ground's colour, normal and roughness for a little way up, so they sit in it rather than cut through it with a
// hard line. The ground is a capture from straight above the camera (GroundCapture.cs) of the terrain's albedo and
// depth. Only objects that set Cp2077GroundBlend blend, which the streamed city does for everything but the terrain.
//

Texture2D g_tCp2077GroundColor < Attribute( "Cp2077GroundColor" ); SrgbRead( false ); >;
Texture2D g_tCp2077GroundDepth < Attribute( "Cp2077GroundDepth" ); SrgbRead( false ); >;
SamplerState g_sCp2077Ground < Filter( BILINEAR ); AddressU( CLAMP ); AddressV( CLAMP ); >;

// The capture camera's position (w: 1 once there's a capture), its right and up axes (w: the captured square's side),
// its forward axis (w: how far up a mesh the ground fades into it), and its near and far planes and texel size
float4 g_vCp2077GroundOrigin < Attribute( "Cp2077GroundOrigin" ); Default4( 0, 0, 0, 0 ); >;
float4 g_vCp2077GroundRight < Attribute( "Cp2077GroundRight" ); Default4( 0, 0, 0, 1 ); >;
float4 g_vCp2077GroundUp < Attribute( "Cp2077GroundUp" ); Default4( 0, 0, 0, 1 ); >;
float4 g_vCp2077GroundForward < Attribute( "Cp2077GroundForward" ); Default4( 0, 0, -1, 1 ); >;
float4 g_vCp2077GroundDepthRange < Attribute( "Cp2077GroundDepthRange" ); Default4( 1, 2, 0, 0 ); >;
float g_flCp2077GroundBlend < Attribute( "Cp2077GroundBlend" ); Default( 0 ); >;

struct Cp2077Ground
{
	// Where in the capture a world position falls
	static float2 Uv( float3 offset )
	{
		return float2( 0.5 + dot( offset, g_vCp2077GroundRight.xyz ) / g_vCp2077GroundRight.w, 0.5 - dot( offset, g_vCp2077GroundUp.xyz ) / g_vCp2077GroundUp.w );
	}

	// How far the ground is from the capture camera, along its forward axis. The projection is orthographic and depth
	// reversed: 1 at the near plane, 0 at the far, where nothing was drawn.
	static float Distance( float2 uv, out bool found )
	{
		float depth = g_tCp2077GroundDepth.SampleLevel( g_sCp2077Ground, uv, 0 ).r;
		found = depth > 0.0;
		return lerp( g_vCp2077GroundDepthRange.y, g_vCp2077GroundDepthRange.x, depth );
	}

	static float Noise( float2 p )
	{
		float2 i = floor( p );
		float2 f = frac( p );
		f = f * f * ( 3.0 - 2.0 * f );
		float a = frac( sin( dot( i, float2( 127.1, 311.7 ) ) ) * 43758.5453 );
		float b = frac( sin( dot( i + float2( 1, 0 ), float2( 127.1, 311.7 ) ) ) * 43758.5453 );
		float c = frac( sin( dot( i + float2( 0, 1 ), float2( 127.1, 311.7 ) ) ) * 43758.5453 );
		float d = frac( sin( dot( i + float2( 1, 1 ), float2( 127.1, 311.7 ) ) ) * 43758.5453 );
		return lerp( lerp( a, b, f.x ), lerp( c, d, f.x ), f.y );
	}

	// The ground's normal, from the slope of its depth across neighbouring texels
	static float3 Normal( float2 uv )
	{
		float texel = g_vCp2077GroundDepthRange.z;
		bool found;
		float left = Distance( uv - float2( texel, 0 ), found );
		float right = Distance( uv + float2( texel, 0 ), found );
		float top = Distance( uv - float2( 0, texel ), found );
		float bottom = Distance( uv + float2( 0, texel ), found );

		float span = 2.0 * texel;
		float3 alongU = g_vCp2077GroundRight.xyz * ( span * g_vCp2077GroundRight.w ) + g_vCp2077GroundForward.xyz * ( right - left );
		float3 alongV = -g_vCp2077GroundUp.xyz * ( span * g_vCp2077GroundUp.w ) + g_vCp2077GroundForward.xyz * ( bottom - top );
		float3 normal = normalize( cross( alongU, alongV ) );
		return dot( normal, g_vCp2077GroundForward.xyz ) > 0.0 ? -normal : normal;
	}

	// Fade the material into the ground where the surface comes within the blend height of it. Flat, upward-facing
	// surfaces are left alone: a road or a floor lies on the ground all over, and would take its colour everywhere.
	static void Blend( float3 positionWs, float3 geometricNormalWs, inout Material m )
	{
		if ( g_flCp2077GroundBlend < 0.5 || g_vCp2077GroundOrigin.w < 0.5 )
			return;

		float3 offset = positionWs - g_vCp2077GroundOrigin.xyz;
		float2 uv = Uv( offset );
		if ( any( uv <= 0.0 ) || any( uv >= 1.0 ) )
			return;

		bool found;
		float ground = Distance( uv, found );
		if ( !found )
			return;

		// Positive above the ground. A little way below it fades out again: cellars and tunnels under the terrain keep
		// their own look.
		float above = ground - dot( offset, g_vCp2077GroundForward.xyz );
		float height = g_vCp2077GroundForward.w * lerp( 0.5, 1.5, Noise( positionWs.xy / 24.0 ) );
		float weight = ( 1.0 - smoothstep( 0.0, height, above ) ) * saturate( 1.0 + above / ( 2.0 * height ) );

		float2 edge = min( uv, 1.0 - uv );
		weight *= saturate( min( edge.x, edge.y ) * 10.0 );
		weight *= 1.0 - smoothstep( 0.75, 0.95, normalize( geometricNormalWs ).z );
		if ( weight <= 0.001 )
			return;

		float3 color = g_tCp2077GroundColor.SampleLevel( g_sCp2077Ground, uv, 0 ).rgb;
		m.Albedo = lerp( m.Albedo, color, weight );
		m.Normal = normalize( lerp( m.Normal, Normal( uv ), weight ) );
		m.Roughness = lerp( m.Roughness, 0.9, weight );
		m.Metalness = lerp( m.Metalness, 0.0, weight );
	}
};

#endif
