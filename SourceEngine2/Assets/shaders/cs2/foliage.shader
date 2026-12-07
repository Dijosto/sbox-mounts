import sbox.surface.v1;
#include "cubemap_fog.slangh"
#include "environment_color.slangh"
#include "foliage_wind.slangh"

SamplerState BorderUWrapV < Filter( ANISOTROPIC ); MaxAniso( 8 ); AddressU( BORDER ); AddressV( WRAP ); >;
SamplerState ClampUWrapV < Filter( ANISOTROPIC ); MaxAniso( 8 ); AddressU( CLAMP ); AddressV( WRAP ); >;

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
	ShaderFlagIf( "AnimatesVertices", "VertexAnimation != 0 || FoliageAnimation" ), ShaderFlagOf( "DoNotCastShadows", "DoNotCastShadows" )]
public struct Foliage : ISurface
{
	typealias Varyings = FoliagePaint;

	[Srgb, Opacity] Texture2D Color;
	Texture2D Normal;
	Texture2D AmbientOcclusion;
	Texture2D TintMask;
	[Sampler( Filter.Anisotropic, Address.Clamp, 8 )] SamplerState ClampSampler;
	int TextureAddressModeU;
	int TextureAddressModeV;
	MaterialTexture3D NoiseMap;
	[Feature, Range( 0, 2 )] int VertexAnimation;
	[Feature] bool FoliageAnimation;
	float3 NoiseUvScale = 1;
	float3 NoiseUvSpeed = 0.25;
	float TrunkDeflection;
	float TrunkDeflectionStart;
	float TrunkDeflectionEnd = 300;
	float TrunkAnimSpeed = 1;
	float TrunkNoiseLevel = 0.5;
	float BranchDeflection;
	float BranchDeflectionStart;
	float BranchDeflectionEnd = 150;
	float BranchAnimSpeed = 1;
	float BranchNoiseLevel = 0.5;
	bool BranchMotionPerpendicular = true;
	bool SmootherNoiseBranchAndTrunk = true;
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
	float TextureNormalContrast = 1;
	float2 TexCoordScrollSpeed;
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

	float TreeWave( float3 pivot, float noiseTime, float phase, float level )
	{
		float3 noise = NoiseMap.SampleNoise( pivot * NoiseUvScale * 0.001 + NoiseUvSpeed * noiseTime );
		float3 waves = sin( phase * float3( 0.71, 1.6, 1 ) );
		level = saturate( level );
		if ( SmootherNoiseBranchAndTrunk )
		{
			float3 weights = lerp( float3( 0.5, 0.5, 0 ), noise * 0.95 + 0.05, level );
			float2 blend = weights.xy / max( dot( weights, 1.0 ), 0.01 );
			return ( dot( waves.xy, blend ) + waves.z * weights.z ) * lerp( 1.0, 1.5, level );
		}
		return lerp( dot( waves.xy, 0.5 ), lerp( lerp( waves.x, waves.y, noise.x ), waves.z, noise.y ) * 1.5, level );
	}

	void AnimateTree( inout WorldVertexInput v, Varyings values )
	{
		float3 bitangent = cross( v.ObjectNormal, v.ObjectTangent.xyz ) * v.ObjectTangent.w;
		float3x3 objectFrame = float3x3( v.ObjectTangent.xyz, bitangent, v.ObjectNormal );
		float3x3 worldFrame = float3x3( v.TangentU, v.TangentV, v.Normal );
		float3x3 toWorld = mul( transpose( worldFrame ), objectFrame );
		float scale = length( v.Position - v.ObjectOrigin ) / max( length( v.ObjectPosition ), 1e-6 );
		float size = sqrt( max( 0.5, scale ) );
		float wind = g_vWindStrengthFreqMulHighStrength.x;
		float strength = length( g_vWindDirection.xyz ) * wind / size;
		float3 windAxis = normalize( mul( transpose( toWorld ), g_vWindDirection.xyz ) + float3( 0, 0.0001, 0 ) );
		float3 side = cross( windAxis, float3( 0, 0, 1 ) );
		float3 root = cross( side, windAxis ) * TrunkDeflectionStart;
		float instancePhase = frac( dot( v.ObjectOrigin, 0.1 ) );
		float branchPhase = frac( dot( values.Pivot, 1.0 ) + instancePhase );
		float3 position = v.ObjectPosition;
		float3 normal = v.ObjectNormal;
		float3 pivot = values.Pivot;
		float trunkSwing = 0;
		if ( TrunkDeflection * strength > 0 )
		{
			float speed = TrunkAnimSpeed / size;
			float bend = TrunkDeflection * strength * saturate( ( length( position - root ) - TrunkDeflectionStart ) / TrunkDeflectionEnd );
			float wave = TreeWave( root, v.Time * 0.1 * TrunkAnimSpeed, ( v.Time + bend ) * speed, TrunkNoiseLevel );
			wave = lerp( wave, wave * 0.25 - 0.5, wind );
			float2 sway = sin( ( v.Time + instancePhase ) * speed * 0.25 * float2( 0.71, 1.6 ) );
			float3 axis = normalize( lerp( windAxis, side, dot( sway, 0.25 ) + 0.5 ) );
			float4 q = TreeRotation( axis, bend * wave );
			position = root + RotateTreeVector( q, position - root );
			pivot = root + RotateTreeVector( q, pivot - root );
			normal = RotateTreeVector( q, normal );
			trunkSwing = abs( wave * TrunkDeflection * strength );
		}
		if ( BranchDeflection * strength > 0 && any( values.Pivot != 0 ) )
		{
			float3 axis = cross( windAxis, normalize( pivot - root ) );
			if ( BranchMotionPerpendicular ) axis = cross( axis, windAxis );
			float reach = max( 0, length( position - pivot ) - BranchDeflectionStart ) / BranchDeflectionEnd;
			float phase = ( v.Time + branchPhase - sqrt( max( 1, reach ) ) ) * 2 * BranchAnimSpeed;
			float wave = TreeWave( pivot, v.Time * 0.1 * BranchAnimSpeed, phase, BranchNoiseLevel );
			float bend = BranchDeflection * strength * ( values.AnimationParams.y + 0.25 ) * ( 1 + trunkSwing );
			float4 q = TreeRotation( axis, bend * wave );
			position = pivot + RotateTreeVector( q, position - pivot );
			normal = RotateTreeVector( q, normal );
		}
		if ( FrondTipStrength != 0 && values.AnimationParams.x > 0 )
		{
			float3 uvw = v.Position * NoiseUvScale * ( 0.001 * FrondTipSpatialIncoherence )
				+ NoiseUvSpeed * ( v.Time * ( 4 + branchPhase * 0.25 ) * 0.05 * FrondTipAnimSpeed );
			float weight = FrondTipStrength * pow( saturate( values.AnimationParams.x ), FrondTipMaskFalloff );
			float3 noise = NoiseMap.SampleNoise( uvw ) * 2 - 1;
			if ( FrondTipUseEnvWind ) weight *= lerp( 0.33, 1.0, dot( noise, g_vWindDirection.xyz ) ) * wind;
			position += noise * weight;
		}
		v.Position += mul( toWorld, position - v.ObjectPosition ) * scale;
		v.Normal = normalize( mul( toWorld, normal ) );
		v.TangentV = cross( v.Normal, v.TangentU ) * v.ObjectTangent.w;
	}

