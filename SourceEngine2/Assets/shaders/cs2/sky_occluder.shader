#include "sbox/pass.slangh"

Mode( Forward );
Mode( SkyOccluder, S_MODE_OPEN_SKY );
Mode( Depth, "depth_only.shader" );

#include "sbox/system.slangh"
#include "sbox/shading.slangh"
#include "sbox/instancing.slangh"

BoolAttribute( DoNotCastShadows, true );

struct VertexInput
{
	float3 Position : POSITION;
	uint Instance : TEXCOORD13;
};

[shader( "vertex" )] float4 MainVs( VertexInput i ) : SV_Position
{
	return Position3WsToPs( mul( GetTransformMatrix( i.Instance ), float4( i.Position, 1 ) ) );
}

StaticCombo( S_MODE_OPEN_SKY, 0..1, Sys( ALL ) );

RenderState( ColorWriteEnable0, false );
RenderState( DepthEnable, true );
RenderState( CullMode, BACK );
RenderState( StencilEnable, true );
RenderState( StencilReadMask, 128 );
RenderState( StencilRef, 128 );

#if S_MODE_OPEN_SKY
	RenderState( DepthFunc, ALWAYS );
	RenderState( DepthWriteEnable, true );
	RenderState( StencilFunc, EQUAL );
	RenderState( StencilWriteMask, 0 );
#else
	RenderState( DepthFunc, GREATER_EQUAL );
	RenderState( DepthWriteEnable, false );
	RenderState( StencilFunc, ALWAYS );
	RenderState( StencilWriteMask, 128 );
	RenderState( StencilPassOp, REPLACE );
#endif

[shader( "pixel" )] float MainPs( float4 position : SV_Position ) : SV_Depth
{
#if S_MODE_OPEN_SKY
	return 0;
#else
	return position.z;
#endif
}
