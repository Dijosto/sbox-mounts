import sbox.surface.v1;
#include "sbox/classes/light.slangh"
#include "cubemap_fog.slangh"
#include "surface_layers.slangh"

static float3 directTransmission;

SamplerState WrapUClampV < Filter( ANISOTROPIC ); MaxAniso( 8 ); AddressU( WRAP ); AddressV( CLAMP ); >;
SamplerState MirrorUWrapV < Filter( ANISOTROPIC ); MaxAniso( 8 ); AddressU( MIRROR ); AddressV( WRAP ); >;
SamplerState WrapUBorderV < Filter( ANISOTROPIC ); MaxAniso( 8 ); AddressU( WRAP ); AddressV( BORDER ); >;

public struct ComplexUvs
{
	public float2 Primary;
	public float2 DetailUv : TEXCOORD1;
	public float4 Tint : COLOR0;
	public float HasColor : HAS_COLOR0;
}

[VertexLayout( VertexLayout.Standard ), Stream( Stream.SecondaryUv ), StreamWhen( Stream.Color, PaintVertexColors ),
	ShaderFlag( "NeedsLightProbe" ), ShaderFlagOf( "IgnoreFaceNormalsForLighting", "IgnoreFaceNormalsForLighting" ),
	ShaderFlagOf( "DoNotCastShadows", "DoNotCastShadows" ), DepthBias( 250, 0.5 )]
public struct ComplexSurface : ISurface
{
	typealias Varyings = ComplexUvs;

	int TextureAddressModeU;
	int TextureAddressModeV;
	[Sampler( Filter.Anisotropic, Address.Clamp, 8 )] SamplerState ClampSampler;
	[Sampler( Filter.Anisotropic, Address.Border, 8 )] SamplerState BorderSampler;
	[Srgb, Opacity] Texture2D Color;
	Texture2D Normal;
	Texture2D AmbientOcclusion;
	Texture2D TintMask;
	[ParameterKey( "Metalness" )] Texture2D MetalnessMap;
	[Srgb] Texture2D Decal;
	[Srgb] Texture2D SelfIllumMask;
	[Srgb] Texture2D TransmissiveColor;
	[Sampler( Filter.Trilinear, Address.Wrap )] SamplerState TransmissionSampler;
	Texture2D Detail;
	Texture2D NormalDetail;
	Texture2D DetailMask;

	[Feature] bool SecondaryUv;
	[Feature] bool PaintVertexColors;
	[Feature, ParameterKey( "TintMask" )] bool UseTintMask;
	[Feature] bool MetalnessTexture;
	[Feature] bool DecalTexture;
	[Feature, ParameterKey( "DecalBlendMode" )] bool MultiplyDecal;
	[Feature] bool Unlit;
	[Feature] bool SelfIllum;
	[Feature] bool TransmissiveBackfaceNdotl;
	[Feature] bool UseAlbedoForTransmissive;
	[Feature] bool DisableTransmissiveShadows;
	[Feature, ParameterKey( "DetailTexture" ), Range( 0, 4 )] int DetailMode;
	[Feature, AlphaTest] bool AlphaTest;
	[Feature, Blend( BlendMode.Alpha )] bool Translucent;
	[Feature, Blend( BlendMode.Additive )] bool AdditiveBlend;
	[Feature, TwoSided] bool RenderBackfaces;
	[Feature] bool DontFlipBackfaceNormals;
	[Feature] bool IgnoreFaceNormalsForLighting;
	[Feature] bool DoNotCastShadows;
	[Feature, DepthBias, ParameterKey( "DepthBias" )] bool UseDepthBias;

	bool UseSecondaryUvForTintMask;
	bool UseSecondaryUvForAmbientOcclusion = true;
	bool UseSecondaryUvForDecal = true;
	bool UseSecondaryUvForDetailTexture = true;
	bool UseSecondaryUvForDetailMask = true;
	bool UseSecondaryUvForSelfIllum;
	bool FogEnabled = true;

	[Feature] bool TextureAnimation;
	[Feature, Range( 0, 2 )] int TextureAnimationMode;
	float2 AnimationGrid = 1;
	int NumAnimationCells = 1;
	float AnimationTimePerFrame = 0.1;
	float AnimationTimeOffset;
	float AnimationFrame;

