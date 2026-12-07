// A beam of light on a strip: Unity's beam shader, which makes its picture up. Bright down the middle, glowing
// out to the edges in two colours, with streaks running along it.
#include "sbox/pass.slangh"

Mode( Forward );
Mode( Depth, S_MODE_DEPTH );

#include "sbox/features.slangh"
Feature( F_TRANSLUCENT, 0..1, "Blending" );
Feature( F_UNITY_ADDITIVE, 0..1, "Blending" );

StaticCombo( S_TRANSLUCENT, F_TRANSLUCENT, Sys( ALL ) );
#define MATERIAL_CONTROLLED_BACKFACES 1
#define S_ALPHA_TEST 0
// No lighting and no reflections: the colour drawn is the texture's.
#define S_UNLIT 1
#include "sbox/system.slangh"
#include "sbox/shading.slangh"

struct VS_INPUT
{
	#include "sbox/standard_vertex_input.slangh"
	// A mesh's own colours: white where it has none, or its material has a picture.
	float4 vColor : COLOR0 < Semantic( Color ); >;
};

struct PS_INPUT
{
	#include "sbox/standard_pixel_input.slangh"
};

#if ( PROGRAM == VFX_PROGRAM_VS )
#include "sbox/standard_vertex_processing.slangh"

[shader( "vertex" )] PS_INPUT MainVs( VS_INPUT i )
{
	PS_INPUT o = VS_SharedStandardProcessing( i );
	o.vVertexColor.rgb *= SrgbGammaToLinear( i.vColor.rgb );
	return VS_CommonProcessing_Post( o );
}

#endif // VS

#if ( PROGRAM == VFX_PROGRAM_PS )
StaticCombo( S_UNITY_ADDITIVE, F_UNITY_ADDITIVE, Sys( ALL ) );
#if S_TRANSLUCENT
	// Unity's own blends: over what is behind, or added to it.
	#define BLEND_MODE_ALREADY_SET
	RenderState( BlendEnable, !S_MODE_DEPTH );
	RenderState( SrcBlend, SRC_ALPHA );
	RenderState( DstBlend, S_UNITY_ADDITIVE ? ONE : INV_SRC_ALPHA );
#endif

#define COLOR_SAMPLER_DEFINED
Texture2D g_tColor < Channel( RGBA, Box( TextureColor ), Srgb ); OutputFormat( BC7 ); SrgbRead( true ); >;
#include "sbox/samplers.slangh"
#include "sbox/standard_pixel_processing.slangh"

float3 g_vGlowLight < Default3( 1.0, 0.94, 0.5 ); >;
float3 g_vGlowDark < Default3( 1.0, 0.54, 0.0 ); >;
float g_flBeamWidth < Default( 0.14 ); >;
float g_flCentre < Default( 5.0 ); >;
// How bright its glow is.
float g_flBrightness < Default( 1.0 ); >;
float g_flScroll < Default( 6.0 ); >;
// Which way the strip's picture runs: 0 along V, 1 along U.
float g_flAlongU < Default( 0.0 ); >;
float g_flTintOpacity < Default( 1.0 ); >;

float Hash( float2 p ) { return frac( sin( dot( p, float2( 127.1, 311.7 ) ) ) * 43758.5453 ); }
float Noise( float2 p )
{
	float2 i = floor( p ), f = frac( p );
	f = f * f * ( 3.0 - 2.0 * f );
	return lerp( lerp( Hash( i ), Hash( i + float2( 1, 0 ) ), f.x ), lerp( Hash( i + float2( 0, 1 ) ), Hash( i + float2( 1, 1 ) ), f.x ), f.y );
}

[shader( "pixel" )] PS_OUTPUT MainPs( PS_INPUT i )
{
	float2 uv = g_flAlongU > 0.5 ? i.vTextureCoords.yx : i.vTextureCoords.xy;
	float across = abs( uv.x * 2.0 - 1.0 );
	float streak = Noise( float2( uv.x * 5.0, uv.y * 12.0 - g_flTime * g_flScroll ) );
	float glow = saturate( 1.0 - across );
	glow *= glow;
	float core = saturate( 1.0 - across / max( g_flBeamWidth * 2.0, 0.02 ) );
	core *= core;
	float3 color = lerp( g_vGlowDark, g_vGlowLight, glow ) * glow * g_flBrightness * ( 0.7 + 0.6 * streak ) + core * g_flCentre * lerp( g_vGlowLight, float3( 1, 1, 1 ), 0.6 );

	FinalCombinerInput_t surface = PS_CommonProcessing( i );
	surface.vDiffuseColor = 0;
	surface.vSpecularColor = 0;
	surface.vEmissive = color * i.vVertexColor.rgb;
	surface.flOpacity = saturate( glow * ( 0.6 + 0.4 * streak ) + core ) * g_flTintOpacity;
	return PS_FinalCombiner( surface );
}

#endif // PS
