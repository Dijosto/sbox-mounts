HEADER
{
	Description = "Real Virtuality surface coverage";
}
FEATURES
{
	#include "common/features.hlsl"
	Feature( F_GRASS, 0..1, "Grass cards" );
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
	float flPlantHeight : TEXCOORD14;
	nointerpolation float flRangeCoverage : TEXCOORD13;
};
VS
{
	#include "common/vertex.hlsl"
	#include "rv_lod_vertex.hlsl"
	StaticCombo( S_GRASS, F_GRASS, Sys( ALL ) );
	float2 g_vGrassWind < Attribute( "RvGrassWind" ); Default2( 0, 0 ); >;
	float2 g_vGrassHeight < Attribute( "RvGrassHeight" ); Default2( 0, 1 ); >;
	PixelInput MainVs( VertexInput v )
	{
		PixelInput o = ProcessVertex( v );
		o.flPlantHeight = saturate( (v.vPositionOs.z - g_vGrassHeight.x) * g_vGrassHeight.y );
	#if S_GRASS
		o.vLodInterval = RvLodInterval( v.nInstanceTransformID, 0.25, o.flRangeCoverage );
		// Ground cover instances align local up with the supporting terrain triangle.
		float3x4 transform = GetTransformMatrix( v.nInstanceTransformID );
		float3 up = mul( transform, float4( 0, 0, 1, 0 ) );
		o.vNormalWs = normalize( up );
		float height = max( 0, v.vPositionOs.z + g_vGrassWind.y ) * length( up );
		float2 root = mul( transform, float4( 0, 0, 0, 1 ) ).xy;
		float phase = dot( root, g_vWindDirection.xy ) * g_vWindStrengthFreqMulHighStrength.y;
		float gust = 0.55 + 0.35 * sin( phase - 2 * g_flTime ) + 0.1 * sin( phase * 1.7 - 3 * g_flTime );
		// Overlapping cards can fill the same samples even as individual blades fade.
		// Lower the canopy toward the planting plane across the same distance band.
		o.vPositionWs -= normalize( up ) * height * (1 - o.flRangeCoverage);
		o.vPositionWs.xy += g_vWindDirection.xy * saturate( g_vWindStrengthFreqMulHighStrength.x ) * gust * height * g_vGrassWind.x * o.flRangeCoverage;
		o.vPositionPs = Position3WsToPs( o.vPositionWs );
	#else
		o.vLodInterval = RvLodInterval( v.nInstanceTransformID );
		o.flRangeCoverage = 1;
	#endif
		return FinalizeVertex( o );
	}
}
PS
{
	#include "common/pixel.hlsl"
	#include "rv_lod_pixel.hlsl"
	#include "rv_lighting.hlsl"
	#include "rv_cutout.hlsl"
	StaticCombo( S_GRASS, F_GRASS, Sys( ALL ) );
	RenderState( AlphaToCoverageEnable, true );
	// Shadow passes drop the pixel shader of anything not marked as cut out.
	BoolAttribute( alphatest, true );
	float3 g_vGrassDiffuse < Default3( 1, 1, 1 ); >;
	float3 g_vGrassAmbient < Default3( 1, 1, 1 ); >;
	float3 g_vGrassForcedDiffuse < Default3( 0, 0, 0 ); >;
	SamplerState SurfaceSampler < Filter( ANISO ); AddressU( WRAP ); AddressV( WRAP ); >;
	RenderState( CullMode, NONE );
	#if S_GRASS
		float4 g_vGrassGrid < Attribute( "RvGrassGrid" ); Default4( 0, 0, 0, 0 ); >;
		float3 g_vGrassOrigin < Attribute( "RvGrassOrigin" ); >;
		Texture2D g_tGrassCells < Attribute( "RvGrassCells" ); SrgbRead( false ); >;
		Texture2D g_tGrassPalette < Attribute( "RvGrassPalette" ); SrgbRead( false ); >;
		Texture2D g_tGrassProjection < Attribute( "RvGrassProjection" ); SrgbRead( false ); >;
		Texture2DArray g_tGrassSatellite < Attribute( "RvGrassSatellite" ); SrgbRead( true ); >;
		SamplerState GrassTileSampler < Filter( BILINEAR ); AddressU( CLAMP ); AddressV( CLAMP ); >;
		float g_flGrassGroundHue < Attribute( "RvGrassGroundHue" ); Default( 0 ); >;
		float g_flGrassGroundTintStrength < Attribute( "RvGrassGroundTintStrength" ); Default( 1 ); >;
		// The mean luminance of the grass texture. When set, the grass is scaled so its average matches the field.
		float g_flGrassMeanLuma < Default( 0 ); >;
		float3 GroundTint( float3 albedo, float2 positionWs )
		{
			if ( g_vGrassGrid.x <= 0 ) return albedo;
			float2 local = (positionWs - g_vGrassOrigin.xy) * 0.0254;
			float2 metres = float2( g_vGrassGrid.x - local.y, local.x ) - 0.5 * g_vGrassGrid.y;
			int2 cell = clamp( (int2)floor( metres * g_vGrassGrid.z / g_vGrassGrid.x ), 0, (int)g_vGrassGrid.z - 1 );
			uint4 id = round( g_tGrassCells.Load( int3( cell, 0 ) ) * 255 );
			int palette = id.x + 256 * id.y;
			float4 projection = g_tGrassProjection.Load( int3( palette, 0, 0 ) );
			int slice = (int)(id.z + 256 * (id.w & 15)) - 1;
			[branch] if ( slice < 0 )
			{
				uint2 pages = round( g_tGrassPalette.Load( int3( palette, 2, 0 ) ).rg * 255 );
				slice = pages.x + 256 * pages.y;
			}
			float2 uv = metres * projection.xy + projection.zw;
			float3 ground = g_tGrassSatellite.SampleLevel( GrassTileSampler, float3( uv, slice ), 1 ).rgb;
			// Blend colour in log space to retain the grass atlas's blade markings.
			float3 tint = sqrt( albedo * ground );
			float3 luma = float3( 0.2126, 0.7152, 0.0722 );
			float3 field = ground * dot( albedo, luma ) / max( dot( ground, luma ), 0.001 );
			if ( g_flGrassMeanLuma > 0 )
				field = ground * min( dot( albedo, luma ) / g_flGrassMeanLuma, 3 );
			return lerp( albedo, lerp( tint, field, g_flGrassGroundHue ), g_flGrassGroundTintStrength );
		}
	#endif
	CreateInputTexture2D( Surface, Srgb, 8, "", "", "Model", Default4( 1, 1, 1, 1 ) );
	Texture2D g_tSurface < Channel( RGBA, Box( Surface ), Srgb ); OutputFormat( DXT5 ); SrgbRead( true ); >;
	float3 g_vEmissive < Default3( 0, 0, 0 ); >;
	float4 MainPs( PixelInput i ) : SV_Target0
	{
	#if S_GRASS
		// Preserve the thin blades in the authored atlas while the card still spans several pixels.
		float4 texel = g_tSurface.SampleBias( SurfaceSampler, i.vTextureCoords.xy, -1 );
	#else
		float4 texel = g_tSurface.Sample( SurfaceSampler, i.vTextureCoords.xy );
	#endif
		Material m = Material::Init( i.vPositionWithOffsetWs, i.vPositionSs );
		m.Opacity = RvEdgeCoverage( texel.a, S_GRASS ? 0.16 : 0.4 );
		RvClipLod( i.vPositionSs.xy, i.vLodInterval );
	#if S_GRASS
		// Grass sinks into the terrain over the outer range band (in VS); discard once fully sunk.
		clip( i.flRangeCoverage - 0.001 );
	#endif
		m.Normal = dot( i.vNormalWs, i.vNormalWs ) > 1e-10 ? normalize( i.vNormalWs ) : float3( 0, 0, 1 );
		m.GeometricNormal = m.Normal;
	#if !S_GRASS
		if ( dot( m.Normal, g_vCameraPositionWs - m.WorldPosition ) < 0 )
		{
			m.Normal = -m.Normal;
			m.GeometricNormal = -m.GeometricNormal;
		}
	#endif
		m.Roughness = S_GRASS ? 1.0 : 0.85;
	#if S_MODE_DEPTH
		float4 depthNormals = DepthNormals::Output( m.Normal, m.Roughness, m.Opacity );
		depthNormals.a = m.Opacity;
		return depthNormals;
	#else
		m.Albedo = texel.rgb;
	#if S_GRASS
		m.Albedo = GroundTint( m.Albedo, m.WorldPosition.xy );
		CombinerInput surface = ShadingModelStandard::MaterialToCombinerInput( m );
		LightingTerms_t light = InitLightingTerms();
		ComputeDirectLighting( light, surface );
		CalculateIndirectLighting( light, surface );
		// Skip screen-space AO on foliage cards; thin depth discontinuities cause heavy SSAO shimmer.
		float tipMask = smoothstep( 0.0, 0.75, saturate( i.flPlantHeight ) );
		float rootAo = lerp( 0.50, 1.0, tipMask );
		float3 direct = g_vGrassDiffuse * light.vDiffuse.rgb * lerp( 0.65, 1.0, tipMask );
		float3 indirect = g_vGrassAmbient * light.vIndirectDiffuse.rgb * rootAo;
		// Gate Arma's forced diffuse / foliage translucency by real sun shadow visibility and 1/PI
		// so grass on shaded hillsides matches the terrain instead of glowing flatly in shadow.
		float3 forced = 0;
		if ( g_DirectionalLightEnabled )
		{
			float visibility = g_DirectionalLightCascadeCount > 0
				? DirectionalLightShadow::GetVisibilityWithOffset( m.WorldPositionWithOffset, m.GeometricNormal, m.ScreenPosition ) : 1.0;
			float3 viewDir = normalize( g_vCameraPositionWs - m.WorldPosition );
			float backScatter = pow( saturate( dot( viewDir, g_DirectionalLightDirection.xyz ) ), 3.0 );
			float transWeight = (0.35 + 0.65 * backScatter) * lerp( 0.25, 1.0, tipMask );
			forced = g_vGrassForcedDiffuse * g_DirectionalLightColor.rgb * (0.3183099 * visibility * transWeight);
		}
		float3 color = m.Albedo * ( direct + indirect + forced + g_vEmissive );
		if ( g_bWireframeMode ) return g_vWireframeColor;
		if ( ToolsVis::WantsToolsVis() )
		{
			float4 debugColor = float4( color, m.Opacity );
			return ShadingModelStandard::DoToolsVis( debugColor, m, light );
		}
		if ( g_bFogEnabled ) color = Fog::Apply( m.WorldPosition, m.ScreenPosition.xy, color );
		color = isfinite( color ) ? clamp( color, 0.0, 12.0 ) : 0.0;
		return float4( color, m.Opacity );
	#else
		return ShadeRvSurface( m, 1, 1, 1, false );
	#endif
	#endif
	}
}
