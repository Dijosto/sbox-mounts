import sbox.surface.v1;
#include "surface_layers.slangh"

[VertexLayout( VertexLayout.Standard ), ShaderFlag( "NeedsLightProbe" ), ShaderFlagOf( "DoNotCastShadows", "DoNotCastShadows" )]
public struct Character : ISurface
{
	[Srgb, Opacity] Texture2D Color;
	[Srgb( false )] Texture2D Normal;
	[ParameterKey( "Metalness" ), Srgb( false )] Texture2D MetalnessSheen;
	Texture2D AmbientOcclusion;
	Texture2D TintMask;
	[ParameterKey( "IridescentThickness_Mask" ), Srgb( false )] Texture2D IridescentThicknessMask;
	[Srgb] Texture2D Detail;
	[Feature, ParameterKey( "TintMask" )] bool UseTintMask;
	[Feature] bool ClothShading;
	[Feature] bool Iridescence;
	[Feature] bool EnableAdjustments;
	[Feature, AlphaTest] bool AlphaTest;
	[Feature, Blend( BlendMode.Alpha )] bool Translucent;
	[Feature, TwoSided] bool RenderBackfaces;
	[Feature] bool DontFlipBackfaceNormals;
	[Feature] bool DoNotCastShadows;

	float2 TexCoordScale = 1;
	float2 TexCoordCenter = 0.5;
	float2 TexCoordOffset;
	float TexCoordRotation;
	float2 TexCoordScrollSpeed;
	[Color] float3 ColorTint = 1;
	float ModelTintAmount = 1;
	float3 SheenTintColor = 1;
	float SheenScale = 0.667;
	float IridescentStrength = 0.75;
	float IridescentHueShift = 0.5;
	float IridescentFresnelStrength = 2;
	float AlphaTestReference = 0.5;
	float OpacityScale = 1;
	float Brightness = 1;
	float Contrast = 1;
	float HueShift;
	float Saturation = 1;
	float TextureRoughnessBrightness = 1;
	float TextureRoughnessContrast = 1;
	bool MaskRoughnessAdjustmentsByTintMask;
	float2 DetailTexCoordScale = 1;
	float2 DetailTexCoordOffset;
	float DetailTexCoordRotation;
	float DetailBlendFactor = 1;
	int DetailBlendMode;
	int MaskDetailTextureByTintMask;
	float DetailBrightness = 1;
	float DetailContrast = 1;
	float DetailHueShift;
	float DetailSaturation = 1;
	bool FogEnabled = true;

	float3 AdjustColor( float3 color, float contrast, float brightness, float hue, float saturation )
	{
		color = saturate( lerp( 0.5, color, contrast ) * brightness );
		float peak = max( color.r, max( color.g, color.b ) );
		float chroma = (peak - min( color.r, min( color.g, color.b ) )) / max( peak, 0.00001 );
		float sine, cosine;
		sincos( radians( hue ), sine, cosine );
		float3 axis = float3( 0.57735027 );
		float3 rotated = color * cosine + cross( axis, color ) * sine + axis * dot( axis, color ) * (1 - cosine);
		return saturate( lerp( dot( color, float3( 0.2125, 0.7154, 0.0721 ) ), rotated, pow( chroma, 0.125 ) * saturation ) );
	}

	float3 ReadMaterial( SurfaceInput i, inout SurfaceOutput o )
	{
		float2 uv = RotateTextureUv( i.Uv * TexCoordScale - TexCoordCenter, TexCoordRotation ) + TexCoordCenter + TexCoordOffset + i.Time * TexCoordScrollSpeed;
		float4 color = i.Sample( Color, uv );
		float4 normal = i.Sample( Normal, uv );
		float2 finish = i.Sample( MetalnessSheen, uv ).gb;
		float mask = UseTintMask ? i.Sample( TintMask, uv ).r : 1;
		float3 tint = SrgbGammaToLinear( ColorTint ) * lerp( 1, i.VertexTint.rgb, ModelTintAmount );
		o.Albedo = color.rgb * lerp( 1, tint, UseTintMask ? mask : 1 );
		o.Normal = i.NormalFromHemiOctahedron( normal.rg );
		if ( DontFlipBackfaceNormals && !i.FrontFace ) o.Normal = reflect( o.Normal, i.Normal );
		o.Roughness = normal.b;
		o.Metalness = finish.x;
		o.AmbientOcclusion = i.Sample( AmbientOcclusion, uv ).r;
		o.Opacity = i.VertexTint.a * (AlphaTest || Translucent ? color.a * OpacityScale : 1);
		o.AlphaTestReference = AlphaTestReference;
		o.OpacityUvScale = TexCoordScale;
		if ( EnableAdjustments )
		{
			float weight = MaskRoughnessAdjustmentsByTintMask ? mask : 1;
			o.Roughness = saturate( lerp( 0.5, o.Roughness, lerp( 1, TextureRoughnessContrast, weight ) ) * lerp( 1, TextureRoughnessBrightness, weight ) );
			o.Albedo = lerp( o.Albedo, AdjustColor( o.Albedo, Contrast, Brightness, HueShift, Saturation ), mask );
			float2 detailUv = RotateTextureUv( i.Uv * DetailTexCoordScale, DetailTexCoordRotation ) + DetailTexCoordOffset;
			float3 detail = AdjustColor( i.Sample( Detail, detailUv ).rgb, DetailContrast, DetailBrightness, DetailHueShift, DetailSaturation );
			float amount = DetailBlendFactor * (MaskDetailTextureByTintMask == 1 ? mask : MaskDetailTextureByTintMask == 2 ? 1 - mask : 1);
			o.Albedo = lerp( o.Albedo, DetailBlendMode == 1 ? detail : o.Albedo * detail, amount );
		}
		float sheen = ClothShading ? finish.y * (1 - o.Metalness) : 0;
		float3 dielectric = lerp( 0.04, saturate( SheenTintColor * sqrt( o.Albedo ) * SheenScale ), sheen );
		float3 specular = lerp( dielectric, o.Albedo, o.Metalness );
		if ( Iridescence )
		{
			float2 film = i.Sample( IridescentThicknessMask, uv ).rg;
			float hue = film.r + IridescentHueShift + IridescentFresnelStrength * saturate( 1 - dot( i.View, o.Normal ) );
			float3 rgb = saturate( abs( frac( hue + float3( 0, 2.0 / 3, 1.0 / 3 ) ) * 6 - 3 ) - 1 );
			specular *= lerp( 1, rgb, film.g * IridescentStrength );
		}
		return specular;
	}

	public void Evaluate( SurfaceInput i, inout SurfaceOutput o ) { ReadMaterial( i, o ); }

	public float4 Shade<L : ISurfaceLighting>( SurfaceInput i, L lighting, inout SurfaceOutput o )
	{
		float3 specular = ReadMaterial( i, o );
		o = lighting.ApplyDecals( o );
		float3 color = lighting.LightMaterialWithSpecular( o, specular ).Color( o );
		if ( FogEnabled && lighting.FogEnabled() ) color = lighting.VolumetricFog( lighting.Fog( color ) );
		return float4( color, o.Opacity );
	}
}
