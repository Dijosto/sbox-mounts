HEADER
{
	Description = "Real Virtuality flowing water";
}
FEATURES
{
	#include "common/features.hlsl"
	Feature( F_TRANSLUCENT, 0..1, "Alpha blended surface" );
}
MODES
{
	Forward();
}
COMMON
{
	#define CUSTOM_MATERIAL_INPUTS
	#include "common/shared.hlsl"
}
struct VertexInput
{
	#include "common/vertexinput.hlsl"
};
struct PixelInput
{
	#include "common/pixelinput.hlsl"
};
VS
{
	#include "common/vertex.hlsl"
	PixelInput MainVs( VertexInput v )
	{
		PixelInput o = ProcessVertex( v );
		return FinalizeVertex( o );
	}
}
PS
{
	StaticCombo( S_TRANSLUCENT, F_TRANSLUCENT, Sys( ALL ) );

	#include "common/pixel.hlsl"
	// After the include, which sets its own defaults.
	RenderState( DepthWriteEnable, false );
	RenderState( CullMode, NONE );
	#include "rv_lighting.hlsl"
	#include "rv_normal.hlsl"
	SamplerState StreamSampler < Filter( ANISO ); AddressU( WRAP ); AddressV( WRAP ); >;

	// Red and green hold the direction of the current across the stream's own UV space.
	CreateInputTexture2D( Flow, Linear, 8, "", "", "Stream", Default4( 0.5, 0.5, 0, 1 ) );
	Texture2D g_tFlow < Channel( RGBA, Box( Flow ), Linear ); OutputFormat( RGBA8888 ); SrgbRead( false ); >;
	CreateInputTexture2D( Ripple, Linear, 8, "", "", "Stream", Default4( 0.5, 0.5, 1, 1 ) );
	Texture2D g_tRipple < Channel( RGBA, Box( Ripple ), Linear ); OutputFormat( RGBA8888 ); SrgbRead( false ); >;
	float g_flPackedNormal < Default( 0 ); >;

	float3 g_vWaterColor < Default3( 0.04, 0.055, 0.067 ); >;
	float g_flOpacity < Default( 0.37 ); >;
	float g_flRoughness < Default( 0.08 ); >;

	// Ripple tiles per unit of stream UV, how far the current carries them in one cycle, and cycles per second.
	float g_flRippleTiling < Default( 60 ); >;
	float g_flRippleStrength < Default( 0.35 ); >;
	float g_flFlowDistance < Default( 0.6 ); >;
	float g_flFlowRate < Default( 0.35 ); >;
	// The depth in metres at which the water reaches its full opacity.
	float g_flClearDepth < Default( 0.4 ); >;
	// Stream UV per metre, for surfaces that are mapped by position.
	float g_flWorldScale < Default( 0 ); >;

	float4 MainPs( PixelInput i ) : SV_Target0
	{
		Material m = Material::Init( i.vPositionWithOffsetWs, i.vPositionSs );
		// A pond's surface has no UVs of its own, so its ripples are laid out across the world.
		float2 uv = g_flWorldScale > 0 ? m.WorldPosition.xy * (0.0254 * g_flWorldScale) : i.vTextureCoords.xy;
		float2 flow = (g_tFlow.Sample( StreamSampler, uv ).rg * 2 - 1) * g_flFlowDistance;

		// Two copies of the ripples half a cycle apart, each fading out before its distortion shows.
		// Still water drifts slowly so that a pond isn't frozen.
		float2 base = uv * g_flRippleTiling + g_flTime * float2( 0.011, 0.007 );
		float phase = frac( g_flTime * g_flFlowRate );
		float2 dx = ddx( base ), dy = ddy( base );
		float4 first = g_tRipple.SampleGrad( StreamSampler, base - flow * phase, dx, dy );
		float4 second = g_tRipple.SampleGrad( StreamSampler, base - flow * frac( phase + 0.5 ) + 0.37, dx, dy );
		float4 packed = lerp( first, second, abs( 1 - 2 * phase ) );

		float3 surface = normalize( i.vNormalWs );
		float3 ripple = RvWorldNormalGrad( surface, ddx( i.vPositionWithOffsetWs ), ddy( i.vPositionWithOffsetWs ), dx, dy, packed, g_flPackedNormal );
		m.GeometricNormal = i.vNormalWs;
		m.Normal = normalize( lerp( surface, ripple, g_flRippleStrength ) );
		m.Albedo = g_vWaterColor;
		m.Roughness = g_flRoughness;

		// Shallow water is clear looking down and mirrors the bank at a glancing angle.
		float3 view = normalize( g_vCameraPositionWs - m.WorldPosition );
		float glance = pow( 1 - saturate( abs( dot( view, m.Normal ) ) ), 3 );
		m.Opacity = saturate( g_flOpacity + (1 - g_flOpacity) * glance );

		// Water clears as it shallows, so a pond's flat sheet shows only where the ground dips under it.
		float3 bed = Depth::GetWorldPosition( i.vPositionSs.xy );
		float depthMetres = max( 0, m.WorldPosition.z - bed.z ) * 0.0254;
		m.Opacity *= saturate( depthMetres / max( g_flClearDepth, 0.001 ) );
		return ShadeRvSurface( m, 1.0.xxx, 1.0.xxx );
	}
}
