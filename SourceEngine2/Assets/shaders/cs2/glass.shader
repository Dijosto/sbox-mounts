import sbox.surface.v1;
#include "cubemap_fog.slangh"

static float clearGlassFraction;

public struct GlassPaint
{
	public float4 Color : COLOR0;
}

[VertexLayout( VertexLayout.Common ), StreamWhen( Stream.Color, PaintVertexColors ), Translucent, NoDepthWrite, ShaderFlag( "translucent" ),
	Blend( BlendMode.Premultiplied ), ShaderFlagOf( "DoNotCastShadows", "DoNotCastShadows" )]
public struct GlassPanel : ISurface
{
	typealias Varyings = GlassPaint;

	[Feature] bool PaintVertexColors;
	[Feature] bool VertexBreakAnimation;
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

	public void Vertex( inout WorldVertexInput v, inout GlassPaint paint )
	{
		if ( !VertexBreakAnimation && ( !PaintVertexColors || !any( paint.Color ) ) ) paint.Color = 1;
	}

	public float4 Composite( float4 shaded, SurfaceOutput o, SurfaceInput<GlassPaint> i )
	{
		if ( !FogEnabled || !UsesMapCubemapFog() ) return shaded;

		float transmission;
		shaded = ApplyMapCubemapFog( shaded, i, false, clearGlassFraction, transmission );
		// Fog also attenuates the light transmitted from behind the pane.
		shaded.a = 1 - ( 1 - shaded.a ) * transmission;
		return shaded;
	}

	public void Evaluate( SurfaceInput<GlassPaint> i, inout SurfaceOutput o )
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
		float4 vertexTint = VertexBreakAnimation ? 1.0 : i.VertexTint * i.Varyings.Color;
		o.Roughness = packed.b * vertexTint.a;
		float dustCoverage = saturate( lerp( TranslucencyRemap.x, TranslucencyRemap.y, saturate( dust.a * vertexTint.a ) ) );
		// Shatter panes use painted red as a minimum dust coverage.
		if ( VertexBreakAnimation && PaintVertexColors ) dustCoverage = max( dustCoverage, i.Varyings.Color.r );
		clearGlassFraction = 1 - dustCoverage;
		float3 paneTint = tint.rgb * lerp( 1, vertexTint.rgb, ModelTintAmount );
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