	float2 TexCoordScale = 1;
	float2 TexCoordOffset;
	float2 TexCoordCenter = 0.5;
	float2 TexCoordScrollSpeed;
	float TexCoordRotation;
	[Color] float3 ColorTint = 1;
	float ModelTintAmount = 1;
	float Metalness;
	float AmbientOcclusionDirectDiffuse;
	float AmbientOcclusionDirectSpecular;
	float AlphaTestReference = 0.5;
	float AntiAliasedEdgeStrength = 1;
	float OpacityScale = 1;
	float FadeExponent = 1;

	float2 DetailTexCoordScale = 1;
	float2 DetailTexCoordOffset;
	float DetailTexCoordRotation;
	float DetailBlendFactor = 1;
	float DetailBlendToFull;
	float DetailNormalStrength = 1;
	[Color] float3 SelfIllumTint = 1;
	float2 SelfIllumScrollSpeed;
	float SelfIllumAlbedoFactor = 1;
	float SelfIllumScale = 1;
	float SelfIllumBrightness;

	float2 LayerUv( float2 primary, float2 secondary, bool useSecondary )
	{
		return SecondaryUv && useSecondary ? secondary : primary;
	}

	public void Vertex( inout WorldVertexInput v, inout Varyings values )
	{
		if ( !PaintVertexColors || values.HasColor == 0 ) values.Tint = 1;
		float2 uv = RotateTextureUv( v.Uv * TexCoordScale - TexCoordCenter, TexCoordRotation ) + TexCoordCenter + TexCoordOffset;
		if ( TextureAnimation )
			uv = AnimatedTextureUv( uv, AnimationGrid, NumAnimationCells, TextureAnimationMode, AnimationFrame, v.Time + AnimationTimeOffset, AnimationTimePerFrame );
		values.Primary = uv + TexCoordScrollSpeed * v.Time;
		if ( DetailMode > 0 )
		{
			float2 detailUv = LayerUv( v.Uv, values.DetailUv, UseSecondaryUvForDetailTexture );
			values.DetailUv = RotateTextureUv( detailUv, DetailTexCoordRotation ) * DetailTexCoordScale + DetailTexCoordOffset;
		}
	}

	public void Evaluate( SurfaceInput<Varyings> i, inout SurfaceOutput o )
	{
		if ( TextureAddressModeU == 0 && TextureAddressModeV == 0 )
			EvaluateMaterial( i, o, g_MaterialFiltering );
		else if ( TextureAddressModeU == 2 && TextureAddressModeV == 2 )
			EvaluateMaterial( i, o, ClampSampler );
		else if ( TextureAddressModeU == 0 && TextureAddressModeV == 2 )
			EvaluateMaterial( i, o, WrapUClampV );
		else if ( TextureAddressModeU == 1 && TextureAddressModeV == 0 )
			EvaluateMaterial( i, o, MirrorUWrapV );
		else if ( TextureAddressModeU == 0 && TextureAddressModeV == 3 )
			EvaluateMaterial( i, o, WrapUBorderV );
		else if ( TextureAddressModeU == 3 && TextureAddressModeV == 3 )
			EvaluateMaterial( i, o, BorderSampler );
		else
			EvaluateMaterial( i, o, g_MaterialFiltering );
	}

