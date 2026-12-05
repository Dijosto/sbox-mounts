import sbox.surface.v1;
#include "cubemap_fog.slangh"

static float clearGlassFraction;

[VertexLayout( VertexLayout.Common ), Translucent, NoDepthWrite, ShaderFlag( "translucent" ),
	Blend( BlendMode.Premultiplied ), ShaderFlagOf( "DoNotCastShadows", "DoNotCastShadows" )]
public struct GlassPanel : ISurface
{
	[Srgb] Texture2D GlassDust;
	[Srgb] Texture2D GlassTintColor;
	Texture2D Normal;

	[Feature, TwoSided] bool RenderBackfaces;
	[Feature] bool DontFlipBackfaceNormals;
	[Feature] bool DoNotCastShadows;
	float2 TexCoordScale = 1;
	float2 TexCoordOffset;
	float2 TranslucencyRemap = float2( 0, 1 );
	float ModelTintAmount = 1;

	bool FogEnabled = true;

	public float4 Composite( float4 shaded, SurfaceOutput o, SurfaceInput i )
	{
		if ( !FogEnabled || !UsesMapCubemapFog() ) return shaded;

		float transmission;
		shaded = ApplyMapCubemapFog( shaded, i, false, clearGlassFraction, transmission );
		// Fog also attenuates the light transmitted from behind the pane.
		shaded.a = 1 - ( 1 - shaded.a ) * transmission;
		return shaded;
	}

	public void Evaluate( SurfaceInput i, inout SurfaceOutput o )
	{
		o.Fog = FogEnabled && !UsesMapCubemapFog();
		float2 uv = i.Uv * TexCoordScale + TexCoordOffset;
		// The compiled glass mask stores the dust colour in RGB and its translucency in alpha.
		// The second texture packs the pane tint in RGB and its transmission mask in alpha.
		float4 dust = i.Sample( GlassDust, uv );
		float4 tint = i.Sample( GlassTintColor, uv );
		float3 packed = i.Sample( Normal, uv ).rgb;
		o.Normal = i.NormalFromHemiOctahedron( packed.rg );
		if ( DontFlipBackfaceNormals && !i.FrontFace )
			o.Normal = reflect( o.Normal, i.Normal );
		o.Roughness = packed.b;
		float dustCoverage = saturate( lerp( TranslucencyRemap.x, TranslucencyRemap.y, saturate( dust.a * i.VertexTint.a ) ) );
		clearGlassFraction = 1 - dustCoverage;
		float3 paneTint = tint.rgb * lerp( 1, i.VertexTint.rgb, ModelTintAmount );
		float facing = saturate( dot( i.View, i.Normal ) );
		float fresnel = 0.04 + 0.96 * pow( 1 - facing, 5 );
		float pathLength = rsqrt( 1 - (4.0 / 9.0) * (1 - facing * facing) );
		float3 transmission = pow( saturate( paneTint ), pathLength ) * ((1 - fresnel) * clearGlassFraction);
		o.Albedo = dust.rgb * dustCoverage * (1 + transmission * pow( paneTint, 1.6 ));
		o.Transmission = dust.rgb * (tint.a * dustCoverage * dustCoverage);
		o.BackfaceTransmission = true;
		o.Opacity = 1 - dot( transmission, float3( 0.2125, 0.7154, 0.0721 ) );
	}
}
