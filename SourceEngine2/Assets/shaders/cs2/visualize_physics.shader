#include "sbox/pass.slangh"

Mode( Default );
Mode( Forward );
Mode( Depth );

Feature( F_WIREFRAME, 0..1 );
Feature( F_VERTEX_COLORS, 0..1 );
Feature( F_DISABLE_DEPTHTEST, 0..1 );
Feature( F_TRANSLUCENT, 0..1 );
StaticCombo( S_WIREFRAME, F_WIREFRAME, Sys( ALL ) );
StaticCombo( S_VERTEX_COLORS, F_VERTEX_COLORS, Sys( ALL ) );
StaticCombo( S_TRANSLUCENT, F_TRANSLUCENT, Sys( ALL ) );

#include "sbox/system.slangh"
#include "sbox/shading.slangh"
#include "sbox/instancing.slangh"

RenderState( FillMode, F_WIREFRAME ? WIREFRAME : SOLID );
RenderState( CullMode, F_WIREFRAME ? NONE : BACK );
// Borealis uses reverse depth. Bias the overlay toward the viewer.
RenderState( DepthBias, F_WIREFRAME ? 2 : 1 );
RenderState( DepthBiasClamp, 0.0005 );
RenderState( SlopeScaleDepthBias, 0.5 );
RenderState( DepthFunc, F_DISABLE_DEPTHTEST ? ALWAYS : GREATER_EQUAL );
RenderState( ColorWriteEnable0, RGB );
#if S_TRANSLUCENT
	BoolAttribute( translucent, true );
	RenderState( BlendEnable, true );
	RenderState( SrcBlend, SRC_ALPHA );
	RenderState( DstBlend, INV_SRC_ALPHA );
	RenderState( DepthWriteEnable, false );
#endif

float3 g_vColorTint < Default3( 1, 1, 1 ); >;
float g_flAlpha < Default( 1 ); >;

struct VertexInput
{
	float3 Position : POSITION;
	uint Instance : TEXCOORD13;
#if S_VERTEX_COLORS
	float4 Color : COLOR0;
#endif
};

struct PixelInput
{
	float4 ClipPosition : SV_Position;
	float4 Color : COLOR0;
#if !S_WIREFRAME
	float3 WorldPosition : TEXCOORD0;
#endif
};

[shader( "vertex" )] PixelInput MainVs( VertexInput i )
{
	PixelInput o;
	float3 position = mul( GetTransformMatrix( i.Instance ), float4( i.Position, 1 ) );
	o.ClipPosition = Position3WsToPs( position );
	float4 tint = GetExtraPerInstanceShaderData( i.Instance ).vTint;
	o.Color = float4( SrgbGammaToLinear( tint.rgb ) * g_vColorTint, tint.a * g_flAlpha );
#if S_VERTEX_COLORS
	o.Color *= i.Color;
#endif
#if !S_WIREFRAME
	o.WorldPosition = position;
#endif
	return o;
}

[shader( "pixel" )] float4 MainPs( PixelInput i ) : SV_Target0
{
	float4 color = i.Color;
#if !S_WIREFRAME
	float3 normal = normalize( cross( ddy( i.WorldPosition ), ddx( i.WorldPosition ) ) );
	float3 toEye = g_vCameraPositionWs - i.WorldPosition;
	float light = saturate( dot( normalize( toEye ), -g_vCameraDirWs ) );
	light *= 128.0 / max( 128.0, length( toEye ) );
	light *= 0.5 + 0.5 * dot( normal, -g_vCameraDirWs );
	color.rgb *= light * float3( 1, 0.9, 0.8 );
#endif
	return color;
}
