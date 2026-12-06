import sbox.surface.v1;

[VertexLayout( VertexLayout.Common ), ShaderFlag( "NeedsLightProbe" )]
public struct XenFoliage : ISurface
{
	[Srgb, Opacity] Texture2D Color;
	Texture2D Normal;
	Texture2D MaskParameters;
	Texture2D SelfIllumFlowWaveform;

	[Feature] bool MetalnessTexture;
	[Feature] bool SelfIllum;
	[Feature, ParameterKey( "SelfIllumCustomFlowTimer" )] bool UseCustomFlowTimer;
	[Feature, AlphaTest] bool AlphaTest;
	[Feature, TwoSided] bool RenderBackfaces;
	[Feature, Blend( BlendMode.Alpha )] bool Translucent;
	[Color] float3 ColorTint = 1;
	[Color] float3 SelfIllumTint = 1;
	float2 TexCoordScale = 1;
	float2 TexCoordOffset;
	float SelfIllumBrightness;
	float SelfIllumOverallScale = 1;
	float SelfIllumFlowAmount;
	float SelfIllumFlowFrequency = 1;
	float SelfIllumFlowSpeed;
	float SelfIllumCustomFlowTimer;
	float AmbientOcclusionDirectDiffuse = 1;
	float AmbientOcclusionDirectSpecular = 1;
	float AlphaTestReference = 0.5;
	float AntiAliasedEdgeStrength = 1;

	public void Evaluate( SurfaceInput i, inout SurfaceOutput o )
	{
		float2 uv = i.Uv * TexCoordScale + TexCoordOffset;
		i.UvDdx *= TexCoordScale;
		i.UvDdy *= TexCoordScale;
		float4 color = i.Sample( Color, uv );
		float3 normal = i.Sample( Normal, uv ).rgb;
		float4 masks = i.Sample( MaskParameters, uv );

		o.Albedo = color.rgb * i.VertexTint.rgb * SrgbGammaToLinear( ColorTint );
		o.Normal = i.NormalFromHemiOctahedron( normal.rg );
		o.Roughness = normal.b;
		o.Metalness = MetalnessTexture ? color.a : 0;
		o.AmbientOcclusion = masks.a;
		o.AmbientOcclusionDirectDiffuse = AmbientOcclusionDirectDiffuse;
		o.AmbientOcclusionDirectSpecular = AmbientOcclusionDirectSpecular;
		o.Opacity = i.VertexTint.a * ( AlphaTest || Translucent ? color.a : 1 );
		o.AlphaTestReference = AlphaTestReference;
		o.AntiAliasedEdgeStrength = AntiAliasedEdgeStrength;
		o.OpacityUvScale = TexCoordScale;

		if ( SelfIllum )
		{
			float time = UseCustomFlowTimer ? SelfIllumCustomFlowTimer : i.Time;
			float phase = time * SelfIllumFlowSpeed + masks.b * exp2( SelfIllumFlowFrequency );
			float wave = i.Sample( SelfIllumFlowWaveform, float2( phase, 0 ) ).r;
			float intensity = SelfIllumOverallScale * exp2( SelfIllumBrightness ) * lerp( 1, wave, SelfIllumFlowAmount );
			o.Emission = SrgbGammaToLinear( SelfIllumTint ) * i.VertexTint.rgb * ( masks.r * intensity );
		}
	}
}
