import sbox.surface.v1;


public struct BlendPaint
{
	public float4 Weights : TEXCOORD4;
}

[VertexLayout( VertexLayout.Common ), Stream( Stream.VertexPaintBlend ), Translucent, NoDepthWrite,
	ShaderFlag( "translucent" ), ShaderFlag( "DoNotCastShadows" ), ShaderFlagOf( "bWantsFBCopyTexture", "Refraction" )]
public struct FancyWater : ISurface
{
	typealias Varyings = BlendPaint;

	Texture2D WavesNormalHeight;
	Texture2D Foam;
	[Srgb] Texture2D Debris;
	Texture2D DebrisNormal;
	TextureCube LowEndCubeMap;
	[Engine( EngineResource.FrameBufferCopy )] Texture2D Background;
	[Sampler( Filter.Bilinear, Address.Clamp )] SamplerState ClampSampler;
	[Feature] bool Refraction;
	[Feature, Range( 0, 2 )] int ReflectionType;
	float FresnelExponent = 5;
	float EnvironmentMapBrightness = 1;
	float LowEndCubeMapIntensity = 1;
	float SSRBrightness = 1;
	int WaveIterations = 3;
	float2 WaveScale = 1;
	float WaterInitialDirection;
	float WaterPlaneOffset;
	float WavesSpeed = 1;
	float WavesSharpness = 0.5;
	float WavesPhaseOffset = 0.5;
	float WavesNormalStrength = 1;
	float WavesHeightOffset = 1;
	float LowFreqWeight = 1;
	float MedFreqWeight = 1;
	float HighFreqWeight = 1;
	float WaterRoughnessMin;
	float WaterRoughnessMax = 1;
	float Glossiness = 0.95;
	float Reflectance = 0.2;
	float DebrisReflectance = 0.1;
	float FoamMin;
	float FoamMax = 1;
	float FoamScale = 1;
	float FoamWobble = 1;
	float3 FoamColor = 1;
	float DebrisMin;
	float DebrisMax = 1;
	float DebrisScale = 1;
	float DebrisWobble = 1;
	float DebrisEdgeSharpness = 10;
	float DebrisNormalStrength = 1;
	float3 DebrisTint = 1;
	float WaterFogStrength = 0.5;
	float3 WaterFogColor = 0.5;
	float WaterDecayStrength = 1;
	float3 WaterDecayColor = 1;
	float WaterMaxDepth = 100;
	float RefractionLimit = 0.2;
	float UnderwaterDarkening = 0.6;

