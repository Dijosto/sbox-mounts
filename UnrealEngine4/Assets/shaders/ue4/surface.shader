// An Unreal material's surface: each input reads one channel of whichever texture the material's master packs it in.
import sbox.surface.v1;

[Features( FeatureSet.Sbox ), VertexLayout( VertexLayout.Standard )]
public struct UnrealSurface : ISurface
{
	[Feature, AlphaTest] bool AlphaTest;
	[Feature, Blend( BlendMode.Alpha )] bool Translucent;
	[Feature, Blend( BlendMode.Additive )] bool AdditiveBlend;
	[Feature, TwoSided] bool RenderBackfaces;

	[InputDefault( Inputs.Color, 1, 1, 1, 1 )] Texture2D ColorTexture;
	Texture2D NormalTexture;
	Texture2D EmissionTexture;
	// Where the surface gives off its light, for one whose glow is kept as one channel of a packed map.
	Texture2D GlowTexture;
	Texture2D RoughnessTexture;
	Texture2D MetalnessTexture;
	Texture2D OcclusionTexture;
	Texture2D OpacityTexture;

	// A second coat laid over the first where a mask says, as grass lies over the rock of a hill.
	Texture2D BlendTexture;

	// For each input: whether a texture is bound (1, or 2 when it holds sRGB), and the channel read.
	float2 ColorUse;
	float2 NormalUse;
	float2 EmissionUse;
	float2 GlowUse;
	float2 RoughnessUse;
	float2 MetalnessUse;
	float2 OcclusionUse;
	float2 OpacityUse;
	float2 BlendUse;

	float AlphaReference = 0.3333;
	float Unlit;
	float Additive;
	float3 Tint = 1;
	float OpacityValue = 1;
	float RoughnessValue = 0.5;
	float MetalnessValue = 0;
	float3 EmissionScale = 1;

	// How many times the surface's textures repeat across its uv, and the coat's colour and roughness.
	float2 UvScale = 1;

	// How far the surface's textures run across it each second, as flowing water's do.
	float2 UvScroll = 0;
	float3 BlendTint = 1;
	float BlendRoughness = 1;
	float2 BlendScale = 1;

	// A colour the whole surface is washed toward, and how far.
	float3 Wash = 1;
	float WashAmount = 0;

	float4 Read( SurfaceInput i, MaterialTexture2D texture, float2 use )
	{
		float4 texel = i.Sample( texture, i.Uv * UvScale + i.Time * UvScroll );
		if ( use.x > 1.5 ) texel.rgb = SrgbGammaToLinear( texel.rgb );
		return texel;
	}

	float Channel( SurfaceInput i, MaterialTexture2D texture, float2 use )
	{
		return Read( i, texture, use )[int( use.y )];
	}

	public void Evaluate( SurfaceInput i, inout SurfaceOutput o )
	{
		float4 color = ColorUse.x > 0 ? Read( i, ColorTexture, ColorUse ) : float4( 1, 1, 1, 1 );
		o.Albedo = lerp( color.rgb * Tint, Wash, WashAmount ) * i.VertexTint.rgb;
		o.AlphaTestReference = AlphaReference;
		o.Opacity = OpacityUse.x > 0 ? Channel( i, OpacityTexture, OpacityUse ) : OpacityValue;
		o.Additive = Additive > 0;

		// Unreal's normal maps keep X and Y, with green pointing down the texture.
		if ( NormalUse.x > 0 )
		{
			float3 normal = ComputeNormalFromRGTexture( i.Sample( NormalTexture, i.Uv * UvScale + i.Time * UvScroll ).xy );
			o.Normal = TransformNormal( normal, i.Normal, i.TangentU, i.TangentV );
		}

		o.Roughness = RoughnessUse.x > 0 ? Channel( i, RoughnessTexture, RoughnessUse ) : RoughnessValue;
		if ( BlendUse.x > 0 )
		{
			// The mask is laid out over the whole surface, not repeated with its textures.
			float coat = saturate( i.Sample( BlendTexture, i.Uv * BlendScale + i.Time * UvScroll )[int( BlendUse.y )] );
			o.Albedo = lerp( o.Albedo, BlendTint * i.VertexTint.rgb, coat );
			o.Roughness = lerp( o.Roughness, BlendRoughness, coat );
		}
		o.Metalness = MetalnessUse.x > 0 ? Channel( i, MetalnessTexture, MetalnessUse ) : MetalnessValue;
		if ( OcclusionUse.x > 0 ) o.AmbientOcclusion = Channel( i, OcclusionTexture, OcclusionUse );
		if ( EmissionUse.x > 0 ) o.Emission = Read( i, EmissionTexture, EmissionUse ).rgb * EmissionScale;
		if ( GlowUse.x > 0 ) o.Emission = ( EmissionUse.x > 0 ? o.Emission : EmissionScale ) * i.Sample( GlowTexture, i.Uv * UvScale + i.Time * UvScroll )[int( GlowUse.y )];

		if ( Unlit > 0 )
		{
			o.Emission += o.Albedo;
			o.Albedo = 0;
			o.AmbientOcclusion = 0;
		}
	}
}