	void EvaluateMaterial( SurfaceInput<Varyings> i, inout SurfaceOutput o, SamplerState filtering )
	{
		float2 uv = i.Varyings.Primary;
		float4 color = i.Sample( Color, uv, filtering );
		float3 tint = SrgbGammaToLinear( ColorTint ) * lerp( 1, i.VertexTint.rgb, ModelTintAmount ) * i.Varyings.Tint.rgb;
		float mask = UseTintMask ? i.Sample( TintMask, LayerUv( uv, i.Uv2, UseSecondaryUvForTintMask ), filtering ).r : 1;
		o.Albedo = color.rgb * lerp( 1, tint, mask );

		float3 packed = i.Sample( Normal, uv, filtering ).rgb;
		o.Normal = i.NormalFromHemiOctahedron( packed.rg );
		o.Roughness = packed.b;
		o.Metalness = MetalnessTexture ? ( AlphaTest || Translucent ? i.Sample( MetalnessMap, uv, filtering ).g : color.a ) : Metalness;
		o.AmbientOcclusion = i.Sample( AmbientOcclusion, LayerUv( uv, i.Uv2, UseSecondaryUvForAmbientOcclusion ), filtering ).r;
		o.AmbientOcclusionDirectDiffuse = AmbientOcclusionDirectDiffuse;
		o.AmbientOcclusionDirectSpecular = AmbientOcclusionDirectSpecular;

		if ( DetailMode > 0 )
		{
			float2 detailUv = i.Varyings.DetailUv;
			float weight = max( i.Sample( DetailMask, LayerUv( uv, i.Uv2, UseSecondaryUvForDetailMask ) ).r, DetailBlendToFull ) * DetailBlendFactor;
			if ( DetailMode == 1 ) o.Albedo *= lerp( 1, i.Sample( Detail, detailUv ).rgb * 1.9922, weight );
			if ( DetailMode == 2 || DetailMode == 4 )
			{
				o.Albedo = OverlayDetail( o.Albedo, i.Sample( Detail, detailUv ).rgb, weight );
			}
			if ( DetailMode >= 3 )
			{
				float3 detailNormal = i.NormalFromHemiOctahedron( i.Sample( NormalDetail, detailUv ).rg );
				o.Normal = BlendDetailNormal( o.Normal, i.Normal, detailNormal, weight * DetailNormalStrength );
			}
		}

		if ( DontFlipBackfaceNormals && !i.FrontFace )
			o.Normal = reflect( o.Normal, i.Normal );

		if ( DecalTexture )
		{
			float4 decal = i.Sample( Decal, LayerUv( uv, i.Uv2, UseSecondaryUvForDecal ) );
			o.Albedo = BlendDecal( o.Albedo, decal, MultiplyDecal );
		}
		if ( SelfIllum )
		{
			float2 illumUv = LayerUv( uv, i.Uv2, UseSecondaryUvForSelfIllum ) + frac( SelfIllumScrollSpeed * i.Time );
			o.Emission = i.Sample( SelfIllumMask, illumUv, filtering ).rgb * exp2( SelfIllumBrightness ) * saturate( SelfIllumScale )
				* SrgbGammaToLinear( SelfIllumTint ) * lerp( 1, o.Albedo, SelfIllumAlbedoFactor );
		}
		if ( TransmissiveBackfaceNdotl )
		{
			float3 transmission = UseAlbedoForTransmissive ? o.Albedo : i.Sample( TransmissiveColor, uv, TransmissionSampler ).rgb * tint;
			if ( LightmappedLight::UsesLightmaps() )
				directTransmission = transmission;
			else
			{
				o.BackfaceTransmission = true;
				o.Transmission = transmission;
			}
		}
		o.Opacity = pow( i.VertexTint.a * i.Varyings.Tint.a, FadeExponent ) * ( AlphaTest || Translucent ? color.a : 1 );
		if ( Translucent ) o.Opacity *= OpacityScale;
		o.AlphaTestReference = AlphaTestReference;
		o.AntiAliasedEdgeStrength = AntiAliasedEdgeStrength;
		o.OpacityUvScale = TexCoordScale;
		o.Unlit = Unlit;
		o.Additive = AdditiveBlend;
		o.Fog = FogEnabled && !UsesMapCubemapFog();
	}

	public float3 Light( SurfaceOutput o, SurfaceInput<Varyings> i, LightSample light )
	{
		if ( !TransmissiveBackfaceNdotl || !LightmappedLight::UsesLightmaps() ) return 0;
		float3 normal = DontFlipBackfaceNormals && !i.FrontFace ? -i.Normal : i.Normal;
		float back = saturate( -dot( normal, light.Direction ) );
		float visibility = light.Sun && DisableTransmissiveShadows ? 1 : light.Visibility;
		return directTransmission * light.Color * ( back * light.Attenuation * visibility );
	}

	public float4 Composite( float4 shaded, SurfaceOutput o, SurfaceInput<Varyings> i )
	{
		return FogEnabled && UsesMapCubemapFog() ? ApplyMapCubemapFog( shaded, i, o.Additive ) : shaded;
	}
}
