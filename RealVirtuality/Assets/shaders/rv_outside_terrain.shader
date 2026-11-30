HEADER
{
	Description = "Real Virtuality infinite procedural OutsideTerrain border skirt";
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
};
VS
{
	#include "common/vertex.hlsl"
	PixelInput MainVs( VertexInput v )
	{
		PixelInput o = ProcessVertex( v );
		return FinalizeVertex( o );
	}
}
PS
{
	#include "common/pixel.hlsl"
	#include "rv_normal.hlsl"

	SamplerState SurfaceSampler < Filter( ANISO ); AddressU( WRAP ); AddressV( WRAP ); >;

	CreateInputTexture2D( Satellite, Srgb, 8, "", "", "OutsideTerrain", Default4( 0.28, 0.32, 0.22, 1 ) );
	Texture2D g_tSatellite < Channel( RGBA, Box( Satellite ), Srgb ); OutputFormat( DXT1 ); SrgbRead( true ); >;

	CreateInputTexture2D( MidDetail, Linear, 8, "", "", "OutsideTerrain", Default4( 0.5, 0.5, 0.5, 1 ) );
	Texture2D g_tMidDetail < Channel( RGB, Box( MidDetail ), Linear ); OutputFormat( DXT1 ); SrgbRead( false ); >;

	CreateInputTexture2D( Detail, Srgb, 8, "", "", "OutsideTerrain", Default4( 0.28, 0.32, 0.22, 1 ) );
	Texture2D g_tDetail < Channel( RGBA, Box( Detail ), Srgb ); OutputFormat( DXT1 ); SrgbRead( true ); >;

	CreateInputTexture2D( DetailNormal, Linear, 8, "", "", "OutsideTerrain", Default4( 0.5, 0.5, 1, 1 ) );
	Texture2D g_tDetailNormal < Channel( RGBA, Box( DetailNormal ), Linear ); OutputFormat( DXT5 ); SrgbRead( false ); >;

	float3 g_vFallbackColor < Default3( 0.24, 0.28, 0.20 ); >;
	float g_flHasSatellite < Default( 0 ); >;
	float g_flHasDetail < Default( 0 ); >;
	float g_flHasDetailNormal < Default( 0 ); >;
	float g_flDetailNormalInvertedRed < Default( 0 ); >;
	float g_flHasMidDetail < Default( 0 ); >;
	float2 g_vDetailRange < Default2( 40, 160 ); >;
	float g_flSatelliteTileMetres < Default( 1024 ); >;
	float g_flDetailTileMetres < Default( 12 ); >;
	float g_flMidDetailTileMetres < Default( 40 ); >;

	#if !S_MODE_DEPTH
		RenderState( DepthFunc, EQUAL );
		RenderState( DepthWriteEnable, false );
		[earlydepthstencil]
	#endif
	float4 MainPs( PixelInput i ) : SV_Target0
	{
		Material m = Material::Init( i.vPositionWithOffsetWs, i.vPositionSs );
		float3 geomNormal = dot( i.vNormalWs, i.vNormalWs ) > 1e-10 ? normalize( i.vNormalWs ) : float3( 0, 0, 1 );
		m.GeometricNormal = geomNormal;
		m.Normal = geomNormal;
		m.Roughness = 0.95;

		float2 worldMetres = m.WorldPosition.xy * 0.0254;
		float distMetres = length( g_vCameraPositionWs - m.WorldPosition ) * 0.0254;
		float nearWeight = g_flHasDetail > 0.5 ? 1.0 - smoothstep( g_vDetailRange.x, g_vDetailRange.y, distMetres ) : 0.0;

		float2 detailUv = worldMetres / max( g_flDetailTileMetres, 0.5 );
		[branch] if ( nearWeight > 0.001 && g_flHasDetailNormal > 0.5 )
		{
			float4 packed = g_tDetailNormal.Sample( SurfaceSampler, detailUv );
			float3 detailN = RvWorldNormal( geomNormal, i.vPositionWithOffsetWs, detailUv, packed, g_flDetailNormalInvertedRed );
			m.Normal = normalize( lerp( geomNormal, detailN, nearWeight ) );
		}

	#if S_MODE_DEPTH
		return DepthNormals::Output( m.Normal, m.Roughness, 1.0 );
	#else
		float3 albedo = g_vFallbackColor;
		[branch] if ( g_flHasSatellite > 0.5 )
		{
			// Blend two rotated satellite tiles so large-scale procedural hills never show a repeating grid.
			float invTile = 1.0 / max( g_flSatelliteTileMetres, 16.0 );
			float2 satUv0 = worldMetres * invTile;
			float2 satUv1 = float2( 0.80 * worldMetres.x - 0.60 * worldMetres.y, 0.60 * worldMetres.x + 0.80 * worldMetres.y ) * (invTile * 0.73) + float2( 0.37, 0.61 );
			float3 s0 = g_tSatellite.Sample( SurfaceSampler, satUv0 ).rgb;
			float3 s1 = g_tSatellite.Sample( SurfaceSampler, satUv1 ).rgb;
			albedo = lerp( s0, s1, 0.35 );
		}

		[branch] if ( g_flHasMidDetail > 0.5 )
		{
			float3 mid = g_tMidDetail.Sample( SurfaceSampler, worldMetres / max( g_flMidDetailTileMetres, 4.0 ) ).rgb;
			albedo *= pow( max( mid / 0.5, 0.01 ), 1.6 );
		}

		[branch] if ( nearWeight > 0.001 )
		{
			float3 detail = g_tDetail.Sample( SurfaceSampler, detailUv ).rgb;
			float3 luma = float3( 0.2126, 0.7152, 0.0722 );
			float detailLuma = dot( detail, luma );
			float satLuma = max( dot( albedo, luma ), 0.001 );
			float3 tinted = lerp( detail, albedo * (detailLuma / satLuma), 0.45 );
			albedo = lerp( albedo, tinted, nearWeight );
		}

		m.Albedo = albedo;
		return ShadingModelStandard::Shade( i, m );
	#endif
	}
}