	float2 EvaluateWater( SurfaceInput<Varyings> i, inout SurfaceOutput o )
	{
		float3 paint = saturate( i.Varyings.Weights.rgb );
		float amplitude = lerp( WaterRoughnessMin, WaterRoughnessMax, paint.r );
		float2 viewSlope = i.View.xy / max( 0.25 + abs( i.View.z ), 0.25 );
		float2 baseUv = (i.Position.xy + viewSlope * (0.5 - WaterPlaneOffset)) / 30;
		float2 scale = max( WaveScale, 0.001 );
		float angle = WaterInitialDirection;
		float2 normal = 0, phase = 0, displacement = 0;
		for ( int n = 0; n < WaveIterations; n++ )
		{
			float t = n / max( float( WaveIterations - 1 ), 1 );
			float weight = lerp( lerp( LowFreqWeight, MedFreqWeight, saturate( t * 2 ) ), HighFreqWeight * amplitude, saturate( t * 2 - 1 ) );
			float2 scroll = float2( sin( angle ), cos( angle ) ) * i.Time * WavesSpeed * 0.5 * rsqrt( scale );
			float2 uv = scroll + (baseUv + 3 * displacement + phase) / scale;
			float3 wave = i.Sample( WavesNormalHeight, uv ).rgb - 0.5;
			float2 strength = min( 1, scale.yx / scale ) * weight * 0.2;
			displacement -= viewSlope * wave.b * weight * length( scale ) * 0.01 * WavesHeightOffset * amplitude;
			float2 shift = wave.rg * strength * WavesSharpness * WavesPhaseOffset;
			float2 bent = scroll + (baseUv + 3 * displacement + phase) / scale + shift;
			normal += (i.Sample( WavesNormalHeight, bent ).rg - 0.5) * strength;
			phase += shift * scale;
			scale = max( scale * WavesPhaseOffset, 0.001 );
			angle += 3.5 / (n + 1);
		}

		float foamAmount = lerp( FoamMin, FoamMax, paint.g );
		float2 foamUv = i.Position.xy / max( FoamScale, 0.001 ) + phase * FoamWobble * 0.05;
		float foam = saturate( i.Sample( Foam, foamUv ).a + foamAmount - 1 );
		float debrisAmount = lerp( DebrisMin, DebrisMax, paint.b );
		float2 debrisUv = i.Position.xy / max( DebrisScale, 0.001 ) + phase * DebrisWobble * 0.1;
		float4 debris = i.Sample( Debris, debrisUv );
		float debrisMask = saturate( (debris.a + debrisAmount - 1) * DebrisEdgeSharpness );
		float2 debrisNormal = (i.Sample( DebrisNormal, debrisUv ).rg - 0.5) * float2( 1, -1 );
		float2 surfaceNormal = lerp( normal * amplitude * WavesNormalStrength, debrisNormal * DebrisNormalStrength, debrisMask );
		o.Normal = normalize( float3( surfaceNormal, 1 ) );
		o.Roughness = saturate( 1 - Glossiness );
		o.SpecularScale = Reflectance / 0.04;

		float depth = clamp( dot( i.ScenePosition - i.Position, i.CameraDirection ) * 0.01, 0, WaterMaxDepth );
		float3 decay = exp( (WaterDecayColor - 1) * WaterDecayStrength * depth );
		float fog = 1 - exp( -depth * WaterFogStrength );
		float3 body = SrgbGammaToLinear( WaterFogColor ) * decay;
		o.Albedo = lerp( lerp( body * fog, SrgbGammaToLinear( FoamColor ), foam ), debris.rgb * SrgbGammaToLinear( DebrisTint ), debrisMask );
		if ( Refraction )
		{
			float2 offset = float2( dot( surfaceNormal, float2( -i.View.y, i.View.x ) ), dot( surfaceNormal, i.View.xy ) );
			float2 screen = saturate( i.ScreenUv + offset * min( RefractionLimit, depth ) );
			float3 background = Background.SampleLevel( ClampSampler, screen * i.FrameBufferUvScale, 0 ).rgb;
			float3 refracted = pow( max( background, 0 ), 1.1 ) * UnderwaterDarkening;
			o.Emission = refracted * decay * (1 - fog) * (1 - foam) * (1 - debrisMask);
		}
		o.Opacity = 1;
		return float2( foam, debrisMask );
	}

	public void Evaluate( SurfaceInput<Varyings> i, inout SurfaceOutput o )
	{
		EvaluateWater( i, o );
	}

	public float4 Shade<L : ISurfaceLighting>( SurfaceInput<Varyings> i, L lighting, inout SurfaceOutput o )
	{
		i.ScenePosition = lighting.ScenePosition( i.ScreenPosition.xy );
		float2 cover = EvaluateWater( i, o );
		o = lighting.ApplyDecals( o );
		SurfaceLight light = lighting.LightMaterial( o );
		float3 color;
		if ( ReflectionType > 0 )
		{
			light.IndirectSpecular = 0;
			float3 ray = reflect( -i.View, o.Normal );
			float3 reflection = i.SampleLevel( LowEndCubeMap, ray, sqrt( o.Roughness ) * 6, ClampSampler ).rgb;
			reflection *= dot( light.IndirectDiffuse, float3( 0.2125, 0.7154, 0.0721 ) ) * EnvironmentMapBrightness * LowEndCubeMapIntensity;
			if ( ReflectionType == 2 )
			{
				float4 screen = lighting.ScreenReflection( o.Roughness );
				reflection = lerp( reflection, screen.rgb * SSRBrightness, saturate( screen.a ) );
			}
			float baseReflectance = lerp( Reflectance, DebrisReflectance, cover.y );
			float grazing = pow( 1 - saturate( dot( i.View, o.Normal ) ), FresnelExponent );
			float visibility = 1 - saturate( cover.x + cover.y ) * 0.75 - cover.x * 2;
			color = lerp( light.Color( o ), reflection, saturate( lerp( baseReflectance, 1, grazing ) * visibility * 1.5 ) );
		}
		else
		{
			color = light.Color( o );
		}
		if ( lighting.FogEnabled() ) color = lighting.VolumetricFog( lighting.Fog( color ) );
		return float4( color, o.Opacity );
	}
}
