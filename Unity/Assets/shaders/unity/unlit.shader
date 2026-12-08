// Unity's unlit materials: a texture and a tint, drawn at full brightness whatever the lighting.
#include "sbox/pass.slangh"

Mode( Forward );
Mode( Depth, S_MODE_DEPTH );

#include "sbox/features.slangh"
Feature( F_TRANSLUCENT, 0..1, "Blending" );
Feature( F_UNITY_ADDITIVE, 0..1, "Blending" );
Feature( F_UNITY_PULSE, 0..1, "Animation" );
Feature( F_UNITY_STENCIL, 0..8, "Stencil" );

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

// A picture the game's ScrollTexture slides (where g_flScrollHeld says so), worked out in Unity's UV: the slide
// starts at the range's first value and moves at the rate along one axis, going back to the start once it passes the
// range's second value (which only a rising slide can); the picture is mirrored on the flipped axes, and the slide
// added on its axis, or on both for the lit shader that adds both its offsets to both.
float g_flScrollHeld < Default( 0.0 ); >;
float g_flScrollRate;
float2 g_vScrollAxis;
float2 g_vScrollRange < Default2( 0.0, 1.0 ); >;
float2 g_vScrollFlip;
float g_flScrollBoth;

[shader( "vertex" )] PS_INPUT MainVs( VS_INPUT i )
{
	PS_INPUT o = VS_SharedStandardProcessing( i );
	float travel = g_flScrollRate * g_flTime;
	float span = g_vScrollRange.y - g_vScrollRange.x;
	float wraps = step( 0.0, g_flScrollRate ) * step( 0.0001, span );
	float slide = g_vScrollRange.x + travel - wraps * span * floor( travel / max( span, 0.0001 ) );
	slide = lerp( slide, g_vScrollRange.x, step( span, 0.0 ) * step( 0.0, travel ) );
	float2 unity = float2( i.vTexCoord.x, 1.0 - i.vTexCoord.y );
	unity = lerp( unity, 1.0 - unity, g_vScrollFlip ) + lerp( g_vScrollAxis, float2( 1.0, 1.0 ), g_flScrollBoth ) * slide;
	o.vTextureCoords.xy = lerp( o.vTextureCoords.xy, float2( unity.x, 1.0 - unity.y ), g_flScrollHeld );
	o.vVertexColor.rgb *= SrgbGammaToLinear( i.vColor.rgb );
	return VS_CommonProcessing_Post( o );
}

#endif // VS

#if ( PROGRAM == VFX_PROGRAM_PS )
StaticCombo( S_UNITY_ADDITIVE, F_UNITY_ADDITIVE, Sys( ALL ) );
StaticCombo( S_UNITY_PULSE, F_UNITY_PULSE, Sys( ALL ) );
StaticCombo( S_UNITY_STENCIL, F_UNITY_STENCIL, Sys( ALL ) );
#if S_UNITY_STENCIL
	// The game's outlined models mark the stencil where they draw, and its outlines (outline.shader) keep off what is
	// marked. Bit 64 is the mark: the engine keeps 1 (drawn only where it is clear, as the engine draws), 2 and 4.
	// Bits 8, 16 and 32 say which of eight marks it is (S_UNITY_STENCIL less one), so that a model's outline keeps off
	// only its own model and still draws over another outlined one behind it.
	#define STENCIL_ALREADY_SET
	RenderState( StencilEnable, true );
	RenderState( StencilFunc, NOT_EQUAL );
	RenderState( StencilRef, 65 + ( S_UNITY_STENCIL - 1 ) * 8 );
	RenderState( StencilReadMask, 1 );
	RenderState( StencilWriteMask, 120 );
	RenderState( StencilPassOp, REPLACE );
#endif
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

#if S_UNITY_PULSE
// A colour a script moves between two along a curve: 32 points through its run, four to a setting. The run
// is timed from when the object was made, which it gives as an attribute of its own.
float4 g_vPulseFrom < Default4( 1.0, 1.0, 1.0, 1.0 ); >;
float4 g_vPulseTo < Default4( 1.0, 1.0, 1.0, 1.0 ); >;
float g_flPulseLength < Default( 1.0 ); >;
float g_flPulseLoops < Default( 1.0 ); >;
float4 g_vPulse0; float4 g_vPulse1; float4 g_vPulse2; float4 g_vPulse3;
float4 g_vPulse4; float4 g_vPulse5; float4 g_vPulse6; float4 g_vPulse7;
float g_flUnityTime < Attribute( "UnityTime" ); Default( 0.0 ); >;

float PulsePoint( int index )
{
	float4 points[8] = { g_vPulse0, g_vPulse1, g_vPulse2, g_vPulse3, g_vPulse4, g_vPulse5, g_vPulse6, g_vPulse7 };
	return points[index / 4][index % 4];
}

float4 Pulse()
{
	float through = g_flUnityTime / max( g_flPulseLength, 0.0001 );
	through = g_flPulseLoops > 0.5 ? frac( through ) : saturate( through );
	float at = through * 31.0;
	int below = min( (int)floor( at ), 30 );
	float value = lerp( PulsePoint( below ), PulsePoint( below + 1 ), at - below );
	return lerp( g_vPulseFrom, g_vPulseTo, saturate( value ) );
}
#endif

[shader( "pixel" )] PS_OUTPUT MainPs( PS_INPUT i )
{
	float4 color = Tex2DS( g_tColor, g_sAniso, i.vTextureCoords.xy );
	FinalCombinerInput_t surface = PS_CommonProcessing( i );
	surface.vDiffuseColor = 0;
	surface.vSpecularColor = 0;
#if S_UNITY_PULSE
	float4 pulse = Pulse();
	color.rgb *= SrgbGammaToLinear( pulse.rgb );
	color.a *= pulse.a;
#endif
	surface.vEmissive = color.rgb * i.vVertexColor.rgb;
	surface.flOpacity = color.a * g_flTintOpacity;
	if ( surface.flOpacity <= g_flAlphaRef ) discard;
	return PS_FinalCombiner( surface );
}

#endif // PS
