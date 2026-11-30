HEADER
{
	Description = "Real Virtuality Super model surfaces";
}
FEATURES
{
	#include "common/features.hlsl"
	Feature( F_TRANSLUCENT, 0..1, "Alpha blended surface" );
	Feature( F_ALPHA_TEST, 0..1, "Cutout surface" );
	Feature( F_COVERAGE, 0..1, "Fractional cutout coverage" );
	FeatureRule( Allow1( F_TRANSLUCENT, F_ALPHA_TEST, F_COVERAGE ), "Choose one opacity mode" );
	Feature( F_SKIN, 0..1, "Skin" );
}
MODES
{
	Forward();
	Depth( S_MODE_DEPTH );
}
COMMON
{
	#define S_UV2 1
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
	nointerpolation float2 vLodInterval : TEXCOORD15;
	nointerpolation float3 vInstanceOriginWs : TEXCOORD14;
};
VS
{
	#include "common/vertex.hlsl"
	#include "rv_lod_vertex.hlsl"
	PixelInput MainVs( VertexInput v )
	{
		PixelInput o = ProcessVertex( v );
		o.vLodInterval = RvLodInterval( v.nInstanceTransformID );
		o.vInstanceOriginWs = mul( GetTransformMatrix( v.nInstanceTransformID ), float4( 0, 0, 0, 1 ) );
		return FinalizeVertex( o );
	}
}
PS
{
	StaticCombo( S_TRANSLUCENT, F_TRANSLUCENT, Sys( ALL ) );
	StaticCombo( S_ALPHA_TEST, F_ALPHA_TEST, Sys( ALL ) );
	StaticCombo( S_COVERAGE, F_COVERAGE, Sys( ALL ) );
	#if S_COVERAGE
		RenderState( AlphaToCoverageEnable, true );
	#endif

	#if S_TRANSLUCENT
		RenderState( DepthWriteEnable, false );
	#endif
	#include "common/pixel.hlsl"
	#include "rv_airfield_lamp.hlsl"
	#include "rv_lod_pixel.hlsl"
	#include "rv_normal.hlsl"
	#include "rv_cutout.hlsl"
	// Glass is modelled with a face for each side, so blended surfaces keep the engine's back-face culling:
	// drawing both would lay a pane's dirt over its inward twin.
	#if S_ALPHA_TEST || S_COVERAGE
		RenderState( CullMode, NONE );
	#endif
	// Shadow passes drop the pixel shader of anything not marked as cut out.
	#if S_COVERAGE
		BoolAttribute( alphatest, true );
	#endif
	StaticCombo( S_SKIN, F_SKIN, Sys( ALL ) );
	CreateInputTexture2D( Subdermal, Srgb, 8, "", "", "Skin", Default4( 0, 0, 0, 0 ) );
	Texture2D g_tSubdermal < Channel( RGBA, Box( Subdermal ), Srgb ); OutputFormat( RGBA8888 ); SrgbRead( true ); >;
	SamplerState SurfaceSampler < Filter( ANISO ); AddressU( WRAP ); AddressV( WRAP ); >;
	CreateInputTexture2D( Base, Srgb, 8, "", "", "Surface", Default4( 1, 1, 1, 1 ) );
	Texture2D g_tBase < Channel( RGBA, Box( Base ), Srgb ); OutputFormat( RGBA8888 ); SrgbRead( true ); >;
	CreateInputTexture2D( Stage1, Linear, 8, "", "", "Surface", Default4( 1, 1, 1, 1 ) );
	Texture2D g_tStage1 < Channel( RGBA, Box( Stage1 ), Linear ); OutputFormat( RGBA8888 ); SrgbRead( false ); >;
	float4 g_vU1 < Default4( 1, 0, 0, 0 ); >;
	float3 g_vV1 < Default3( 0, 1, 0 ); >;
	CreateInputTexture2D( Stage2, Linear, 8, "", "", "Surface", Default4( 1, 1, 1, 1 ) );
	Texture2D g_tStage2 < Channel( RGBA, Box( Stage2 ), Linear ); OutputFormat( RGBA8888 ); SrgbRead( false ); >;
	float4 g_vU2 < Default4( 1, 0, 0, 0 ); >;
	float3 g_vV2 < Default3( 0, 1, 0 ); >;
	CreateInputTexture2D( Stage3, Srgb, 8, "", "", "Surface", Default4( 1, 1, 1, 1 ) );
	Texture2D g_tStage3 < Channel( RGBA, Box( Stage3 ), Srgb ); OutputFormat( RGBA8888 ); SrgbRead( true ); >;
	float4 g_vU3 < Default4( 1, 0, 0, 0 ); >;
	float3 g_vV3 < Default3( 0, 1, 0 ); >;
	CreateInputTexture2D( Stage4, Linear, 8, "", "", "Surface", Default4( 1, 1, 1, 1 ) );
	Texture2D g_tStage4 < Channel( RGBA, Box( Stage4 ), Linear ); OutputFormat( RGBA8888 ); SrgbRead( false ); >;
	float4 g_vU4 < Default4( 1, 0, 0, 0 ); >;
	float3 g_vV4 < Default3( 0, 1, 0 ); >;
	CreateInputTexture2D( Stage5, Linear, 8, "", "", "Surface", Default4( 1, 1, 1, 1 ) );
	Texture2D g_tStage5 < Channel( RGBA, Box( Stage5 ), Linear ); OutputFormat( RGBA8888 ); SrgbRead( false ); >;
	float4 g_vU5 < Default4( 1, 0, 0, 0 ); >;
	float3 g_vV5 < Default3( 0, 1, 0 ); >;
	float2 ProjectUV( float4 uv, float4 u, float3 v )
	{
		float3 st = float3( lerp( uv.xy, uv.zw, u.w ), 1 );
		return float2( dot( st, u.xyz ), dot( st, v ) );
	}
	float g_flRoughness < Default( 1 ); >;
	float g_flUseSpecularRed < Default( 0 ); >;
	float g_flPackedNormal < Default( 0 ); >;
	float3 g_vDiffuse < Default3( 1, 1, 1 ); >;
	float g_flDiffuseAlpha < Default( 1 ); Range( 0, 1 ); >;

	float3 g_vEmissive < Default3( 0, 0, 0 ); >;
	float3 g_vSkinWeights < Default3( 0.1, 0.4, 0.5 ); >;
	// For opaque surfaces, the depth prepass owns depth and LOD dither; shade only the winning pixel.
	#if !S_MODE_DEPTH && !S_TRANSLUCENT && !S_ALPHA_TEST && !S_COVERAGE
		RenderState( DepthFunc, EQUAL );
		RenderState( DepthWriteEnable, false );
		[earlydepthstencil]
	#endif
	float4 MainPs( PixelInput i ) : SV_Target0
	{
		Material m = Material::Init( i );
		float4 uv = i.vTextureCoords;
	#if !S_MODE_DEPTH || S_ALPHA_TEST || S_COVERAGE
		float4 baseTexel = g_tBase.Sample( SurfaceSampler, uv.xy );
	#endif
	#if S_COVERAGE
		m.Opacity = RvEdgeCoverage( baseTexel.a, 0.4 );
	#endif
	#if S_ALPHA_TEST
		m.Opacity = baseTexel.a;
	#elif S_TRANSLUCENT && !S_MODE_DEPTH
		// The material's diffuse alpha scales how much of the texture's coverage it keeps, as on RV glass.
		m.Opacity = baseTexel.a * g_flDiffuseAlpha;
	#endif
		float2 normalUV = ProjectUV( uv, g_vU1, g_vV1 );
		float4 packed = g_tStage1.Sample( SurfaceSampler, normalUV );
		m.Normal = RvWorldNormal( i.vNormalWs, i.vPositionWithOffsetWs, normalUV, packed, g_flPackedNormal );
		float3 spec = g_tStage5.Sample( SurfaceSampler, ProjectUV( uv, g_vU5, g_vV5 ) ).rgb;
		m.Roughness = clamp( lerp( 1, saturate( g_flRoughness / pow( max( spec.b, 0.001 ), 0.25 ) ), spec.g ), 0.04, 1.0 );
		m.Metalness = saturate( (spec.g - 0.35) * 1.15 ) * saturate( spec.b * 1.35 );
	#if S_MODE_DEPTH
	#if S_ALPHA_TEST
		AdjustAlphaToCoverage( m );
	#endif
		// The LOD dither discards single pixels, so it waits until every derivative is taken.
		RvClipLod( i.vPositionSs.xy, i.vLodInterval );
		float4 depthNormals = DepthNormals::Output( m.Normal, m.Roughness, m.Opacity );
	#if S_COVERAGE
		depthNormals.a = m.Opacity;
	#endif
		return depthNormals;
	#else
		float3 baseColor = baseTexel.rgb * g_vDiffuse;
		float4 macro = g_tStage3.Sample( SurfaceSampler, ProjectUV( uv, g_vU3, g_vV3 ) );
		baseColor = lerp( baseColor, macro.rgb, macro.a );
	#if S_SKIN
		float4 subdermal = g_tSubdermal.Sample( SurfaceSampler, ProjectUV( uv, g_vU2, g_vV2 ) );
		float3 skinColor = baseColor * (g_vSkinWeights.y + g_vSkinWeights.x * float3( 0.6, 0.8, 1.0 )) + g_vSkinWeights.z * subdermal.rgb;
		m.Albedo = lerp( baseColor, skinColor, subdermal.a );
		m.Transmission = g_vSkinWeights.z * subdermal.rgb * subdermal.a;
	#else
		float detail = g_tStage2.Sample( SurfaceSampler, ProjectUV( uv, g_vU2, g_vV2 ) ).r;
		m.Albedo = baseColor * (2*detail) * lerp( 1.0, spec.r, g_flUseSpecularRed );
		m.Emission = baseTexel.rgb * g_vEmissive * RvLampEmissionScale() + RvNightWindowGlow( i.vInstanceOriginWs, i.vPositionWithOffsetWs.xyz + g_vHighPrecisionLightingOffsetWs.xyz );
	#endif
		m.AmbientOcclusion = g_tStage4.Sample( SurfaceSampler, ProjectUV( uv, g_vU4, g_vV4 ) ).g;
		// The LOD dither discards single pixels, so it waits until every derivative is taken.
		// Opaque surfaces already resolved LOD dither in the depth prepass and use [earlydepthstencil].
	#if S_TRANSLUCENT || S_COVERAGE
		RvClipLod( i.vPositionSs.xy, i.vLodInterval );
	#endif
		float4 color = ShadingModelStandard::Shade( i, m );
		color.rgb = isfinite( color.rgb ) ? clamp( color.rgb, 0.0, 12.0 ) : 0.0;
	#if S_ALPHA_TEST
		// Shade resolves alpha to coverage from derivatives, as the depth pass does above.
		RvClipLod( i.vPositionSs.xy, i.vLodInterval );
	#endif
	#if S_COVERAGE
		color.a = m.Opacity;
	#endif
		return color;
	#endif
	}
}
