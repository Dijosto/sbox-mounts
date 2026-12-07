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
	float4 alphaUv : TEXCOORD0;
	float4 colorUv : TEXCOORD1;
	float2 blends : TEXCOORD2;
	float4 tint : COLOR0;
	float3 worldPosition : TEXCOORD3;
};

float4 EmitterDistanceFade < Attribute( "EmitterDistanceFade" ); >;
float3 EmitterPosition < Attribute( "EmitterPosition" ); >;
float4 LayerParameters < Attribute( "LayerParameters" ); >;
float4 SheetInfo < Attribute( "SheetInfo" ); >;
bool SnapToFrame < Attribute( "SnapToFrame" ); >;
float FeatherDistance < Attribute( "FeatherDistance" ); >;
Texture2D SpriteSheet < Attribute( "SpriteSheet" ); SrgbRead( true ); >;
Texture2D ParticleSceneDepth < Attribute( "ParticleSceneDepth" ); SrgbRead( false ); >;

float4 FrameUvs( float sequence, float time, float zoom, float2 uv, out float blend )
{
	SheetDataSamplerParams_t p;
	p.m_flSheetTextureBaseV = SheetInfo.x;
	p.m_flOOSheetTextureWidth = 1 / SheetInfo.y;
	p.m_flOOSheetTextureHeight = SheetInfo.z;
	p.m_flSheetTextureWidth = SheetInfo.y;
	p.m_flSheetSequenceCount = SheetInfo.w;
	p.m_flSequenceAnimationTimescale = 1;
	p.m_flSequenceIndex = sequence;
	p.m_flSequenceAnimationTime = time;
	SheetDataSamplerOutput_t frames = SampleSheetData( g_sPointWrap, g_SheetTexture, p, false );
	blend = frames.m_flAnimationBlendValue;
	float4 local = ComputeTexcoordsForZoomAmount( zoom, blend, uv.xyxy );
	return float4( lerp( frames.m_vFrame0Bounds.xy, frames.m_vFrame0Bounds.zw, local.xy ),
		lerp( frames.m_vFrame1Bounds.xy, frames.m_vFrame1Bounds.zw, local.zw ) );
}

[shader("vertex")]
SpritePixel MainVs( SpriteVertex v )
{
	SpritePixel o;
	o.worldPosition = v.position + Vector3VsToWs( float3( v.offset.xy, 0 ) );
	o.position = Position3WsToPs( o.worldPosition );
	o.tint = v.tint;
	if ( EmitterDistanceFade.y > 0 )
	{
		Sheet::Blended( SheetInfo, v.uv.z, v.uv.w, v.uv.xy, o.alphaUv.xy, o.alphaUv.zw, o.blends.x );
		if ( SnapToFrame ) o.blends.x = 0;
		o.colorUv = o.alphaUv;
		o.blends.y = o.blends.x;
		float t = saturate( (distance( g_vCameraPositionWs, EmitterPosition ) - EmitterDistanceFade.x) / (EmitterDistanceFade.y - EmitterDistanceFade.x) );
		o.tint.a *= lerp( EmitterDistanceFade.z, EmitterDistanceFade.w, t );
		if ( o.tint.a == 0 ) o.position = float4( 0, 0, 0, 1 );
	}
	else
	{
		o.alphaUv = FrameUvs( v.uv.z, v.uv.w, 1, v.uv.xy, o.blends.x );
		o.colorUv = FrameUvs( v.offset.z, v.uv.w * LayerParameters.x, LayerParameters.y, v.uv.xy, o.blends.y );
	}
	if ( LayerParameters.w > LayerParameters.z )
	{
		float ratio = v.offset.w / max( distance( v.position, g_vCameraPositionWs ), 1e-6 );
		float fade = saturate( (LayerParameters.w - ratio) / (LayerParameters.w - LayerParameters.z) );
		if ( EmitterDistanceFade.y == 0 ) o.tint *= fade;
		else if ( g_matViewToProjection[3].w == 0 ) o.tint.a *= fade;
	}
	return o;
}

RenderState( CullMode, NONE );
RenderState( DepthWriteEnable, false );
RenderState( BlendEnable, true );
RenderState( SrcBlend, SRC_ALPHA );
RenderState( DstBlend, INV_SRC_ALPHA );

[shader("pixel")]
float4 MainPs( SpritePixel i ) : SV_Target0
{
	float4 sample = lerp( SpriteSheet.Sample( g_sBilinearClamp, i.alphaUv.xy ),
		SpriteSheet.Sample( g_sBilinearClamp, i.alphaUv.zw ), i.blends.x );
	float alpha = sample.a;
	float3 rgb = sample.rgb;
	if ( EmitterDistanceFade.y == 0 ) rgb = lerp( SpriteSheet.Sample( g_sBilinearClamp, i.colorUv.xy ).rgb,
		SpriteSheet.Sample( g_sBilinearClamp, i.colorUv.zw ).rgb, i.blends.y );
	float depth = ParticleSceneDepth.Load( int3( i.position.xy, 0 ) ).r;
	if ( depth > i.position.z ) discard;
	float separation = Depth::Linearize( Depth::Normalize( depth ), i.position.xy ) - Depth::Linearize( Depth::Normalize( i.position.z ), i.position.xy );
	if ( FeatherDistance > 0 ) alpha *= saturate( separation / FeatherDistance );
	float4 color = float4( rgb, alpha ) * i.tint;
	if ( EmitterDistanceFade.y > 0 ) color.rgb = Fog::Apply( i.worldPosition, i.position.xy, color.rgb );
	return color;
}
