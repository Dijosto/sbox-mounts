import sbox.surface.v1;
#include "blend.slangh"

[VertexLayout( VertexLayout.Common ), Stream( Stream.VertexPaintBlend ), ShaderFlag( "SupportsLightmapping" ), ShaderFlag( "NeedsLightProbe" )]
public struct EnvironmentBlend : ISurface
{
	typealias Varyings = BlendPaint;

	[Srgb] Texture2D Color1;
	[Srgb] Texture2D Color2;
	[Srgb] Texture2D Color3;
	Texture2D Normal1;
	Texture2D Normal2;
	Texture2D Normal3;
	Texture2D Height1;
	Texture2D Height2;
	Texture2D Height3;
	float2 TexCoordScale1 = 1;
	float2 TexCoordScale2 = 1;
	float2 TexCoordScale3 = 1;
	float2 TexCoordCenter1 = 0.5;
	float2 TexCoordCenter2 = 0.5;
	float2 TexCoordCenter3 = 0.5;
	float2 TexCoordOffset1;
	float2 TexCoordOffset2;
	float2 TexCoordOffset3;
	float TexCoordRotation1;
	float TexCoordRotation2;
	float TexCoordRotation3;
	float HeightMapScale1 = 1;
	float HeightMapScale2 = 1;
	float HeightMapScale3 = 1;
	float HeightMapZeroPoint1 = 0.5;
	float HeightMapZeroPoint2 = 0.5;
	float HeightMapZeroPoint3 = 0.5;
	float BlendSoftness2;
	float BlendSoftness3;
	bool Metalness1;
	bool Metalness2;
	bool Metalness3;
	[Color] float3 ColorTint = 1;
	[Feature, ParameterKey( "EnableLayer_3" )] bool ThirdLayer;
	[Feature, ParameterKey( "UseNewBlending" )] bool SignedHeightScale;
	[Feature, AlphaTest] bool AlphaTest;
	float AlphaTestReference = 0.5;

	static float2 LayerUv( float2 uv, float2 scale, float2 center, float2 offset, float rotation )
	{
		float s, c;
		sincos( radians( rotation ), s, c );
		float2 p = ( uv - center ) * scale;
		return float2( c*p.x - s*p.y, s*p.x + c*p.y ) + center + offset;
	}

	float Weight( float paint, float softness, float2 heights, float2 scale, float2 zero )
	{
		float2 span = SignedHeightScale ? abs( scale + softness * sign( scale ) ) : scale + softness;
		float bottom = -zero.x * span.x - ( 1 - zero.y ) * span.y - softness;
		float top = ( 1 - zero.x ) * span.x + zero.y * span.y;
		float2 levels = heights * float2( span.x, SignedHeightScale ? abs( scale.y - softness ) : scale.y - softness );
		levels.y += lerp( bottom, top, paint );
		float2 weights = max( levels - max( levels.x, levels.y ) + softness, 0 );
		return weights.y / ( weights.x + weights.y + 0.001 );
	}

	public void Evaluate( SurfaceInput<Varyings> i, inout SurfaceOutput o )
	{
		float2 uv1 = LayerUv( i.Uv, TexCoordScale1, TexCoordCenter1, TexCoordOffset1, TexCoordRotation1 );
		float2 uv2 = LayerUv( i.Uv, TexCoordScale2, TexCoordCenter2, TexCoordOffset2, TexCoordRotation2 );
		float4 h1 = i.Sample( Height1, uv1 );
		float4 h2 = i.Sample( Height2, uv2 );
		float4 paint = i.Varyings.Weights;
		float softness = ThirdLayer ? lerp( paint.x < 0.001 ? BlendSoftness3 : BlendSoftness2, BlendSoftness3, paint.y ) : BlendSoftness2;
		softness = clamp( softness + paint.w, 0.001, 1 );
		float2 zero = float2( HeightMapZeroPoint1, HeightMapZeroPoint2 );
		float2 heights = float2( h1.r, h2.r ) - zero;
		float w = Weight( paint.x, softness, heights, float2( HeightMapScale1, HeightMapScale2 ), zero );
		float4 color = lerp( i.Sample( Color1, uv1 ), i.Sample( Color2, uv2 ), w );
		float3 normal = lerp( i.Sample( Normal1, uv1 ).rgb, i.Sample( Normal2, uv2 ).rgb, w );
		float metal = lerp( Metalness1 ? h1.a : 0, Metalness2 ? h2.a : 0, w );
		float ao = lerp( h1.b, h2.b, w );
		if ( ThirdLayer )
		{
			float2 uv3 = LayerUv( i.Uv, TexCoordScale3, TexCoordCenter3, TexCoordOffset3, TexCoordRotation3 );
			float4 h3 = i.Sample( Height3, uv3 );
			float w3 = Weight( paint.y, softness, float2( max( lerp( heights.x, heights.y, w ), heights.y ), h3.r - HeightMapZeroPoint3 ),
				float2( max( HeightMapScale1, HeightMapScale2 ), HeightMapScale3 ), float2( max( zero.x, zero.y ), HeightMapZeroPoint3 ) );
			color = lerp( color, i.Sample( Color3, uv3 ), w3 );
			normal = lerp( normal, i.Sample( Normal3, uv3 ).rgb, w3 );
			metal = lerp( metal, Metalness3 ? h3.a : 0, w3 );
			ao = lerp( ao, h3.b, w3 );
		}

		o.Albedo = color.rgb * ColorTint;
		o.Normal = i.NormalFromHemiOctahedron( normal.rg );
		o.Roughness = normal.b;
		o.Metalness = metal;
		o.AmbientOcclusion = AlphaTest ? ao : color.a;
		o.Opacity = AlphaTest ? color.a : 1;
		o.AlphaTestReference = AlphaTestReference;
	}
}
