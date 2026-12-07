import sbox.surface.v1;

public struct CiliaVaryings
{
	public float3 Glow;
}

[VertexLayout( VertexLayout.Common ), ShaderFlag( "NeedsLightProbe" )]
public struct Cilia : ISurface
{
	typealias Varyings = CiliaVaryings;

	[Srgb] Texture2D ColorA;
	Texture2D NormalA;
	float MetalnessA;
	float2 TexCoordScale = 1;
	float2 TexCoordOffset;
	float2 TexCoordScrollSpeed;
	float FadeExponent = 1;
	float3 XenGlowColor = float3( 0.1, 0.2, 0.5 );
	float XenGlowPower = 0.2;
	float XenTipFalloff = 8;
	float XenTipStrength = 3;
	bool FogEnabled = true;

	public void Vertex( inout WorldVertexInput v, inout CiliaVaryings output )
	{
		float3 p = v.Position + v.Normal * 4;
		float t = v.Time;
		float tip = 1 - v.Uv.y;
		float tipSquared = tip * tip;
		float sharedPhase = dot( p, float3( 0.052, 0.1, 0.2 ) ) + 5 * v.Uv.y;

		float3 slowPhase = float3( p.z * 0.02 + p.x * 0.2, p.x * 0.12 + p.y * 0.1, p.y * 0.5 + p.z * 0.15 );
		float3 slowDetail = float3( p.y * 0.1 + p.x * 0.03, p.x * 0.052 + p.y * 0.02, p.z * 0.022 );
		float3 slow = sin( slowPhase + t * float3( 1, 0.3, 0.2 ) )
			+ 1.5 * sin( slowDetail + t * float3( 0.2, 1.3, 0.1 ) ) + sin( sharedPhase + 2.2 * t );

		float3 fastPhase = float3( p.y * 0.02 + p.x * 0.2, p.z * 0.12 + p.y * 0.1, p.x * 0.32 + p.z * 0.1 );
		float3 fastDetail = float3( slowDetail.x, p.z * 0.052 + p.y * 0.02, p.x * 0.2 + p.z * 0.1 );
		float3 fast = sin( fastPhase + t * float3( 8, 7, 4 ) )
			+ 1.5 * sin( fastDetail + t * float3( 5, 6, 3 ) ) + sin( sharedPhase + 19.8 * t );

		float3 offset = slow * float3( 1, 1, 0.5 ) * tipSquared + fast * ( 0.25 * tip );
		v.Position += offset;

		float tipGlow = XenTipStrength * saturate( 1 - length( offset ) * 0.25 ) * pow( tipSquared, XenTipFalloff );
		float pulse = 0.8 + 0.5 * sin( 2 * t + 16 * tipSquared );
		output.Glow = XenGlowColor * ( tipGlow + 0.5 * XenGlowPower * tipSquared * pulse );
	}

	public void Evaluate( SurfaceInput<CiliaVaryings> i, inout SurfaceOutput o )
	{
		float2 uv = i.Uv * TexCoordScale + TexCoordOffset + i.Time * TexCoordScrollSpeed;
		float2 dx = i.UvDdx * TexCoordScale, dy = i.UvDdy * TexCoordScale;
		float4 color = i.SampleGrad( ColorA, uv, dx, dy );
		float4 normal = i.SampleGrad( NormalA, uv, dx, dy );
		o.Albedo = color.rgb;
		o.AmbientOcclusion = color.a;
		o.Normal = i.NormalFromHemiOctahedron( normal.rg );
		o.Roughness = normal.b;
		o.Metalness = MetalnessA;
		o.Emission = i.Varyings.Glow;
		o.Opacity = pow( i.VertexTint.a, FadeExponent );
		o.Fog = FogEnabled;
	}
}
