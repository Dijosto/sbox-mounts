// Unity's unlit materials: a texture and a tint, drawn at full brightness whatever the lighting.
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

float g_flTintOpacity < Default( 1.0 ); >;
float g_flAlphaRef < Default( -1.0 ); >;

[shader( "pixel" )] PS_OUTPUT MainPs( PS_INPUT i )
{
	float4 color = Tex2DS( g_tColor, g_sAniso, i.vTextureCoords.xy );
	FinalCombinerInput_t surface = PS_CommonProcessing( i );
	surface.vDiffuseColor = 0;
	surface.vSpecularColor = 0;
	surface.vEmissive = color.rgb * i.vVertexColor.rgb;
	surface.flOpacity = color.a * g_flTintOpacity;
	if ( surface.flOpacity <= g_flAlphaRef ) discard;
	return PS_FinalCombiner( surface );
}

#endif // PS
