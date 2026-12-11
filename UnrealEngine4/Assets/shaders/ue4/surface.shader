// An Unreal material's surface: each input reads one channel of whichever texture the material's master packs it in.
import sbox.surface.v1;

// What a mesh's vertices are painted with: masks for a material to read, not a colour of its own.
public struct UnrealPaint
{
	public float4 Color : COLOR0;
}

[Features( FeatureSet.Sbox ), VertexLayout( VertexLayout.Standard ), Stream( Stream.Color )]
public struct UnrealSurface : ISurface
{
	typealias Varyings = UnrealPaint;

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
	Texture2D VaryTexture;

	// A second layer of surface, with pictures of its own, lying over the first where the mesh's vertices are
	// painted for it; a map of heights may say which of the first layer's bumps it reaches last.
	Texture2D Color2Texture;
	Texture2D Normal2Texture;
	Texture2D Roughness2Texture;
	Texture2D LayerMapTexture;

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
	float2 VaryUse;
	float2 Color2Use;
	float2 Normal2Use;
	float2 Roughness2Use;
	float2 LayerMapUse;

	float AlphaReference = 0.3333;
	float Unlit;
	float Additive;
	float3 Tint = 1;
	float OpacityValue = 1;
	// Light given off all over, by a surface with no picture of it.
	float3 Shine = 0;
	float FacingFade;
	float RoughnessValue = 0.5;
	float MetalnessValue = 0;
	float3 EmissionScale = 1;

	// How many times the surface's textures repeat across its uv, and the coat's colour and roughness.
	float2 UvScale = 1;

	// How far the surface's textures run across it each second, as flowing water's do.
	float2 UvScroll = 0;
	// How much of its normal map's relief the first layer keeps.
	float NormalStrength = 1;
	float3 BlendTint = 1;
	float BlendRoughness = 1;
	float2 BlendScale = 1;

	// Whether there is a second layer; its tint, how many times its textures repeat, and how its paint is read:
	// what is added to the paint, the range it is spread over, and whether the map of heights is turned over.
	float Layered;
	float3 Tint2 = 1;
	float2 UvScale2 = 1;
	float3 LayerShape = float3( 0, 1, 0 );

	// Whether the second layer lies where the paint is least, and whether the vertices' colour shades the surface.
	float4 LayerPaint;
	// Where the second layer lies when not by the vertices' alpha: 1 by their red, 2 on what faces up, as
	// (amount, offset, sharpness) shape it.
	float3 LayerSlope = float3( 1, 0, 1 );

	// How much more or less than its picture each layer's colour is saturated.
	float Saturation;
	float Saturation2;

	// A colour the whole surface is washed toward, and how far.
	// A colour the surface is multiplied by that changes across the world: from one colour to another as a picture
	// laid over the ground says, repeating every so far.
	float3 VaryLow = 1;
	float3 VaryHigh = 1;
	float VaryLength = 1000;
	float3 Wash = 1;
	float WashAmount = 0;

	float4 Read( SurfaceInput<Varyings> i, MaterialTexture2D texture, float2 use )
	{
		float4 texel = i.Sample( texture, i.Uv * UvScale + i.Time * UvScroll );
		if ( use.x > 1.5 ) texel.rgb = SrgbGammaToLinear( texel.rgb );
		return texel;
	}

	float Channel( SurfaceInput<Varyings> i, MaterialTexture2D texture, float2 use )
	{
		return Read( i, texture, use )[int( use.y )];
	}

