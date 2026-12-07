import sbox.surface.v1;

public struct LayerPaint
{
	public float4 Blend : TEXCOORD4;
	public float4 Edge : TEXCOORD5;
}

[VertexLayout( VertexLayout.Common ), Stream( Stream.VertexPaintBlend ), Stream( Stream.VertexPaintTint ),
	ShaderFlag( "SupportsLightmapping" ), ShaderFlag( "NeedsLightProbe" )]
public struct SimpleBlendToTriplanar : ISurface
{
	typealias Varyings = LayerPaint;

	[Srgb] Texture2D ColorA;
	[Srgb] Texture2D ColorB;
	Texture2D NormalA;
	Texture2D NormalB;
	Texture2D Mask;
	Texture2D TriplanarMask;
	[Feature] bool MaskUsesTriplanarBlending;
	float TriplanarScale = 1;
	float2 TexCoordScale = 1;
	float2 TexCoordOffset;
	float2 TexCoordScrollSpeed;
	float MetalnessA;
	float MetalnessB;
	float FadeExponent = 1;
	bool FogEnabled = true;

	public void Vertex( inout WorldVertexInput v, inout LayerPaint paint )
	{
		paint.Edge.x = max( 0.5 * paint.Edge.x, 0.1 );
	}

	void Project( SurfaceInput<LayerPaint> i, float2 uv, float2 dx, float2 dy, float weight, float3 axisU, float3 axisV,
		inout float4 color, inout float3 normal, inout float roughness, inout float mask )
	{
		if ( weight <= 0 ) return;
		color += weight * i.SampleGrad( ColorB, uv, dx, dy );
		float4 packed = i.SampleGrad( NormalB, uv, dx, dy );
		float2 xy = float2( packed.r + packed.g - 256.0 / 255.0, packed.r - packed.g );
		float3 detail = normalize( float3( xy, 1.0 - abs( xy.x ) - abs( xy.y ) ) );
		normal += weight * ( detail.x * axisU + detail.y * axisV );
		roughness += weight * packed.b;
		if ( MaskUsesTriplanarBlending )
			mask += weight * i.SampleGrad( TriplanarMask, uv, dx, dy ).r;
	}

	public void Evaluate( SurfaceInput<LayerPaint> i, inout SurfaceOutput o )
	{
		float2 uv = i.Uv * TexCoordScale + TexCoordOffset + i.Time * TexCoordScrollSpeed;
		float2 dx = i.UvDdx * TexCoordScale, dy = i.UvDdy * TexCoordScale;
		float3 pos = i.Position / TriplanarScale;
		float3 px = ddx( i.PositionFromOrigin ) / TriplanarScale, py = ddy( i.PositionFromOrigin ) / TriplanarScale;
		float3 weights = pow( abs( i.Normal ), 16.0 );
		weights /= dot( weights, float3( 1, 1, 1 ) );

		float4 projectedColor = 0;
		float3 projectedNormal = i.Normal;
		float projectedRoughness = 0;
		float mask = MaskUsesTriplanarBlending ? 0 : i.SampleGrad( Mask, uv, dx, dy ).r;
		Project( i, -pos.yz, -px.yz, -py.yz, weights.x, float3( -1, 0, 0 ), float3( 0, 0, 1 ), projectedColor, projectedNormal, projectedRoughness, mask );
		Project( i, pos.xz, px.xz, py.xz, weights.y, float3( 1, 0, 0 ), float3( 0, 0, -1 ), projectedColor, projectedNormal, projectedRoughness, mask );
		Project( i, pos.xy, px.xy, py.xy, weights.z, float3( 1, 0, 0 ), float3( 0, -1, 0 ), projectedColor, projectedNormal, projectedRoughness, mask );

		float edge = i.Varyings.Edge.x;
		float blend = smoothstep( saturate( mask - edge ), saturate( mask + edge ), i.Varyings.Blend.x );
		float4 color = lerp( i.SampleGrad( ColorA, uv, dx, dy ), projectedColor, blend );
		float4 normal = i.SampleGrad( NormalA, uv, dx, dy );
		o.Albedo = color.rgb;
		o.AmbientOcclusion = color.a;
		o.Normal = normalize( lerp( i.NormalFromHemiOctahedron( normal.rg ), normalize( projectedNormal ), blend ) );
		o.Roughness = lerp( normal.b, projectedRoughness, blend );
		o.Metalness = lerp( MetalnessA, MetalnessB, blend );
		o.Opacity = pow( i.VertexTint.a, FadeExponent );
		o.Fog = FogEnabled;
	}
}
