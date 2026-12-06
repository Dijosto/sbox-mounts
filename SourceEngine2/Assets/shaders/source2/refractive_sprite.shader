#include "sbox/pass.slangh"
Mode( Forward );
#include "sbox/shared.slangh"

struct SpriteVertex
{
	float3 position : POSITION < Semantic( None ); >;
	float4 uv : TEXCOORD0 < Semantic( None ); >;
	float4 offset : TEXCOORD1 < Semantic( None ); >;
	float4 tint : TANGENT < Semantic( None ); >;
};
struct SpritePixel
{
	float4 position : SV_Position;
	float4 sheetUv : TEXCOORD0;
	float blend : TEXCOORD1;
	float4 tint : COLOR0;
};
float4 g_vFrameBufferCopyRectangle < Attribute( "FrameBufferCopyRectangle" ); Default4( 0, 0, 1, 1 ); >;
float4 SheetInfo < Attribute( "SheetInfo" ); >;
bool SnapToFrame < Attribute( "SnapToFrame" ); >;
Texture2D ParticleSceneDepth < Attribute( "ParticleSceneDepth" ); SrgbRead( false ); >;
float FeatherDistance < Attribute( "FeatherDistance" ); >;
float Strength < Attribute( "RefractionAmount" ); >;
Texture2D NormalSheet < Attribute( "NormalSheet" ); SrgbRead( false ); >;
Texture2D SceneColor < Attribute( "FrameBufferCopyTexture" ); SrgbRead( false ); >;
[shader("vertex")] SpritePixel MainVs(SpriteVertex v)
{
	SpritePixel o;
	o.position = Position3WsToPs(v.position + Vector3VsToWs(float3(v.offset.xy, 0)));
	o.tint = v.tint;
	if ( SnapToFrame )
	{
		o.sheetUv.xy = Sheet::Single( SheetInfo, v.uv.z, v.uv.w, v.uv.xy );
		o.sheetUv.zw = o.sheetUv.xy;
		o.blend = 0;
	}
	else
	{
		Sheet::Blended( SheetInfo, v.uv.z, v.uv.w, v.uv.xy, o.sheetUv.xy, o.sheetUv.zw, o.blend );
	}
	return o;
}
RenderState( CullMode, NONE );
RenderState( DepthWriteEnable, false );
RenderState( BlendEnable, true );
RenderState( SrcBlend, SRC_ALPHA );
RenderState( DstBlend, INV_SRC_ALPHA );
[shader("pixel")] float4 MainPs(SpritePixel i) : SV_Target0
{
	float4 normal = NormalSheet.Sample(g_sBilinearClamp,i.sheetUv.xy);
	if (i.blend > 0) normal = lerp(normal,NormalSheet.Sample(g_sBilinearClamp,i.sheetUv.zw),i.blend);
	float2 uv = i.position.xy * g_vInvViewportSize.xy - (normal.rg * 2 - 1) * (normal.a * Strength);
	float3 rgb = SceneColor.SampleLevel(g_sBilinearClamp,uv * g_vFrameBufferCopyRectangle.zw,0).rgb;
	float sceneDepth = ParticleSceneDepth.Load(int3(i.position.xy, 0)).r;
	if (sceneDepth > i.position.z) discard;
	float separation = Depth::Linearize(Depth::Normalize(sceneDepth), i.position.xy) - Depth::Linearize(Depth::Normalize(i.position.z), i.position.xy);
	float visibility = FeatherDistance > 0 ? saturate(separation / FeatherDistance) : 1;
	return float4(rgb * i.tint.rgb, normal.a * i.tint.a * visibility);
}
