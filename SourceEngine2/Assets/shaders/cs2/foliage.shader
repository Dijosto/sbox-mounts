import sbox.surface.v1;
#include "cubemap_fog.slangh"
#include "environment_color.slangh"
#include "foliage_wind.slangh"

// The per-light hook uses the sampled color only for direct backlighting.
static float3 directBacklightColor;

public struct FoliagePaint
{
	public float4 Color : COLOR0;
	public float3 Pivot : TEXCOORD4;
	public float3 AnimationParams : TEXCOORD5;
}

[VertexLayout( VertexLayout.Common ), Stream( Stream.Color ),
	StreamWhen( Stream.VertexPaintBlend, FoliageAnimation ), StreamWhen( Stream.VertexPaintTint, FoliageAnimation ), ShaderFlag( "NeedsLightProbe" ),
	ShaderFlagOf( "DoNotCastShadows", "DoNotCastShadows" )]
public struct Foliage : ISurface
{
	typealias Varyings = FoliagePaint;

	[Srgb, Opacity] Texture2D Color;
	Texture2D Normal;
	Texture2D AmbientOcclusion;
	Texture2D TintMask;
	MaterialTexture3D NoiseMap;
	[Feature, Range( 0, 2 )] int VertexAnimation;
	[Feature] bool FoliageAnimation;
	float3 NoiseUvScale = 1;
	float3 NoiseUvSpeed = 0.25;
	float FrondTipStrength = 2;
	float FrondTipAnimSpeed = 1;
	float FrondTipSpatialIncoherence = 1;
	float FrondTipMaskFalloff = 1;
	bool FrondTipUseEnvWind;
	bool UseEnvWind;
	float3 Noise1Scale;
	float3 Noise2Scale;
	float3 Noise1Speed;
	float3 Noise2Speed;
	float Noise1Strength;
	float Noise2Strength;
	float Noise1MaskFalloff = 1;
	float Noise2MaskFalloff = 1;
	float SwayAmount = 0.25;
	float SwayFalloff = 1;
	float SwayNoiseScale = 1;
	float SwaySpeed = 1;
	float FlutterAmount = 0.25;
	float FlutterFalloff = 1;
	float FlutterNoiseScale = 1;
	float FlutterSpeed = 1;
	[Srgb] Texture2D TransmissiveColor;
	[Feature, AlphaTest] bool AlphaTest;
	[Feature, TwoSided] bool RenderBackfaces;
	[Feature] bool DoNotCastShadows;
	[Feature] bool DontFlipBackfaceNormals;
	[Feature, ParameterKey( "TintMask" )] bool UseTintMask;
	[Feature, ParameterKey( "TransmissiveBackfaceNdotl" )] bool Backlight;
	[Feature] bool UseAlbedoForTransmissive;
	[Feature] bool DisableTransmissiveShadows;
	[Color] float3 ColorTint = 1;
	float ModelTintAmount = 1;
	float3 TextureColorCorrectionTint = 1;
	float TextureColorContrast = 1;
	float TextureColorBrightness = 1;
	float TextureColorSaturation = 1;
	float3 AverageColor;
	float3 AverageTransmissiveColor;
	bool ApplyColorCorrectionToTransmissiveColor;
	float TextureRoughnessBrightness = 1;
	float TextureRoughnessContrast = 1;
	float AlphaTestReference = 0.5;
	float AlphaBoostDistance = 20000;
	float AlphaBoostStrength = 3;
	float GrazingAngleMask;
	float AntiAliasedEdgeStrength = 1;
	float HeightGradientAmount;
	float HeightGradientPower = 1;
	float VertexAmbientOcclusionAmount;
	float VertexAmbientOcclusionPower = 1;

	bool FogEnabled = true;

	public float4 Composite( float4 shaded, SurfaceOutput o, SurfaceInput<Varyings> i )
	{
		return FogEnabled && UsesMapCubemapFog() ? ApplyMapCubemapFog( shaded, i, false ) : shaded;
	}

