HEADER
{
	Description = "Real Virtuality basic model surfaces";
}
FEATURES
{
	#include "common/features.hlsl"
	Feature( F_TRANSLUCENT, 0..1, "Alpha blended surface" );
	Feature( F_ALPHA_TEST, 0..1, "Cutout surface" );
	Feature( F_GLASS, 0..1, "Static environment glass" );
	FeatureRule( Requires1( F_GLASS, F_TRANSLUCENT ), "Glass uses alpha blending" );
	FeatureRule( Allow1( F_TRANSLUCENT, F_ALPHA_TEST ), "Choose one opacity mode" );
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
	StaticCombo( S_GLASS, F_GLASS, Sys( ALL ) );

	#if S_TRANSLUCENT
		RenderState( DepthWriteEnable, false );
	#endif
	#include "common/pixel.hlsl"
	#include "rv_lod_pixel.hlsl"
	#include "rv_lighting.hlsl"
	#include "rv_airfield_lamp.hlsl"
	#if S_TRANSLUCENT || S_ALPHA_TEST
		RenderState( CullMode, NONE );
	#endif
	SamplerState SurfaceSampler < Filter( ANISO ); AddressU( WRAP ); AddressV( WRAP ); >;
	CreateInputTexture2D( Base, Srgb, 8, "", "", "Surface", Default4( 1, 1, 1, 1 ) );
	Texture2D g_tBase < Channel( RGBA, Box( Base ), Srgb ); OutputFormat( RGBA8888 ); SrgbRead( true ); >;
	float3 g_vSpecularStrength < Default3( 1, 1, 1 ); >;
	float g_flSurfaceRoughness < Default( 1 ); >;
	float3 g_vDiffuse < Default3( 1, 1, 1 ); >;
	float3 g_vAmbient < Default3( 1, 1, 1 ); >;
	float3 g_vForcedDiffuse < Default3( 0, 0, 0 ); >;
	float3 g_vEmissive < Default3( 0, 0, 0 ); >;
	CreateInputTexture2D( GlassEnvironment, Srgb, 8, "", "", "Glass", Default4( 0, 0, 0, 1 ) );
	Texture2D g_tGlassEnvironment < Channel( RGBA, Box( GlassEnvironment ), Srgb ); OutputFormat( RGBA8888 ); SrgbRead( true ); >;
	CreateInputTexture2D( GlassFresnel, Linear, 8, "", "", "Glass", Default4( 1, 1, 1, 1 ) );
	Texture2D g_tGlassFresnel < Channel( RGBA, Box( GlassFresnel ), Linear ); OutputFormat( RGBA8888 ); SrgbRead( false ); >;
	SamplerState GlassSampler < Filter( ANISO ); AddressU( CLAMP ); AddressV( CLAMP ); >;
	float g_flGlassIor < Default( 1.7 ); >;
	float g_flGlassDiffuseAlpha < Default( 1 ); >;
	float g_flConstantFresnel < Default( 0 ); >;
	// For opaque surfaces, the depth prepass owns depth and LOD dither; shade only the winning pixel.
	#if !S_MODE_DEPTH && !S_TRANSLUCENT && !S_ALPHA_TEST
		RenderState( DepthFunc, EQUAL );
		RenderState( DepthWriteEnable, false );
		[earlydepthstencil]
	#endif
	float4 MainPs( PixelInput i ) : SV_Target0
	{
		Material m = Material::Init( i.vPositionWithOffsetWs, i.vPositionSs );
		m.GeometricNormal = dot( i.vNormalWs, i.vNormalWs ) > 1e-10 ? normalize( i.vNormalWs ) : float3( 0, 0, 1 );
		m.Normal = m.GeometricNormal;
		m.Roughness = clamp( g_flSurfaceRoughness, 0.04, 1.0 );
		float4 baseColor = g_tBase.Sample( SurfaceSampler, i.vTextureCoords.xy );
	#if S_ALPHA_TEST || S_TRANSLUCENT
		m.Opacity = baseColor.a;
	#endif
	#if S_ALPHA_TEST
		AdjustAlphaToCoverage( m );
	#endif
	// The LOD dither discards single pixels, so it waits until every derivative is taken.
	// Opaque forward surfaces already resolved LOD dither in the depth prepass and use [earlydepthstencil].
	#if S_MODE_DEPTH || S_ALPHA_TEST || (S_TRANSLUCENT && !S_GLASS)
		RvClipLod( i.vPositionSs.xy, i.vLodInterval );
	#endif
	#if S_MODE_DEPTH
		return DepthNormals::Output( m.Normal, m.Roughness, m.Opacity );
	#else
		m.Albedo = baseColor.rgb;
		float3 forced = g_DirectionalLightEnabled ? g_vForcedDiffuse * g_DirectionalLightColor.rgb : 0;
		float3 windowGlow = RvNightWindowGlow( i.vInstanceOriginWs, m.WorldPosition );
		m.Emission = baseColor.rgb * ( g_vEmissive * RvLampEmissionScale() + forced ) + windowGlow;
	#if S_GLASS
		float3 view = normalize( g_vCameraPositionWs - m.WorldPosition );
		float cosine = saturate( abs( dot( view, m.Normal ) ) );
		float ior = g_flGlassIor;
		float transmitted = sqrt( saturate( 1 - (1 - cosine*cosine) / (ior*ior) ) );
		float2 numerator = float2( cosine - ior*transmitted, ior*cosine - transmitted );
		float2 denominator = float2( cosine + ior*transmitted, ior*cosine + transmitted );
		float2 ratio = numerator / max( denominator, 0.00001 );
		float reflection = lerp( dot( ratio, ratio ) * 0.5, g_tGlassFresnel.Sample( GlassSampler, 0.5.xx ).a, g_flConstantFresnel );
		float3 ray = reflect( -view, m.Normal );
		float2 envUV = 0.5 + float2( ray.x, -ray.y ) * (0.5 * rsqrt( 1 + abs( ray.z ) ));
		float3 environment = g_tGlassEnvironment.Sample( GlassSampler, envUV ).rgb * lerp( 1.0.xxx, baseColor.rgb, baseColor.a );
		clip( baseColor.a - 0.5 / 255.0 );
		RvClipLod( i.vPositionSs.xy, i.vLodInterval );
		if ( g_bFogEnabled ) environment = Fog::Apply( m.WorldPosition, m.ScreenPosition.xy, environment );
		float4 surface = ShadeRvSurface( m, g_vDiffuse, g_vAmbient );
		if ( DepthNormals::WantsDepthNormals() || g_bWireframeMode || ToolsVis::WantsToolsVis() ) return surface;
		float diffuseWeight = (1 - reflection) * saturate( g_flGlassDiffuseAlpha * baseColor.a ) * 0.38;
		float glassRefl = reflection * 0.45;
		float opacity = max( saturate( glassRefl + diffuseWeight ), windowGlow.r > 0.01 ? 0.55 : 0.0 );
		return float4( (surface.rgb * diffuseWeight + environment * glassRefl) / max( opacity, 0.00001 ) + windowGlow * 0.65, opacity );
	#else
		return ShadeRvSurface( m, g_vDiffuse, g_vAmbient, g_vSpecularStrength );
	#endif
	#endif
	}
}
