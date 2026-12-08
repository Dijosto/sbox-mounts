// The outlines Bloons TD 6 draws round its towers: its SimpleUnlitOutline shader's "Outline" pass, which the game's Tower
// Outlines renderer feature draws after everything solid. Each vertex is pushed out across the screen along its normal,
// 0.7 of a unit at most (times the vertex's alpha and the colour's), and filled with the material's outline colour.
//
// The game keeps the outline off its outlined models with the stencil they mark (unlit.shader's F_UNITY_STENCIL marks
// bit 64 here, which the engine's own bits 1, 2 and 4 leave free).
#include "sbox/pass.slangh"

Mode( Forward );

#include "sbox/features.slangh"
// Which of the eight marks (unlit.shader) is its own model's.
Feature( F_UNITY_OUTLINE_ID, 0..7, "Stencil" );
StaticCombo( S_UNITY_OUTLINE_ID, F_UNITY_OUTLINE_ID, Sys( ALL ) );
#define S_ALPHA_TEST 0
#define S_UNLIT 1
#include "sbox/system.slangh"
#include "sbox/shading.slangh"

struct VS_INPUT
{
	#include "sbox/standard_vertex_input.slangh"
	// Each vertex's alpha is how wide the outline is there.
	float4 vColor : COLOR0 < Semantic( Color ); >;
};

struct PS_INPUT
{
	#include "sbox/standard_pixel_input.slangh"
};

#if ( PROGRAM == VFX_PROGRAM_VS )
#include "sbox/standard_vertex_processing.slangh"

// rgb the outline's colour; a how far it reaches, in inches: the game's 0.7 of a unit times the colour's own alpha.
float4 g_vOutlineColor;

[shader( "vertex" )] PS_INPUT MainVs( VS_INPUT i )
{
	PS_INPUT o = VS_SharedStandardProcessing( i );
	// The game pushes the clip position across the screen by the view-space normal's across-and-up part, as the projection
	// scales it: clip xy += n.xy * (P00, P11) * 0.7 * vertex alpha * outline alpha. That is the same as moving the point
	// in view space by the normal with its depth part taken out, which is done here in world space (the clip position
	// is made again from the world position after this; the camera's depth axis is the one the projection's w row reads).
	float3 normal = normalize( Vector3WsToVs( normalize( o.vNormalWs ) ) );
	float3 depth = normalize( float3( g_matViewToProjection[3][0], g_matViewToProjection[3][1], g_matViewToProjection[3][2] ) );
	float3 across = normal - depth * dot( normal, depth );
	o.vPositionWs += Vector3VsToWs( across ) * i.vColor.a * g_vOutlineColor.a;
	o.vPositionPs = Position3WsToPs( o.vPositionWs );
	return VS_CommonProcessing_Post( o );
}

#endif // VS

#if ( PROGRAM == VFX_PROGRAM_PS )
// After everything solid, as the game draws it, though it hides what is behind it as anything solid does.
BoolAttribute( translucent, true );
#define BLEND_MODE_ALREADY_SET
RenderState( BlendEnable, false );
#define DEPTH_STATE_ALREADY_SET
RenderState( DepthEnable, true );
RenderState( DepthWriteEnable, true );
RenderState( DepthFunc, GREATER_EQUAL );
#define CULL_MODE_ALREADY_SET
RenderState( CullMode, BACK );
// Only where its own model's mark is not.
#define STENCIL_ALREADY_SET
RenderState( StencilEnable, true );
RenderState( StencilFunc, NOT_EQUAL );
// Kept off only its own model's mark (unlit.shader: 64 and which mark it is, in bits 8, 16 and 32).
RenderState( StencilRef, 64 + S_UNITY_OUTLINE_ID * 8 );
RenderState( StencilReadMask, 120 );
RenderState( StencilWriteMask, 0 );
RenderState( StencilPassOp, KEEP );

#include "sbox/samplers.slangh"
#include "sbox/standard_pixel_processing.slangh"

float4 g_vOutlineColor;

[shader( "pixel" )] PS_OUTPUT MainPs( PS_INPUT i )
{
	FinalCombinerInput_t surface = PS_CommonProcessing( i );
	surface.vDiffuseColor = 0;
	surface.vSpecularColor = 0;
	surface.vEmissive = g_vOutlineColor.rgb;
	surface.flOpacity = 1.0;
	return PS_FinalCombiner( surface );
}

#endif // PS