	public void Vertex( inout WorldVertexInput v, inout Varyings values )
	{
		if ( NoiseMap.Slot <= 1 ) return;
		if ( FoliageAnimation )
		{
			AnimateTree( v, values );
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
		i.Uv += TexCoordScrollSpeed * i.Time;
		if ( TextureAddressModeU == 2 && TextureAddressModeV == 2 )
			EvaluateFoliage( i, o, ClampSampler );
		else if ( TextureAddressModeU == 3 && TextureAddressModeV == 0 )
			EvaluateFoliage( i, o, BorderUWrapV );
		else if ( TextureAddressModeU == 4 && TextureAddressModeV == 0 )
		{
			// Mirror once reflects negative U, then samples the edge beyond either end.
			if ( i.Uv.x < 0 )
			{
				i.Uv.x = -i.Uv.x;
				i.UvDdx.x = -i.UvDdx.x;
				i.UvDdy.x = -i.UvDdy.x;
			}
			EvaluateFoliage( i, o, ClampUWrapV );
		}
		else
			EvaluateFoliage( i, o, g_MaterialFiltering );
	}

	void EvaluateFoliage( SurfaceInput<Varyings> i, inout SurfaceOutput o, SamplerState filtering )
	{
		o.Fog = FogEnabled && !UsesMapCubemapFog();
		float4 color = i.Sample( Color, i.Uv, filtering );
		float3 tint = SrgbGammaToLinear( ColorTint ) * lerp( 1.0, i.VertexTint.rgb, ModelTintAmount );
		float tintMask = UseTintMask ? i.Sample( TintMask, i.Uv, filtering ).r : 1.0;
		o.Albedo = max( 0, CorrectColor( color.rgb * lerp( 1.0, tint, tintMask ), AverageColor ) );

		float3 packed = i.Sample( Normal, i.Uv, filtering ).rgb;
		float3 tangentNormal = DecodeHemiOctahedronNormal( packed.rg );
		tangentNormal.xy *= TextureNormalContrast;
		// The contrast pass reapplies the face orientation to the adjusted tangent-space normal.
		if ( TextureNormalContrast == 1 || ( RenderBackfaces && !DontFlipBackfaceNormals && !i.FrontFace ) )
			tangentNormal.y = -tangentNormal.y;
		float3 leafNormal = DontFlipBackfaceNormals && !i.FrontFace ? -i.Normal : i.Normal;
		o.Normal = normalize( tangentNormal.x * normalize( i.TangentU ) + tangentNormal.y * normalize( i.TangentV ) + tangentNormal.z * leafNormal );
		o.Roughness = saturate( ( ( packed.b - 0.5 ) * TextureRoughnessContrast + 0.5 ) * TextureRoughnessBrightness );
		float vertexAo = pow( clamp( i.Varyings.Color.a, 0.001, 1.0 ), VertexAmbientOcclusionPower );
		o.AmbientOcclusion = i.Sample( AmbientOcclusion, i.Uv, filtering ).r * lerp( 1.0, vertexAo, VertexAmbientOcclusionAmount );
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
				float3 transmission = i.Sample( TransmissiveColor, i.Uv, filtering ).rgb;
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
