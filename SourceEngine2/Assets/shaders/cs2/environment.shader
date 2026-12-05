import sbox.surface.v1;
#include "cubemap_fog.slangh"
#include "surface_layers.slangh"
#include "environment_occlusion.slangh"
#include "environment_color.slangh"

[VertexLayout( VertexLayout.Common ), Stream( Stream.SecondaryUv ), ShaderFlag( "SupportsLightmapping" ), ShaderFlag( "NeedsLightProbe" ),
	ShaderFlagOf( "DoNotCastShadows", "DoNotCastShadows" ), ShaderFlagOf( "NoZPrepass", "DisableZPrepass" )]
public struct EnvironmentSurface : ISurface
{
	[Srgb, Opacity] Texture2D Color1;
	Texture2D Height1;
	Texture2D Normal1;
	[Feature] bool DetailNormal;
	Texture2D NormalDetail1;
	float DetailTextureNormalContrast1 = 1;
	float2 DetailTexCoordScale1 = 1;
	float2 DetailTexCoordCenter1 = 0.5;
	float2 DetailTexCoordOffset1;
	float DetailTexCoordRotation1;
	int DetailUVSet1 = -1;
	int UVSet1 = 1;
	float2 TexCoordScale1 = 1;
	float2 TexCoordCenter1 = 0.5;
	float2 TexCoordOffset1;
	float TexCoordRotation1;
	[Color] float3 ColorTint = 1;
	float ModelTintAmount = 1;
	bool ModelTint1 = true;
	bool Metalness1;
	float TintMaskBrightness1 = 1;
	float TintMaskContrast1 = 1;
	float TextureNormalContrast1 = 1;
	float TextureRoughnessBrightness1 = 1;
	float TextureRoughnessContrast1 = 1;
	float3 TextureColorTint1 = 1;
	float TextureColorBrightness1 = 1;
	float TextureColorContrast1 = 1;
	float3 AverageColor1;
	float TextureColorSaturation1 = 1;
	int ColorCorrectionMode1;
	float3 AmbientOcclusionLevels1 = float3( 0, 0.5, 1 );
	[Feature] bool DoNotCastShadows;
	[Feature] bool DisableZPrepass;
	[Feature, AlphaTest] bool AlphaTest;
	float AlphaTestReference = 0.5;

	bool FogEnabled = true;

	public float4 Composite( float4 shaded, SurfaceOutput o, SurfaceInput i )
	{
		return FogEnabled && UsesMapCubemapFog() ? ApplyMapCubemapFog( shaded, i, false ) : shaded;
	}

	public void Evaluate( SurfaceInput i, inout SurfaceOutput o )
	{
		o.Fog = FogEnabled && !UsesMapCubemapFog();
		float2 baseUv = UVSet1 == 2 ? i.Uv2 : i.Uv;
		float2 uv = RotateTextureUv( baseUv * TexCoordScale1 - TexCoordCenter1, TexCoordRotation1 )
			+ TexCoordCenter1 + TexCoordOffset1;
		float4 color = i.Sample( Color1, uv );
		float3 normal = i.Sample( Normal1, uv ).rgb;

		float4 masks = i.Sample( Height1, uv );
		float tintMask = saturate( ( ( masks.g - 0.5 ) * TintMaskContrast1 + 0.5 ) * TintMaskBrightness1 );
		color = EnvironmentColor( color, TextureColorTint1, tintMask, AverageColor1, TextureColorContrast1, TextureColorBrightness1, TextureColorSaturation1, ColorCorrectionMode1 );
		float3 tint = SrgbGammaToLinear( i.VertexTint.rgb );
		float3 luma = float3( 0.2126, 0.7152, 0.0722 );
		float brightness = dot( color.rgb, luma );
		float3 hue = normalize( max( tint, 0.001 ) );
		float3 tinted = hue * min( brightness / dot( hue, luma ), 3.0 * brightness * max( tint.r, max( tint.g, tint.b ) ) );
		float amount = ModelTint1 ? ModelTintAmount * ( 1.0 - min( tint.r, min( tint.g, tint.b ) ) ) : 0.0;

		o.Albedo = lerp( color.rgb, tinted, saturate( amount * tintMask ) ) * ColorTint;
		o.Normal = i.NormalFromHemiOctahedron( ( normal.rg - 0.5 ) * TextureNormalContrast1 + 0.5 );
		if ( DetailNormal && DetailTextureNormalContrast1 != 0 )
		{
			int uvSet = DetailUVSet1 == -1 ? UVSet1 : DetailUVSet1;
			float2 detailUv = uvSet == 2 ? i.Uv2 : i.Uv;
			detailUv = RotateTextureUv( detailUv * DetailTexCoordScale1 - DetailTexCoordCenter1, DetailTexCoordRotation1 )
				+ DetailTexCoordCenter1 + DetailTexCoordOffset1;
			float3 detail = i.NormalFromHemiOctahedron( i.Sample( NormalDetail1, detailUv ).rg );
			float3 perturbation = normalize( lerp( i.Normal, detail, DetailTextureNormalContrast1 ) ) - i.Normal;
			o.Normal = normalize( o.Normal + perturbation );
		}
		o.Roughness = saturate( ( ( normal.b - 0.5 ) * TextureRoughnessContrast1 + 0.5 ) * TextureRoughnessBrightness1 );
		o.Metalness = Metalness1 ? masks.a : 0;
		float occlusion = AlphaTest ? masks.b : color.a;
		o.AmbientOcclusion = EnvironmentOcclusion( occlusion, AmbientOcclusionLevels1 );
		o.Opacity = AlphaTest ? color.a : 1;
		o.AlphaTestReference = AlphaTestReference;
	}
}