	public void Vertex( inout WorldVertexInput v, inout Varyings values )
	{
		if ( NoiseMap.Slot <= 1 ) return;
		if ( FoliageAnimation )
		{
			float phase = frac( dot( values.Pivot, 1.0 ) + frac( dot( v.ObjectOrigin, 0.1 ) ) );
			float3 uvw = v.Position * NoiseUvScale * ( 0.001 * FrondTipSpatialIncoherence )
				+ NoiseUvSpeed * ( v.Time * ( 4 + phase * 0.25 ) * 0.05 * FrondTipAnimSpeed );
			float weight = FrondTipStrength * pow( saturate( values.AnimationParams.x ), FrondTipMaskFalloff );
			float3 noise = NoiseMap.SampleNoise( uvw ) * 2 - 1;
			if ( FrondTipUseEnvWind )
				weight *= lerp( 0.33, 1.0, dot( noise, g_vWindDirection.xyz ) ) * g_vWindStrengthFreqMulHighStrength.x;
			float3 bitangent = cross( v.ObjectNormal, v.ObjectTangent.xyz ) * v.ObjectTangent.w;
			float3 direction = v.TangentU * dot( noise, v.ObjectTangent.xyz )
				+ v.TangentV * dot( noise, bitangent ) + v.Normal * dot( noise, v.ObjectNormal );
			float scale = length( v.Position - v.ObjectOrigin ) / max( length( v.ObjectPosition ), 1e-6 );
			v.Position += direction * ( weight * scale );
			return;
		}
		if ( VertexAnimation == 0 ) return;
		if ( ( VertexAnimation == 1 || UseEnvWind ) && g_vWindStrengthFreqMulHighStrength.x == 0 ) return;
		float3 weights = clamp( values.Color.rgb, 0.001, 1 );
		FoliageWind wind;
		wind.Noise = NoiseMap;
		if ( VertexAnimation == 2 )
		{
			wind.Scale1 = Noise1Scale * 0.001;
			wind.Scale2 = Noise2Scale * 0.001;
			wind.Offset1 = Noise1Speed * v.Time;
			wind.Offset2 = Noise2Speed * v.Time;
			wind.Weight1 = Noise1Strength * pow( weights.r, Noise1MaskFalloff );
			wind.Weight2 = Noise2Strength * pow( weights.b, Noise2MaskFalloff );
		}
		else
		{
			float phase = 2 * weights.g - 1;
			wind.Scale1 = float3( 0.00075, 0.00075, 0.00005 ) * SwayNoiseScale;
			wind.Scale2 = float3( 0.0025, 0.0025, 0.0005 ) * FlutterNoiseScale;
			wind.Offset1 = phase * float3( 100, 0, 50 ) * wind.Scale1 + float3( -0.3, 0, -0.03 ) * SwaySpeed * v.Time;
			wind.Offset2 = phase * float3( 10, 5, 5 ) * wind.Scale2 + float3( -0.35, 0, 0.1 ) * FlutterSpeed * v.Time;
			wind.Weight1 = 150 * SwayAmount * pow( weights.r, SwayFalloff ) * g_vWindStrengthFreqMulHighStrength.x;
			wind.Weight2 = 25 * FlutterAmount * pow( weights.b, FlutterFalloff ) * g_vWindStrengthFreqMulHighStrength.x;
		}

		float3 position = wind.Displace( v.Position, VertexAnimation, UseEnvWind );
		float3 tangent = normalize( v.TangentU );
		float3 bitangent = cross( normalize( v.Normal ), tangent );
		float handedness = sign( dot( bitangent, v.TangentV ) );
		float3 bentU = wind.Displace( v.Position + tangent, VertexAnimation, UseEnvWind ) - position;
		float3 bentV = wind.Displace( v.Position + bitangent, VertexAnimation, UseEnvWind ) - position;
		v.Position = position;
		v.Normal = normalize( cross( bentU, bentV ) );
		v.TangentU = normalize( bentU );
		v.TangentV = cross( v.Normal, v.TangentU ) * handedness;
	}

	float3 CorrectColor( float3 color, float3 average )
	{
		float3 corrected;
		return CorrectTextureColor( color, TextureColorCorrectionTint, average, TextureColorContrast,
			TextureColorBrightness, TextureColorSaturation, corrected );
	}

	public void Evaluate( SurfaceInput<Varyings> i, inout SurfaceOutput o )
	{
		o.Fog = FogEnabled && !UsesMapCubemapFog();
		float4 color = i.Sample( Color, i.Uv );
		float3 tint = SrgbGammaToLinear( ColorTint ) * lerp( 1.0, i.VertexTint.rgb, ModelTintAmount );
		float tintMask = UseTintMask ? i.Sample( TintMask, i.Uv ).r : 1.0;
		o.Albedo = max( 0, CorrectColor( color.rgb * lerp( 1.0, tint, tintMask ), AverageColor ) );

		float3 packed = i.Sample( Normal, i.Uv ).rgb;
		o.Normal = i.NormalFromHemiOctahedron( packed.rg );
		if ( DontFlipBackfaceNormals && !i.FrontFace )
			o.Normal = reflect( o.Normal, i.Normal );
		o.Roughness = saturate( ( ( packed.b - 0.5 ) * TextureRoughnessContrast + 0.5 ) * TextureRoughnessBrightness );
		float vertexAo = pow( clamp( i.Varyings.Color.a, 0.001, 1.0 ), VertexAmbientOcclusionPower );
		o.AmbientOcclusion = i.Sample( AmbientOcclusion, i.Uv ).r * lerp( 1.0, vertexAo, VertexAmbientOcclusionAmount );
		o.AmbientOcclusionDirectDiffuse = 0;
		o.DiffuseScale = 1.0 + HeightGradientAmount * pow( clamp( i.Varyings.Color.r, 0.001, 1.0 ), HeightGradientPower );

		if ( AlphaTest )
		{
			float grazing = pow( max( abs( dot( i.View, i.FaceNormal ) ), 1e-6 ), GrazingAngleMask );
			float boost = lerp( 1.0, AlphaBoostStrength, saturate( i.ViewDistance / max( AlphaBoostDistance, 0.001 ) ) );
			o.Opacity = color.a * grazing * boost;
			o.AlphaTestReference = AlphaTestReference;
			o.AntiAliasedEdgeStrength = AntiAliasedEdgeStrength;
		}

		if ( Backlight )
		{
			directBacklightColor = o.Albedo;
			if ( !UseAlbedoForTransmissive )
			{
				float3 transmission = i.Sample( TransmissiveColor, i.Uv ).rgb;
				if ( ApplyColorCorrectionToTransmissiveColor )
					transmission = CorrectColor( transmission, AverageTransmissiveColor );
				directBacklightColor = transmission * tint;
			}
		}
	}

	public float3 Light( SurfaceOutput o, SurfaceInput<Varyings> i, LightSample light )
	{
		if ( !Backlight ) return 0;
		float3 normal = DontFlipBackfaceNormals && !i.FrontFace ? -i.Normal : i.Normal;
		float back = saturate( -dot( normal, light.Direction ) );
		float visibility = light.Sun && DisableTransmissiveShadows ? 1 : light.Visibility;
		return directBacklightColor * light.Color * ( back * light.Attenuation * visibility );
	}
}
