import sbox.surface.v1;

#include "blend.slangh"

public struct BlendPaint
{
	public float4 Weights : TEXCOORD4;
	public float4 Tint : COLOR0;
}

[VertexLayout( VertexLayout.Common ), Stream( Stream.VertexPaintBlend ), StreamWhen( Stream.Color, PaintVertexColors ), ShaderFlag( "SupportsLightmapping" )]
public struct Cs2SimpleTwoWayBlend : ISurface
{
	typealias Varyings = BlendPaint;

	[Srgb] Texture2D ColorA;
	[Srgb] Texture2D ColorB;
	Texture2D NormalA;
	Texture2D NormalB;
	Texture2D Mask;
	Texture2D TintMask;
	[Feature] bool EnableTintMasks;
	[Feature] bool EnableAmbientOcclusion;
	[Feature] bool PaintVertexColors;
	[Color] float3 ColorTint = 1;
	float ModelTintAmount = 1;
	float2 TexCoordScale = 1;
	float2 TexCoordOffset;
	float2 TexCoordScale2 = 1;
	float MetalnessA;
	float MetalnessB;

	public void Vertex( inout WorldVertexInput v, inout BlendPaint paint )
	{
		if ( !PaintVertexColors || !any( paint.Tint ) ) paint.Tint = 1;
	}

	public void Evaluate( SurfaceInput<Varyings> i, inout SurfaceOutput o )
	{
		float2 uv = i.Uv * TexCoordScale + TexCoordOffset;
		float2 uvB = uv * TexCoordScale2;
		float4 paint = i.Varyings.Weights;
		float softness = max( paint.a, 0.1 );
		float weight = LayerWeight( paint.r, i.Sample( Mask, uvB ).r, softness );

		float4 a = i.Sample( ColorA, uv );
		float4 b = i.Sample( ColorB, uvB );
		float3 tint = ColorTint * lerp( 1.0, i.VertexTint.rgb, ModelTintAmount ) * i.Varyings.Tint.rgb;
		float2 tintMasks = EnableTintMasks ? i.Sample( TintMask, uv ).rg : float2( 1, 1 );
		o.Albedo = lerp( a.rgb * lerp( 1.0, tint, tintMasks.x ), b.rgb * lerp( 1.0, tint, tintMasks.y ), weight );

		float3 packedNormal = lerp( i.Sample( NormalA, uv ).rgb, i.Sample( NormalB, uvB ).rgb, weight );
		o.Normal = i.NormalFromHemiOctahedron( packedNormal.rg );
		o.Roughness = packedNormal.b;
		o.Metalness = lerp( MetalnessA, MetalnessB, weight );
		o.AmbientOcclusion = EnableAmbientOcclusion ? lerp( a.a, b.a, weight ) : 1.0;
	}
}
