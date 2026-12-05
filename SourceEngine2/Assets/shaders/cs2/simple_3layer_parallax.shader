import sbox.surface.v1;

[VertexLayout( VertexLayout.Common ), ShaderFlag( "SupportsLightmapping" ), ShaderFlag( "NeedsLightProbe" )]
public struct LayeredParallax : ISurface
{
	[Srgb] Texture2D Color;
	Texture2D Normal;
	Texture2D AmbientOcclusion;
	Texture2D TintMask;
	Texture2D Layer0Mask;
	[Srgb] Texture2D Layer1Color;
	[Srgb] Texture2D Layer2Color;
	TextureCube Layer2Cubemap;
	Texture2D TransmissiveMask;
	[Sampler( Filter.Trilinear, Address.Wrap )] SamplerState OcclusionSampler;
	[Sampler( Filter.Anisotropic, Address.Wrap, 8 )] SamplerState WrapSampler;
	[Sampler( Filter.Anisotropic, Address.Clamp, 8 )] SamplerState ClampSampler;
	int TextureAddressModeU;
	int TextureAddressModeV;
	[Feature, TwoSided] bool RenderBackfaces;
	[Feature] bool SecondLayerCubemap;
	[Feature] bool MetalnessTexture;
	[Feature] bool TransmissiveBackfaceNdotl;
	[Feature, ParameterKey( "TintMask" )] bool UseTintMask;
	[Color] float3 ColorTint = 1;
	float Metalness;
	float Layer1Offset;
	float Layer2Offset;
	float Layer1RefractionAmount;
	float Layer2RefractionAmount;
	float Layer1RoughnessBlurMin;
	float Layer1RoughnessBlurMax;
	float Layer2RoughnessBlurMin;
	float Layer2RoughnessBlurMax;
	float Layer1EmissiveLevel;
	float Layer2EmissiveLevel;
	float Layer2EmissiveFresnel;
	float3 Layer1EmissiveTint = 1;
	float3 Layer2EmissiveTint = 1;

	public void Evaluate( SurfaceInput i, inout SurfaceOutput o )
	{
		if ( TextureAddressModeU == 2 && TextureAddressModeV == 2 )
			EvaluateLayers( i, o, ClampSampler );
		else
			EvaluateLayers( i, o, WrapSampler );
	}

	void EvaluateLayers( SurfaceInput i, inout SurfaceOutput o, SamplerState filtering )
	{
		float4 front = i.Sample( Color, i.Uv, filtering );
		float3 packed = i.Sample( Normal, i.Uv, filtering ).rgb;
		o.Normal = i.NormalFromHemiOctahedron( packed.rg );
		o.Roughness = packed.b;
		float facing = abs( dot( i.View, i.Normal ) );
		// Project the authored layer separation (world units) onto this mesh's UV gradients.
		float3 dx = ddx( i.PositionFromOrigin ), dy = ddy( i.PositionFromOrigin );
		float3 area = cross( dx, dy );
		float3 dual = area / max( dot( area, area ), 1e-12 );
		float2 slope = ( ddx( i.Uv ) * dot( cross( i.View, dy ), dual )
			+ ddy( i.Uv ) * dot( cross( dx, i.View ), dual ) ) / max( facing, 0.01 );
		float2 bump = float2( dot( o.Normal, i.TangentU ), dot( o.Normal, i.TangentV ) );
		float4 middle = i.SampleLevel( Layer1Color, i.Uv + slope * Layer1Offset + bump * Layer1RefractionAmount,
			i.MipLevel( Layer1Color ) + lerp( Layer1RoughnessBlurMin, Layer1RoughnessBlurMax, packed.b ), filtering );
		float backBlur = lerp( Layer2RoughnessBlurMin, Layer2RoughnessBlurMax, packed.b );
		float3 back = i.SampleLevel( Layer2Color, i.Uv + slope * Layer2Offset + bump * Layer2RefractionAmount,
			i.MipLevel( Layer2Color ) + backBlur, filtering ).rgb;

		float frontMask = i.Sample( Layer0Mask, i.Uv, filtering ).r;
		float tintMask = UseTintMask ? i.Sample( TintMask, i.Uv, filtering ).r : 1;
		float3 tint = lerp( 1, SrgbGammaToLinear( ColorTint ) * i.VertexTint.rgb, tintMask );
		o.Albedo = lerp( lerp( back, middle.rgb, middle.a ), front.rgb, frontMask ) * tint;
		float3 backEmission = back * Layer2EmissiveTint * Layer2EmissiveLevel * pow( saturate( facing ), Layer2EmissiveFresnel );
		if ( SecondLayerCubemap )
			backEmission *= i.SampleLevel( Layer2Cubemap, -i.View + float3( bump * Layer2RefractionAmount, 0 ), backBlur ).rgb;
		o.Emission = tint * (1 - frontMask) * lerp( backEmission, middle.rgb * Layer1EmissiveTint * Layer1EmissiveLevel, middle.a );
		o.Metalness = ( MetalnessTexture ? front.a : Metalness ) * frontMask;
		o.AmbientOcclusion = i.Sample( AmbientOcclusion, i.Uv, OcclusionSampler ).r;
		if ( TransmissiveBackfaceNdotl )
		{
			o.BackfaceTransmission = true;
			o.Transmission = o.Albedo * i.Sample( TransmissiveMask, i.Uv, filtering ).r;
		}
	}
}
