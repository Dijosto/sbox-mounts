HEADER
{
	Description = "Real Virtuality layered model surfaces";
}
FEATURES
{
	#include "common/features.hlsl"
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
};
VS
{
	#include "common/vertex.hlsl"
	#include "rv_lod_vertex.hlsl"
	PixelInput MainVs( VertexInput v )
	{
		PixelInput o = ProcessVertex( v );
		o.vLodInterval = RvLodInterval( v.nInstanceTransformID );
		return FinalizeVertex( o );
	}
}
PS
{
	#include "common/pixel.hlsl"
	#include "rv_lod_pixel.hlsl"
	#include "rv_normal.hlsl"
	SamplerState SurfaceSampler < Filter( ANISO ); AddressU( WRAP ); AddressV( WRAP ); >;
	CreateInputTexture2D( Layer0, Srgb, 8, "", "", "Layers", Default4( 1, 1, 1, 1 ) );
	Texture2D g_tLayer0 < Channel( RGBA, Box( Layer0 ), Srgb ); OutputFormat( RGBA8888 ); SrgbRead( true ); >;
	float3 g_vMean0 < Default3( 0.2, 0.2, 0.2 ); >;
	float4 g_vU0 < Default4( 1, 0, 0, 0 ); >;
	float3 g_vV0 < Default3( 0, 1, 0 ); >;

	CreateInputTexture2D( Layer1, Srgb, 8, "", "", "Layers", Default4( 1, 1, 1, 1 ) );
	Texture2D g_tLayer1 < Channel( RGBA, Box( Layer1 ), Srgb ); OutputFormat( RGBA8888 ); SrgbRead( true ); >;
	float3 g_vMean1 < Default3( 0.2, 0.2, 0.2 ); >;
	float4 g_vU1 < Default4( 1, 0, 0, 0 ); >;
	float3 g_vV1 < Default3( 0, 1, 0 ); >;

	CreateInputTexture2D( Layer2, Srgb, 8, "", "", "Layers", Default4( 1, 1, 1, 1 ) );
	Texture2D g_tLayer2 < Channel( RGBA, Box( Layer2 ), Srgb ); OutputFormat( RGBA8888 ); SrgbRead( true ); >;
	float3 g_vMean2 < Default3( 0.2, 0.2, 0.2 ); >;
	float4 g_vU2 < Default4( 1, 0, 0, 0 ); >;
	float3 g_vV2 < Default3( 0, 1, 0 ); >;

	CreateInputTexture2D( Layer3, Srgb, 8, "", "", "Layers", Default4( 1, 1, 1, 1 ) );
	Texture2D g_tLayer3 < Channel( RGBA, Box( Layer3 ), Srgb ); OutputFormat( RGBA8888 ); SrgbRead( true ); >;
	float3 g_vMean3 < Default3( 0.2, 0.2, 0.2 ); >;
	float4 g_vU3 < Default4( 1, 0, 0, 0 ); >;
	float3 g_vV3 < Default3( 0, 1, 0 ); >;

	CreateInputTexture2D( Layer4, Linear, 8, "", "", "Layers", Default4( 1, 1, 1, 1 ) );
	Texture2D g_tLayer4 < Channel( RGBA, Box( Layer4 ), Linear ); OutputFormat( RGBA8888 ); SrgbRead( false ); >;
	float4 g_vU4 < Default4( 1, 0, 0, 0 ); >;
	float3 g_vV4 < Default3( 0, 1, 0 ); >;
	CreateInputTexture2D( Macro, Srgb, 8, "", "", "Layers", Default4( 0, 0, 0, 0 ) );
	Texture2D g_tMacro < Channel( RGBA, Box( Macro ), Srgb ); OutputFormat( RGBA8888 ); SrgbRead( true ); >;
	float4 g_vMacroU < Default4( 1, 0, 0, 0 ); >;
	float3 g_vMacroV < Default3( 0, 1, 0 ); >;
	CreateInputTexture2D( Occlusion, Linear, 8, "", "", "Layers", Default4( 1, 1, 1, 1 ) );
	Texture2D g_tOcclusion < Channel( RGBA, Box( Occlusion ), Linear ); OutputFormat( RGBA8888 ); SrgbRead( false ); >;
	float4 g_vOcclusionU < Default4( 1, 0, 0, 0 ); >;
	float3 g_vOcclusionV < Default3( 0, 1, 0 ); >;
	CreateInputTexture2D( Detail0, Linear, 8, "", "", "Detail", Default4( 0.5, 0, 0, 1 ) );
	Texture2D g_tDetail0 < Channel( RGBA, Box( Detail0 ), Linear ); OutputFormat( RGBA8888 ); SrgbRead( false ); >;
	float4 g_vDetailU0 < Default4( 1, 0, 0, 0 ); >;
	float3 g_vDetailV0 < Default3( 0, 1, 0 ); >;
	CreateInputTexture2D( Detail1, Linear, 8, "", "", "Detail", Default4( 0.5, 0, 0, 1 ) );
	Texture2D g_tDetail1 < Channel( RGBA, Box( Detail1 ), Linear ); OutputFormat( RGBA8888 ); SrgbRead( false ); >;
	float4 g_vDetailU1 < Default4( 1, 0, 0, 0 ); >;
	float3 g_vDetailV1 < Default3( 0, 1, 0 ); >;
	CreateInputTexture2D( Detail2, Linear, 8, "", "", "Detail", Default4( 0.5, 0, 0, 1 ) );
	Texture2D g_tDetail2 < Channel( RGBA, Box( Detail2 ), Linear ); OutputFormat( RGBA8888 ); SrgbRead( false ); >;
	float4 g_vDetailU2 < Default4( 1, 0, 0, 0 ); >;
	float3 g_vDetailV2 < Default3( 0, 1, 0 ); >;
	CreateInputTexture2D( Detail3, Linear, 8, "", "", "Detail", Default4( 0.5, 0, 0, 1 ) );
	Texture2D g_tDetail3 < Channel( RGBA, Box( Detail3 ), Linear ); OutputFormat( RGBA8888 ); SrgbRead( false ); >;
	float4 g_vDetailU3 < Default4( 1, 0, 0, 0 ); >;
	float3 g_vDetailV3 < Default3( 0, 1, 0 ); >;
	CreateInputTexture2D( Normal0, Linear, 8, "", "", "Normals", Default4( 0.5, 0.5, 1, 1 ) );
	Texture2D g_tNormal0 < Channel( RGBA, Box( Normal0 ), Linear ); OutputFormat( RGBA8888 ); SrgbRead( false ); >;
	float4 g_vNormalU0 < Default4( 1, 0, 0, 0 ); >;
	float3 g_vNormalV0 < Default3( 0, 1, 0 ); >;
	CreateInputTexture2D( Normal1, Linear, 8, "", "", "Normals", Default4( 0.5, 0.5, 1, 1 ) );
	Texture2D g_tNormal1 < Channel( RGBA, Box( Normal1 ), Linear ); OutputFormat( RGBA8888 ); SrgbRead( false ); >;
	float4 g_vNormalU1 < Default4( 1, 0, 0, 0 ); >;
	float3 g_vNormalV1 < Default3( 0, 1, 0 ); >;
	CreateInputTexture2D( Normal2, Linear, 8, "", "", "Normals", Default4( 0.5, 0.5, 1, 1 ) );
	Texture2D g_tNormal2 < Channel( RGBA, Box( Normal2 ), Linear ); OutputFormat( RGBA8888 ); SrgbRead( false ); >;
	float4 g_vNormalU2 < Default4( 1, 0, 0, 0 ); >;
	float3 g_vNormalV2 < Default3( 0, 1, 0 ); >;
	CreateInputTexture2D( Normal3, Linear, 8, "", "", "Normals", Default4( 0.5, 0.5, 1, 1 ) );
	Texture2D g_tNormal3 < Channel( RGBA, Box( Normal3 ), Linear ); OutputFormat( RGBA8888 ); SrgbRead( false ); >;
	float4 g_vNormalU3 < Default4( 1, 0, 0, 0 ); >;
	float3 g_vNormalV3 < Default3( 0, 1, 0 ); >;
	float4 g_vPackedNormals < Default4( 0, 0, 0, 0 ); >;
	float2 ProjectUV( float4 uv, float4 u, float3 v )
	{
		float3 st = float3( lerp( uv.xy, uv.zw, u.w ), 1 );
		return float2( dot( st, u.xyz ), dot( st, v ) );
	}
	// Evaluate derivatives across the full quad before individual layers diverge.
	void AddLayer( float weight, float3 normalWs, float3 dpdx, float3 dpdy, float packedNormal,
		Texture2D normals, float2 normalUV, Texture2D details, float2 detailUV, Texture2D colors, float2 colorUV,
		inout float3 normal, inout float3 detail, inout float3 color )
	{
		float2 nx = ddx( normalUV ), ny = ddy( normalUV );
		float2 dx = ddx( detailUV ), dy = ddy( detailUV );
	#if !S_MODE_DEPTH
		float2 cx = ddx( colorUV ), cy = ddy( colorUV );
	#endif
		[branch] if ( weight > 0.004 )
		{
			float4 packed = normals.SampleGrad( SurfaceSampler, normalUV, nx, ny );
			normal += weight * RvWorldNormalGrad( normalWs, dpdx, dpdy, nx, ny, packed, packedNormal );
			detail += weight * details.SampleGrad( SurfaceSampler, detailUV, dx, dy ).rgb;
		#if !S_MODE_DEPTH
			color += weight * colors.SampleGrad( SurfaceSampler, colorUV, cx, cy ).rgb;
		#endif
		}
	}
	float g_flPaintGloss < Default( 0 ); >;
	float g_flPaintRoughness < Default( 1 ); >;
	float g_flSurfaceRoughness < Default( 0.9 ); >;
	float3 g_vEmissive < Default3( 0, 0, 0 ); >;
	// The depth prepass owns depth and LOD dither; shade only the winning pixel.
	#if !S_MODE_DEPTH
		RenderState( DepthFunc, EQUAL );
		RenderState( DepthWriteEnable, false );
		[earlydepthstencil]
	#endif
	float4 MainPs( PixelInput i ) : SV_Target0
	{
		Material m = Material::Init( i );
		float2 uv = ProjectUV( i.vTextureCoords, g_vU4, g_vV4 );
		float3 mask = g_tLayer4.Sample( SurfaceSampler, uv ).rgb;
		float4 w = float4( (1-mask.r)*(1-mask.g)*(1-mask.b), mask.r*(1-mask.g)*(1-mask.b),
			mask.g*(1-mask.b), mask.b );
		float3 normal = 0, detail = 0, color = 0;
		float3 dpdx = ddx( i.vPositionWithOffsetWs ), dpdy = ddy( i.vPositionWithOffsetWs );
		AddLayer( w.x, i.vNormalWs, dpdx, dpdy, g_vPackedNormals.x,
			g_tNormal0, ProjectUV( i.vTextureCoords, g_vNormalU0, g_vNormalV0 ), g_tDetail0, ProjectUV( i.vTextureCoords, g_vDetailU0, g_vDetailV0 ),
			g_tLayer0, ProjectUV( i.vTextureCoords, g_vU0, g_vV0 ), normal, detail, color );
		AddLayer( w.y, i.vNormalWs, dpdx, dpdy, g_vPackedNormals.y,
			g_tNormal1, ProjectUV( i.vTextureCoords, g_vNormalU1, g_vNormalV1 ), g_tDetail1, ProjectUV( i.vTextureCoords, g_vDetailU1, g_vDetailV1 ),
			g_tLayer1, ProjectUV( i.vTextureCoords, g_vU1, g_vV1 ), normal, detail, color );
		AddLayer( w.z, i.vNormalWs, dpdx, dpdy, g_vPackedNormals.z,
			g_tNormal2, ProjectUV( i.vTextureCoords, g_vNormalU2, g_vNormalV2 ), g_tDetail2, ProjectUV( i.vTextureCoords, g_vDetailU2, g_vDetailV2 ),
			g_tLayer2, ProjectUV( i.vTextureCoords, g_vU2, g_vV2 ), normal, detail, color );
		AddLayer( w.w, i.vNormalWs, dpdx, dpdy, g_vPackedNormals.w,
			g_tNormal3, ProjectUV( i.vTextureCoords, g_vNormalU3, g_vNormalV3 ), g_tDetail3, ProjectUV( i.vTextureCoords, g_vDetailU3, g_vDetailV3 ),
			g_tLayer3, ProjectUV( i.vTextureCoords, g_vU3, g_vV3 ), normal, detail, color );
		m.Normal = dot( normal, normal ) > 1e-10 ? normalize( normal ) : float3( 0, 0, 1 );
		m.Roughness = clamp( lerp( 1, saturate( g_flSurfaceRoughness / pow( max( detail.b, 0.001 ), 0.25 ) ), saturate( detail.g ) ), 0.04, 1.0 );
		// The paint film also covers tinted layers whose detail texture has no specular channel.
		m.Roughness = min( m.Roughness, lerp( 1.0, g_flPaintRoughness, sqrt( saturate( g_flPaintGloss ) ) ) );
		m.Metalness = saturate( (detail.g - 0.35) * 1.15 ) * saturate( detail.b * 1.35 );
	#if S_MODE_DEPTH
		// The LOD dither discards single pixels, so it waits until every derivative is taken.
		RvClipLod( i.vPositionSs.xy, i.vLodInterval );
		return DepthNormals::Output( m.Normal, m.Roughness, 1 );
	#else
		m.Albedo = color;
		float4 macro = g_tMacro.Sample( SurfaceSampler, ProjectUV( i.vTextureCoords, g_vMacroU, g_vMacroV ) );
		// RV macro colour shifts the local average while preserving the diffuse texture detail.
		float3 mean = w.x*g_vMean0 + w.y*g_vMean1 + w.z*g_vMean2 + w.w*g_vMean3;
		float3 gain = clamp( macro.rgb / max( mean, 0.001 ), 0, 2 );
		m.Albedo *= lerp( 1.0.xxx, gain, macro.a );
		float nearDetail = 1 - smoothstep( 30, 60, distance( i.vPositionWithOffsetWs, g_vCameraPositionWs - g_vHighPrecisionLightingOffsetWs.xyz ) * 0.0254 );
		m.Albedo *= lerp( 1, 2 * detail.r, nearDetail );
		m.Emission = m.Albedo * g_vEmissive;
		m.AmbientOcclusion = g_tOcclusion.Sample( SurfaceSampler, ProjectUV( i.vTextureCoords, g_vOcclusionU, g_vOcclusionV ) ).g;
		return ShadingModelStandard::Shade( i, m );
	#endif
	}
}