	public void Evaluate( SurfaceInput<Varyings> i, inout SurfaceOutput o )
	{
		float4 color = ColorUse.x > 0 ? Read( i, ColorTexture, ColorUse ) : float4( 1, 1, 1, 1 );
		color.rgb = lerp( dot( color.rgb, float3( 0.3, 0.59, 0.11 ) ), color.rgb, 1 + Saturation );

		// How far the second layer lies over the first here: the paint of the mesh's vertices, and where a map of
		// heights is given, soonest where it stands highest.
		float layer = 0;
		float2 uv2 = i.Uv * UvScale2;
		// A second layer laid over the world rather than the mesh repeats every so far across the ground.
		if ( LayerPaint.w > 0 ) uv2 = i.Position.xy / LayerPaint.w;
		if ( Layered > 0 )
		{
			float paint = LayerPaint.z > 0.5 ? i.Varyings.Color.r : i.Varyings.Color.a;
			if ( LayerPaint.x > 0 ) paint = 1 - paint;
			layer = saturate( ( paint + LayerShape.x - 0.5 ) / max( LayerShape.y, 0.01 ) + 0.5 );
			if ( LayerPaint.z > 1.5 ) layer = pow( saturate( normalize( i.Normal ).z * LayerSlope.x + LayerSlope.y ), max( LayerSlope.z, 0.01 ) );
			if ( LayerMapUse.x > 0 )
			{
				float height = i.Sample( LayerMapTexture, i.Uv * UvScale )[int( LayerMapUse.y )];
				if ( LayerShape.z > 0 ) height = 1 - height;
				layer = saturate( height - 1 + 2 * layer );
			}
			float3 second = float3( 1, 1, 1 );
			if ( Color2Use.x > 0 )
			{
				second = i.Sample( Color2Texture, uv2 ).rgb;
				if ( Color2Use.x > 1.5 ) second = SrgbGammaToLinear( second );
			}
			second = lerp( dot( second, float3( 0.3, 0.59, 0.11 ) ), second, 1 + Saturation2 ) * Tint2;
			o.Albedo = lerp( color.rgb * Tint, second, layer ) * i.VertexTint.rgb;
			if ( LayerPaint.y > 0 ) o.Albedo *= i.Varyings.Color.rgb;
		}
		else
		{
			o.Albedo = lerp( color.rgb * Tint, Wash, WashAmount ) * i.VertexTint.rgb;
		}
		o.AlphaTestReference = AlphaReference;
		o.Opacity = OpacityUse.x > 0 ? Channel( i, OpacityTexture, OpacityUse ) : OpacityValue;
		// A glow fades where its surface turns away from the eye: a shaft of light has no edge.
		if ( FacingFade > 0 ) o.Opacity *= pow( saturate( abs( dot( normalize( i.Normal ), normalize( i.View ) ) ) ), FacingFade );
		o.Additive = Additive > 0;

		// Unreal's normal maps keep X and Y, with green pointing down the texture.
		if ( NormalUse.x > 0 || ( Layered > 0 && Normal2Use.x > 0 ) )
		{
			float3 normal = float3( 0, 0, 1 );
			if ( NormalUse.x > 0 ) normal = ComputeNormalFromRGTexture( i.Sample( NormalTexture, i.Uv * UvScale + i.Time * UvScroll ).xy );
			normal = normalize( float3( normal.xy * NormalStrength, normal.z ) );
			if ( Layered > 0 )
			{
				float3 over = float3( 0, 0, 1 );
				if ( Normal2Use.x > 0 ) over = ComputeNormalFromRGTexture( i.Sample( Normal2Texture, uv2 ).xy );
				normal = normalize( lerp( normal, over, layer ) );
			}
			o.Normal = TransformNormal( normal, i.Normal, i.TangentU, i.TangentV );
		}

		o.Roughness = RoughnessUse.x > 0 ? Channel( i, RoughnessTexture, RoughnessUse ) : RoughnessValue;
		if ( Layered > 0 && Roughness2Use.x > 0 ) o.Roughness = lerp( o.Roughness, i.Sample( Roughness2Texture, uv2 )[int( Roughness2Use.y )], layer );
		if ( VaryUse.x > 0 ) o.Albedo *= lerp( VaryLow, VaryHigh, i.Sample( VaryTexture, i.Position.xy / VaryLength )[int( VaryUse.y )] );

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

		o.Emission += Shine;

		if ( Unlit > 0 )
		{
			o.Emission += o.Albedo;
			o.Albedo = 0;
			o.AmbientOcclusion = 0;
		}
	}
}
