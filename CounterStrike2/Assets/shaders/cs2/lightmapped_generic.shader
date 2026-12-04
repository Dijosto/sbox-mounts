import sbox.surface.v1;
#include "blend.slangh"

[VertexLayout( VertexLayout.Common ), Stream( Stream.VertexPaintBlend ), ShaderFlag( "SupportsLightmapping" )]
public struct LightmappedGeneric : ISurface
{
	typealias Varyings = BlendPaint;

	[Srgb, Opacity] Texture2D Color;
	Texture2D Layer1NormalRoughness;
	Texture2D Layer1AmbientOcclusion;
	[Srgb] Texture2D Layer2Color;
	Texture2D Layer2NormalRoughness;
	Texture2D Layer2AmbientOcclusion;
	Texture2D BlendModulation;
	Texture2D Layer1Detail;
	Texture2D Layer2Detail;
	[Feature, ParameterKey( "Detailtexture" ), Range( 0, 2 )] int DetailMode;
	float2 Layer1DetailScale = 4;
	float2 Layer2DetailScale = 4;
	float4 Layer1DetailTintAndBlend = 1;
	float4 Layer2DetailTintAndBlend = 1;
	[Feature] bool Layers;
	[Feature, Range( 0, 3 )] int FancyBlending;
	[Feature, AlphaTest] bool AlphaTest;
	[Feature, Blend( BlendMode.Alpha )] bool Translucent;
	float AlphaTestReference = 0.5;
	float OpacityScale = 1;
	[Color] float3 ColorTint = 1;
	[Color] float3 Layer1Tint = 1;
	[Color] float3 Layer2Tint = 1;
	[Color] float3 LayerBorderTint = 1;
	float ModelTintAmount = 1;
	float Metalness;
	float BlendSoftness = 0.5;
	float LayerBorderOffset;
	float LayerBorderSoftness = 0.5;
	float LayerBorderStrength;
	float BevelBlendWidth = 4;
	float BevelBlendSharpness = 2;
	float BevelBlendStrength;

	public void Evaluate( SurfaceInput<Varyings> i, inout SurfaceOutput o )
	{
		float2 uv = i.Uv;
		float4 color = i.Sample( Color, uv );
		color.rgb *= Layer1Tint;
		float3 normalRoughness = i.Sample( Layer1NormalRoughness, uv ).rgb;
		float ao = i.Sample( Layer1AmbientOcclusion, uv ).r;
		float weight = 0;
		float3 bevelContribution = 0;
		if ( Layers )
		{
			float paint = i.Varyings.Weights.r;
			weight = paint;
			if ( FancyBlending > 0 )
			{
				float4 modulation = i.Sample( BlendModulation, uv );
				float mask = FancyBlending == 3 ? modulation.a : modulation.g;
				weight = LayerWeight( paint, mask, FancyBlending == 1 ? modulation.r : BlendSoftness );
				if ( FancyBlending > 1 )
				{
					float edge = LayerWeight( saturate( paint + LayerBorderOffset ), mask, LayerBorderSoftness );
					color.rgb *= lerp( 1.0, LayerBorderTint, ( 1.0 - abs( 2.0 * edge - 1.0 ) ) * LayerBorderStrength );
					float profile = LayerWeight( paint, mask, BlendSoftness * BevelBlendWidth );
					float3 displaced = i.PositionFromOrigin + i.Normal * ( profile * BevelBlendStrength );
					float3 face = cross( ddx_fine( displaced ), ddy_fine( displaced ) );
					float orientation = dot( face, i.Normal ) < 0.0 ? -1.0 : 1.0;
					float amount = saturate( ( 1.0 - abs( 2.0 * profile - 1.0 ) ) * BevelBlendSharpness );
					bevelContribution = face * ( orientation * amount * rsqrt( max( dot( face, face ), 1e-20 ) ) );
				}
			}
			float4 second = i.Sample( Layer2Color, uv );
			second.rgb *= Layer2Tint;
			color = lerp( color, second, weight );
			normalRoughness = lerp( normalRoughness, i.Sample( Layer2NormalRoughness, uv ).rgb, weight );
			ao = lerp( ao, i.Sample( Layer2AmbientOcclusion, uv ).r, weight );
		}

		if ( DetailMode > 0 )
		{
			float3 detail = i.Sample( Layer1Detail, uv * Layer1DetailScale ).rgb * Layer1DetailTintAndBlend.rgb;
			float strength = Layer1DetailTintAndBlend.a;
			if ( DetailMode == 2 && Layers )
			{
				float3 second = i.Sample( Layer2Detail, uv * Layer2DetailScale ).rgb * Layer2DetailTintAndBlend.rgb;
				detail = lerp( detail, second, weight );
				strength = lerp( strength, Layer2DetailTintAndBlend.a, weight );
			}
			color.rgb *= lerp( 1.0, 2.0 * detail, strength );
		}

		o.Albedo = color.rgb * ColorTint * lerp( 1.0, i.VertexTint.rgb, ModelTintAmount );
		o.Normal = i.NormalFromHemiOctahedron( normalRoughness.rg );
		if ( Layers && FancyBlending > 1 ) o.Normal = normalize( o.Normal + bevelContribution );
		o.Roughness = normalRoughness.b;
		o.Metalness = Metalness;
		o.AmbientOcclusion = ao;
		o.Opacity = AlphaTest || Translucent ? color.a * OpacityScale : 1.0;
		o.AlphaTestReference = AlphaTestReference;
	}
}
