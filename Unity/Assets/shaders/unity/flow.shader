// A picture that flows: Unity's ripple, foam and lightning shaders, which make their look from a pattern moved
// over itself. Two layers of the pattern slide past each other, coloured between a dark and a light colour, in
// rings spreading from the middle if the material is of ripples.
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

float3 g_vFlowLight < Default3( 1.0, 1.0, 1.0 ); >;
float3 g_vFlowDark < Default3( 0.0, 0.0, 0.0 ); >;
float2 g_vFlowA < Default2( 0.0, 0.2 ); >;
float2 g_vFlowB < Default2( 0.0, 0.4 ); >;
float g_flFlowTiling < Default( 1.0 ); >;
float g_flRings < Default( 0.0 ); >;
float g_flRingSpeed < Default( 2.0 ); >;
float g_flTintOpacity < Default( 1.0 ); >;
// g_flRings and g_flRingSpeed: how many rings spread from the middle, and how fast; none if nothing.

[shader( "pixel" )] PS_OUTPUT MainPs( PS_INPUT i )
{
	float2 uv = i.vTextureCoords.xy;
	float4 a = Tex2DS( g_tColor, g_sAniso, uv * g_flFlowTiling + g_flTime * g_vFlowA );
	float4 b = Tex2DS( g_tColor, g_sAniso, uv * g_flFlowTiling * 1.7 + g_flTime * g_vFlowB );
	float pattern = max( a.r, max( a.g, a.b ) ) * a.a, other = max( b.r, max( b.g, b.b ) ) * b.a;
	float amount = saturate( pattern * ( 0.5 + other ) * 1.5 );

	// Rings, if the material has any: such a strip's picture runs outward from the middle along V. Chosen without
	// branching on the material, whose values a GPU-driven draw can't branch on.
	float out_ = uv.y;
	float ring = 0.5 + 0.5 * sin( out_ * g_flRings - g_flTime * g_flRingSpeed + pattern * 2.0 );
	float rings = saturate( ring * ring * ring * ( 0.6 + pattern ) ) * ( 1.0 - smoothstep( 0.7, 1.0, out_ ) ) * smoothstep( 0.0, 0.15, out_ );
	amount = lerp( amount, rings, step( 0.0001, g_flRings ) );

	FinalCombinerInput_t surface = PS_CommonProcessing( i );
	surface.vDiffuseColor = 0;
	surface.vSpecularColor = 0;
	surface.vEmissive = lerp( g_vFlowDark, g_vFlowLight, amount ) * i.vVertexColor.rgb;
	surface.flOpacity = amount * g_flTintOpacity;
	return PS_FinalCombiner( surface );
}

#endif // PS
