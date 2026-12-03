
HEADER
{
	Description = "Cyberpunk 2077 multilayered material";
}

FEATURES
{
	#include "common/features.hlsl"
	Feature( F_CLEAR_COAT, 0..1, "Vehicle paint" );
}

MODES
{
	Forward();
	Depth( S_MODE_DEPTH );
	ToolsShadingComplexity( "tools_shading_complexity.shader" );
}

COMMON
{
	StaticCombo( S_RENDER_BACKFACES, F_RENDER_BACKFACES, Sys( ALL ) );
	#include "common/shared.hlsl"
}

struct VertexInput
{
	#include "common/vertexinput.hlsl"
};

struct PixelInput
{
	#include "common/pixelinput.hlsl"
};

VS
{
	#include "common/vertex.hlsl"

	PixelInput MainVs( VertexInput v )
	{
		PixelInput i = ProcessVertex( v );
		return FinalizeVertex( i );
	}
}

PS
{
	// Up to 8 tiled surface layers blended in order: layer 0 covers everything, each later layer is laid over the
	// result by its mask (an array slice per layer, slice k - 1 for layer k) times its opacity. Textures are uploaded
	// raw, see cyberpunk2077.shader for the sRGB and normal map conventions.
	CreateInputTexture2D( TextureLayerColor0, Linear, 8, "None", "_color", ",0/,0/0", Default4( 1, 1, 1, 1 ) );
	Texture2D g_tLayerColor0 < Channel( RGBA, Box( TextureLayerColor0 ), Linear ); OutputFormat( BC7 ); SrgbRead( false ); >;
	CreateInputTexture2D( TextureLayerNormal0, Linear, 8, "None", "_normal", ",0/,0/0", Default4( 0.5, 0.5, 1, 1 ) );
	Texture2D g_tLayerNormal0 < Channel( RGBA, Box( TextureLayerNormal0 ), Linear ); OutputFormat( BC7 ); SrgbRead( false ); >;
	CreateInputTexture2D( TextureLayerRoughness0, Linear, 8, "None", "_roughness", ",0/,0/0", Default4( 1, 1, 1, 1 ) );
	Texture2D g_tLayerRoughness0 < Channel( RGBA, Box( TextureLayerRoughness0 ), Linear ); OutputFormat( BC7 ); SrgbRead( false ); >;
	CreateInputTexture2D( TextureLayerMetalness0, Linear, 8, "None", "_metalness", ",0/,0/0", Default4( 0, 0, 0, 1 ) );
	Texture2D g_tLayerMetalness0 < Channel( RGBA, Box( TextureLayerMetalness0 ), Linear ); OutputFormat( BC7 ); SrgbRead( false ); >;
	CreateInputTexture2D( TextureLayerColor1, Linear, 8, "None", "_color", ",0/,0/0", Default4( 1, 1, 1, 1 ) );
	Texture2D g_tLayerColor1 < Channel( RGBA, Box( TextureLayerColor1 ), Linear ); OutputFormat( BC7 ); SrgbRead( false ); >;
	CreateInputTexture2D( TextureLayerNormal1, Linear, 8, "None", "_normal", ",0/,0/0", Default4( 0.5, 0.5, 1, 1 ) );
	Texture2D g_tLayerNormal1 < Channel( RGBA, Box( TextureLayerNormal1 ), Linear ); OutputFormat( BC7 ); SrgbRead( false ); >;
	CreateInputTexture2D( TextureLayerRoughness1, Linear, 8, "None", "_roughness", ",0/,0/0", Default4( 1, 1, 1, 1 ) );
	Texture2D g_tLayerRoughness1 < Channel( RGBA, Box( TextureLayerRoughness1 ), Linear ); OutputFormat( BC7 ); SrgbRead( false ); >;
	CreateInputTexture2D( TextureLayerMetalness1, Linear, 8, "None", "_metalness", ",0/,0/0", Default4( 0, 0, 0, 1 ) );
	Texture2D g_tLayerMetalness1 < Channel( RGBA, Box( TextureLayerMetalness1 ), Linear ); OutputFormat( BC7 ); SrgbRead( false ); >;
	CreateInputTexture2D( TextureLayerColor2, Linear, 8, "None", "_color", ",0/,0/0", Default4( 1, 1, 1, 1 ) );
	Texture2D g_tLayerColor2 < Channel( RGBA, Box( TextureLayerColor2 ), Linear ); OutputFormat( BC7 ); SrgbRead( false ); >;
	CreateInputTexture2D( TextureLayerNormal2, Linear, 8, "None", "_normal", ",0/,0/0", Default4( 0.5, 0.5, 1, 1 ) );
	Texture2D g_tLayerNormal2 < Channel( RGBA, Box( TextureLayerNormal2 ), Linear ); OutputFormat( BC7 ); SrgbRead( false ); >;
	CreateInputTexture2D( TextureLayerRoughness2, Linear, 8, "None", "_roughness", ",0/,0/0", Default4( 1, 1, 1, 1 ) );
	Texture2D g_tLayerRoughness2 < Channel( RGBA, Box( TextureLayerRoughness2 ), Linear ); OutputFormat( BC7 ); SrgbRead( false ); >;
	CreateInputTexture2D( TextureLayerMetalness2, Linear, 8, "None", "_metalness", ",0/,0/0", Default4( 0, 0, 0, 1 ) );
	Texture2D g_tLayerMetalness2 < Channel( RGBA, Box( TextureLayerMetalness2 ), Linear ); OutputFormat( BC7 ); SrgbRead( false ); >;
	CreateInputTexture2D( TextureLayerColor3, Linear, 8, "None", "_color", ",0/,0/0", Default4( 1, 1, 1, 1 ) );
	Texture2D g_tLayerColor3 < Channel( RGBA, Box( TextureLayerColor3 ), Linear ); OutputFormat( BC7 ); SrgbRead( false ); >;
	CreateInputTexture2D( TextureLayerNormal3, Linear, 8, "None", "_normal", ",0/,0/0", Default4( 0.5, 0.5, 1, 1 ) );
	Texture2D g_tLayerNormal3 < Channel( RGBA, Box( TextureLayerNormal3 ), Linear ); OutputFormat( BC7 ); SrgbRead( false ); >;
	CreateInputTexture2D( TextureLayerRoughness3, Linear, 8, "None", "_roughness", ",0/,0/0", Default4( 1, 1, 1, 1 ) );
	Texture2D g_tLayerRoughness3 < Channel( RGBA, Box( TextureLayerRoughness3 ), Linear ); OutputFormat( BC7 ); SrgbRead( false ); >;
	CreateInputTexture2D( TextureLayerMetalness3, Linear, 8, "None", "_metalness", ",0/,0/0", Default4( 0, 0, 0, 1 ) );
	Texture2D g_tLayerMetalness3 < Channel( RGBA, Box( TextureLayerMetalness3 ), Linear ); OutputFormat( BC7 ); SrgbRead( false ); >;
	CreateInputTexture2D( TextureLayerColor4, Linear, 8, "None", "_color", ",0/,0/0", Default4( 1, 1, 1, 1 ) );
	Texture2D g_tLayerColor4 < Channel( RGBA, Box( TextureLayerColor4 ), Linear ); OutputFormat( BC7 ); SrgbRead( false ); >;
	CreateInputTexture2D( TextureLayerNormal4, Linear, 8, "None", "_normal", ",0/,0/0", Default4( 0.5, 0.5, 1, 1 ) );
	Texture2D g_tLayerNormal4 < Channel( RGBA, Box( TextureLayerNormal4 ), Linear ); OutputFormat( BC7 ); SrgbRead( false ); >;
	CreateInputTexture2D( TextureLayerRoughness4, Linear, 8, "None", "_roughness", ",0/,0/0", Default4( 1, 1, 1, 1 ) );
	Texture2D g_tLayerRoughness4 < Channel( RGBA, Box( TextureLayerRoughness4 ), Linear ); OutputFormat( BC7 ); SrgbRead( false ); >;
	CreateInputTexture2D( TextureLayerMetalness4, Linear, 8, "None", "_metalness", ",0/,0/0", Default4( 0, 0, 0, 1 ) );
	Texture2D g_tLayerMetalness4 < Channel( RGBA, Box( TextureLayerMetalness4 ), Linear ); OutputFormat( BC7 ); SrgbRead( false ); >;
	CreateInputTexture2D( TextureLayerColor5, Linear, 8, "None", "_color", ",0/,0/0", Default4( 1, 1, 1, 1 ) );
	Texture2D g_tLayerColor5 < Channel( RGBA, Box( TextureLayerColor5 ), Linear ); OutputFormat( BC7 ); SrgbRead( false ); >;
	CreateInputTexture2D( TextureLayerNormal5, Linear, 8, "None", "_normal", ",0/,0/0", Default4( 0.5, 0.5, 1, 1 ) );
	Texture2D g_tLayerNormal5 < Channel( RGBA, Box( TextureLayerNormal5 ), Linear ); OutputFormat( BC7 ); SrgbRead( false ); >;
	CreateInputTexture2D( TextureLayerRoughness5, Linear, 8, "None", "_roughness", ",0/,0/0", Default4( 1, 1, 1, 1 ) );
	Texture2D g_tLayerRoughness5 < Channel( RGBA, Box( TextureLayerRoughness5 ), Linear ); OutputFormat( BC7 ); SrgbRead( false ); >;
	CreateInputTexture2D( TextureLayerMetalness5, Linear, 8, "None", "_metalness", ",0/,0/0", Default4( 0, 0, 0, 1 ) );
	Texture2D g_tLayerMetalness5 < Channel( RGBA, Box( TextureLayerMetalness5 ), Linear ); OutputFormat( BC7 ); SrgbRead( false ); >;
	CreateInputTexture2D( TextureLayerColor6, Linear, 8, "None", "_color", ",0/,0/0", Default4( 1, 1, 1, 1 ) );
	Texture2D g_tLayerColor6 < Channel( RGBA, Box( TextureLayerColor6 ), Linear ); OutputFormat( BC7 ); SrgbRead( false ); >;
	CreateInputTexture2D( TextureLayerNormal6, Linear, 8, "None", "_normal", ",0/,0/0", Default4( 0.5, 0.5, 1, 1 ) );
	Texture2D g_tLayerNormal6 < Channel( RGBA, Box( TextureLayerNormal6 ), Linear ); OutputFormat( BC7 ); SrgbRead( false ); >;
	CreateInputTexture2D( TextureLayerRoughness6, Linear, 8, "None", "_roughness", ",0/,0/0", Default4( 1, 1, 1, 1 ) );
	Texture2D g_tLayerRoughness6 < Channel( RGBA, Box( TextureLayerRoughness6 ), Linear ); OutputFormat( BC7 ); SrgbRead( false ); >;
	CreateInputTexture2D( TextureLayerMetalness6, Linear, 8, "None", "_metalness", ",0/,0/0", Default4( 0, 0, 0, 1 ) );
	Texture2D g_tLayerMetalness6 < Channel( RGBA, Box( TextureLayerMetalness6 ), Linear ); OutputFormat( BC7 ); SrgbRead( false ); >;
	CreateInputTexture2D( TextureLayerColor7, Linear, 8, "None", "_color", ",0/,0/0", Default4( 1, 1, 1, 1 ) );
	Texture2D g_tLayerColor7 < Channel( RGBA, Box( TextureLayerColor7 ), Linear ); OutputFormat( BC7 ); SrgbRead( false ); >;
	CreateInputTexture2D( TextureLayerNormal7, Linear, 8, "None", "_normal", ",0/,0/0", Default4( 0.5, 0.5, 1, 1 ) );
	Texture2D g_tLayerNormal7 < Channel( RGBA, Box( TextureLayerNormal7 ), Linear ); OutputFormat( BC7 ); SrgbRead( false ); >;
	CreateInputTexture2D( TextureLayerRoughness7, Linear, 8, "None", "_roughness", ",0/,0/0", Default4( 1, 1, 1, 1 ) );
	Texture2D g_tLayerRoughness7 < Channel( RGBA, Box( TextureLayerRoughness7 ), Linear ); OutputFormat( BC7 ); SrgbRead( false ); >;
	CreateInputTexture2D( TextureLayerMetalness7, Linear, 8, "None", "_metalness", ",0/,0/0", Default4( 0, 0, 0, 1 ) );
	Texture2D g_tLayerMetalness7 < Channel( RGBA, Box( TextureLayerMetalness7 ), Linear ); OutputFormat( BC7 ); SrgbRead( false ); >;
	CreateInputTexture2D( TextureMasks, Linear, 8, "None", "_mask", ",0/,0/0", Default4( 0, 0, 0, 0 ) );
	Texture2DArray g_tMasks < Channel( RGBA, Box( TextureMasks ), Linear ); OutputFormat( BC7 ); SrgbRead( false ); >;
	CreateInputTexture2D( TextureLayerMicroblend0, Linear, 8, "None", "_microblend", ",0/,0/0", Default4( 0.5, 0.5, 1, 1 ) );
	Texture2D g_tLayerMicroblend0 < Channel( RGBA, Box( TextureLayerMicroblend0 ), Linear ); OutputFormat( BC7 ); SrgbRead( false ); >;
	CreateInputTexture2D( TextureLayerMicroblend1, Linear, 8, "None", "_microblend", ",0/,0/0", Default4( 0.5, 0.5, 1, 1 ) );
	Texture2D g_tLayerMicroblend1 < Channel( RGBA, Box( TextureLayerMicroblend1 ), Linear ); OutputFormat( BC7 ); SrgbRead( false ); >;
	CreateInputTexture2D( TextureLayerMicroblend2, Linear, 8, "None", "_microblend", ",0/,0/0", Default4( 0.5, 0.5, 1, 1 ) );
	Texture2D g_tLayerMicroblend2 < Channel( RGBA, Box( TextureLayerMicroblend2 ), Linear ); OutputFormat( BC7 ); SrgbRead( false ); >;
	CreateInputTexture2D( TextureLayerMicroblend3, Linear, 8, "None", "_microblend", ",0/,0/0", Default4( 0.5, 0.5, 1, 1 ) );
	Texture2D g_tLayerMicroblend3 < Channel( RGBA, Box( TextureLayerMicroblend3 ), Linear ); OutputFormat( BC7 ); SrgbRead( false ); >;
	CreateInputTexture2D( TextureLayerMicroblend4, Linear, 8, "None", "_microblend", ",0/,0/0", Default4( 0.5, 0.5, 1, 1 ) );
	Texture2D g_tLayerMicroblend4 < Channel( RGBA, Box( TextureLayerMicroblend4 ), Linear ); OutputFormat( BC7 ); SrgbRead( false ); >;
	CreateInputTexture2D( TextureLayerMicroblend5, Linear, 8, "None", "_microblend", ",0/,0/0", Default4( 0.5, 0.5, 1, 1 ) );
	Texture2D g_tLayerMicroblend5 < Channel( RGBA, Box( TextureLayerMicroblend5 ), Linear ); OutputFormat( BC7 ); SrgbRead( false ); >;
	CreateInputTexture2D( TextureLayerMicroblend6, Linear, 8, "None", "_microblend", ",0/,0/0", Default4( 0.5, 0.5, 1, 1 ) );
	Texture2D g_tLayerMicroblend6 < Channel( RGBA, Box( TextureLayerMicroblend6 ), Linear ); OutputFormat( BC7 ); SrgbRead( false ); >;
	CreateInputTexture2D( TextureLayerMicroblend7, Linear, 8, "None", "_microblend", ",0/,0/0", Default4( 0.5, 0.5, 1, 1 ) );
	Texture2D g_tLayerMicroblend7 < Channel( RGBA, Box( TextureLayerMicroblend7 ), Linear ); OutputFormat( BC7 ); SrgbRead( false ); >;
	CreateInputTexture2D( TextureGlobalNormal, Linear, 8, "None", "_normal", ",0/,0/0", Default4( 0.5, 0.5, 1, 1 ) );
	Texture2D g_tGlobalNormal < Channel( RGBA, Box( TextureGlobalNormal ), Linear ); OutputFormat( BC7 ); SrgbRead( false ); >;
	CreateInputTexture2D( TextureMacroColor, Linear, 8, "None", "_color", ",0/,0/0", Default4( 1, 1, 1, 1 ) );
	Texture2D g_tMacroColor < Channel( RGBA, Box( TextureMacroColor ), Linear ); OutputFormat( BC7 ); SrgbRead( false ); >;

	#include "common/pixel.hlsl"
	#include "cyberpunk2077_sun.hlsl"
	#include "cyberpunk2077_ground.hlsl"

	SamplerState g_sWrap < Filter( ANISOTROPIC ); AddressU( WRAP ); AddressV( WRAP ); MaxAniso( 16 ); >;
	SamplerState g_sMask < Filter( BILINEAR ); AddressU( WRAP ); AddressV( WRAP ); >;
	SamplerState g_sClamp < Filter( ANISOTROPIC ); AddressU( CLAMP ); AddressV( CLAMP ); MaxAniso( 16 ); >;

	float g_flLayerCount < Default( 1 ); >;

	// Vehicle paint's clear coat, over the layers whose params' z is 1: how strongly it reflects, in what colour, and
	// the tint the paint takes on seen through it, from facing the viewer to its edges (w: how fast).
	StaticCombo( S_CLEAR_COAT, F_CLEAR_COAT, Sys( ALL ) );
	float3 g_vCoatReflection < Default3( 1, 1, 1 ); >;
	float3 g_vCoatFacing < Default3( 1, 1, 1 ); >;
	float4 g_vCoatGrazing < Default4( 1, 1, 1, 0 ); >;

	// 1 breaks up visible tiling (terrain): each layer is sampled under two random rotations and offsets, crossfaded
	// by smooth noise over its tile grid.
	float g_flAntiTile < Default( 0 ); >;

	// Terrain's colour baked from above: 1 when bound. It sets the surface's colour, the layers only its detail (their
	// brightness over their average's), so terrain is the game's colour near and far: tiled layers average out grey.
	float g_flMacroColor < Default( 0 ); >;

	// Terrain cells' baked maps carry a border around the cell (260 texels for 256): scale and offset from the mesh's
	// 0-1 across the cell to the texels inside it, so neighbouring cells meet without seams.
	float4 g_vMacroUv < Default4( 1, 1, 0, 0 ); >;
	float4 g_vGlobalNormalUv < Default4( 1, 1, 0, 0 ); >;
	float4 g_vLayerUv0 < Default4( 1, 1, 0, 0 ); >;
	float4 g_vLayerTint0 < Default4( 1, 1, 1, 1 ); >;
	float4 g_vLayerRoughness0 < Default4( 0, 1, 0, 1 ); >;
	float4 g_vLayerMetalness0 < Default4( 0, 1, 0, 1 ); >;
	float3 g_vLayerParams0 < Default3( 1, 1, 0 ); >;
	float4 g_vLayerMicroblendUv0 < Default4( 1, 1, 0, 0 ); >;
	float2 g_vLayerMicroblend0 < Default2( 1, 0 ); >;
	float4 g_vLayerUv1 < Default4( 1, 1, 0, 0 ); >;
	float4 g_vLayerTint1 < Default4( 1, 1, 1, 1 ); >;
	float4 g_vLayerRoughness1 < Default4( 0, 1, 0, 1 ); >;
	float4 g_vLayerMetalness1 < Default4( 0, 1, 0, 1 ); >;
	float3 g_vLayerParams1 < Default3( 1, 1, 0 ); >;
	float4 g_vLayerMicroblendUv1 < Default4( 1, 1, 0, 0 ); >;
	float2 g_vLayerMicroblend1 < Default2( 1, 0 ); >;
	float4 g_vLayerUv2 < Default4( 1, 1, 0, 0 ); >;
	float4 g_vLayerTint2 < Default4( 1, 1, 1, 1 ); >;
	float4 g_vLayerRoughness2 < Default4( 0, 1, 0, 1 ); >;
	float4 g_vLayerMetalness2 < Default4( 0, 1, 0, 1 ); >;
	float3 g_vLayerParams2 < Default3( 1, 1, 0 ); >;
	float4 g_vLayerMicroblendUv2 < Default4( 1, 1, 0, 0 ); >;
	float2 g_vLayerMicroblend2 < Default2( 1, 0 ); >;
	float4 g_vLayerUv3 < Default4( 1, 1, 0, 0 ); >;
	float4 g_vLayerTint3 < Default4( 1, 1, 1, 1 ); >;
	float4 g_vLayerRoughness3 < Default4( 0, 1, 0, 1 ); >;
	float4 g_vLayerMetalness3 < Default4( 0, 1, 0, 1 ); >;
	float3 g_vLayerParams3 < Default3( 1, 1, 0 ); >;
	float4 g_vLayerMicroblendUv3 < Default4( 1, 1, 0, 0 ); >;
	float2 g_vLayerMicroblend3 < Default2( 1, 0 ); >;
	float4 g_vLayerUv4 < Default4( 1, 1, 0, 0 ); >;
	float4 g_vLayerTint4 < Default4( 1, 1, 1, 1 ); >;
	float4 g_vLayerRoughness4 < Default4( 0, 1, 0, 1 ); >;
	float4 g_vLayerMetalness4 < Default4( 0, 1, 0, 1 ); >;
	float3 g_vLayerParams4 < Default3( 1, 1, 0 ); >;
	float4 g_vLayerMicroblendUv4 < Default4( 1, 1, 0, 0 ); >;
	float2 g_vLayerMicroblend4 < Default2( 1, 0 ); >;
	float4 g_vLayerUv5 < Default4( 1, 1, 0, 0 ); >;
	float4 g_vLayerTint5 < Default4( 1, 1, 1, 1 ); >;
	float4 g_vLayerRoughness5 < Default4( 0, 1, 0, 1 ); >;
	float4 g_vLayerMetalness5 < Default4( 0, 1, 0, 1 ); >;
	float3 g_vLayerParams5 < Default3( 1, 1, 0 ); >;
	float4 g_vLayerMicroblendUv5 < Default4( 1, 1, 0, 0 ); >;
	float2 g_vLayerMicroblend5 < Default2( 1, 0 ); >;
	float4 g_vLayerUv6 < Default4( 1, 1, 0, 0 ); >;
	float4 g_vLayerTint6 < Default4( 1, 1, 1, 1 ); >;
	float4 g_vLayerRoughness6 < Default4( 0, 1, 0, 1 ); >;
	float4 g_vLayerMetalness6 < Default4( 0, 1, 0, 1 ); >;
	float3 g_vLayerParams6 < Default3( 1, 1, 0 ); >;
	float4 g_vLayerMicroblendUv6 < Default4( 1, 1, 0, 0 ); >;
	float2 g_vLayerMicroblend6 < Default2( 1, 0 ); >;
	float4 g_vLayerUv7 < Default4( 1, 1, 0, 0 ); >;
	float4 g_vLayerTint7 < Default4( 1, 1, 1, 1 ); >;
	float4 g_vLayerRoughness7 < Default4( 0, 1, 0, 1 ); >;
	float4 g_vLayerMetalness7 < Default4( 0, 1, 0, 1 ); >;
	float3 g_vLayerParams7 < Default3( 1, 1, 0 ); >;
	float4 g_vLayerMicroblendUv7 < Default4( 1, 1, 0, 0 ); >;
	float2 g_vLayerMicroblend7 < Default2( 1, 0 ); >;

	struct Surface
	{
		float3 Color;
		float3 Average;
		float3 Normal;
		float Roughness;
		float Metalness;
		float2 Microblend;
		float Coat;
	};

	/// Input levels then output levels, each ( scale, offset ) as the game stores them: value × scale + offset. The input
	/// levels pick a range of the texture's values and stretch it to 0-1; values outside it clamp.
	float Levels( float value, float4 levels )
	{
		return saturate( saturate( value * levels.x + levels.y ) * levels.z + levels.w );
	}

	/// A texture's average colour, from its last mip: 4x4 for block-compressed textures, which go no smaller (see
	/// TextureConverter.Decode), 1x1 otherwise. Asked for a level past the last, sampling read black or false colour.
	float3 AverageColor( Texture2D texture, SamplerState state )
	{
		uint width, height, levels;
		texture.GetDimensions( 0, width, height, levels );
		return texture.SampleLevel( state, float2( 0.5, 0.5 ), (float)levels - 1.0 ).rgb;
	}

	float3 UnpackNormal( float2 xy, float strength )
	{
		xy *= strength;
		return float3( xy, sqrt( saturate( 1.0 - dot( xy, xy ) ) ) );
	}

	struct LayerSample
	{
		float3 Albedo;
		float2 NormalXy;
		float Roughness;
		float Metalness;
	};

	LayerSample SampleLayer( float2 uv, float2 dx, float2 dy, Texture2D color, Texture2D normal, Texture2D roughness, Texture2D metalness )
	{
		LayerSample l;
		l.Albedo = color.SampleGrad( g_sWrap, uv, dx, dy ).rgb;
		l.NormalXy = ( normal.SampleGrad( g_sWrap, uv, dx, dy ).rg * 2.0 - 1.0 ) * float2( 1, -1 );
		l.Roughness = roughness.SampleGrad( g_sWrap, uv, dx, dy ).r;
		l.Metalness = metalness.SampleGrad( g_sWrap, uv, dx, dy ).r;
		return l;
	}

	float Hash( float2 p )
	{
		return frac( sin( dot( p, float2( 127.1, 311.7 ) ) ) * 43758.5453 );
	}

	float ValueNoise( float2 p )
	{
		float2 i = floor( p );
		float2 f = frac( p );
		f = f * f * ( 3.0 - 2.0 * f );
		return lerp( lerp( Hash( i ), Hash( i + float2( 1, 0 ) ), f.x ), lerp( Hash( i + float2( 0, 1 ) ), Hash( i + float2( 1, 1 ) ), f.x ), f.y );
	}

	/// One of the random tilings: rotated by any angle and shifted.
	float2x2 TileRotation( float variant )
	{
		float s, c;
		sincos( Hash( float2( variant, 17.0 ) ) * 6.2831853, s, c );
		return float2x2( c, -s, s, c );
	}

	float2 TileOffset( float variant )
	{
		return sin( float2( 3.0, 7.0 ) * variant );
	}

	/// Repeats stop lining up: smooth noise over the tile grid (one cell every few tiles) picks between eight random
	/// tilings, and neighbouring ones crossfade, leaning on whichever is brighter so the seam follows the texture.
	LayerSample SampleLayerVaried( float2 uv, float2 dx, float2 dy, Texture2D color, Texture2D normal, Texture2D roughness, Texture2D metalness )
	{
		float k = ValueNoise( uv * 0.3 ) * 8.0;
		float variantA = floor( k );
		float variantB = variantA + 1.0;
		float2x2 rotationA = TileRotation( variantA );
		float2x2 rotationB = TileRotation( variantB );

		LayerSample a = SampleLayer( mul( rotationA, uv ) + TileOffset( variantA ), mul( rotationA, dx ), mul( rotationA, dy ), color, normal, roughness, metalness );
		LayerSample b = SampleLayer( mul( rotationB, uv ) + TileOffset( variantB ), mul( rotationB, dx ), mul( rotationB, dy ), color, normal, roughness, metalness );

		// Normals were sampled in each tiling's rotated frame; turn them back to the surface's
		a.NormalXy = mul( a.NormalXy, rotationA );
		b.NormalXy = mul( b.NormalXy, rotationB );

		float w = smoothstep( 0.2, 0.8, frac( k ) - 0.1 * dot( a.Albedo - b.Albedo, float3( 1, 1, 1 ) ) );

		LayerSample l;
		l.Albedo = lerp( a.Albedo, b.Albedo, w );
		l.NormalXy = lerp( a.NormalXy, b.NormalXy, w );
		l.Roughness = lerp( a.Roughness, b.Roughness, w );
		l.Metalness = lerp( a.Metalness, b.Metalness, w );
		return l;
	}

	/// Layers are skipped where their mask is empty, so their samples take gradients worked out up front.
	/// The microblend's height shapes the mask's edge (as the game's Multilayered shader does): at contrast 1 the mask is
	/// drawn as it is, lower it turns into a crisp edge running along the microblend, and where the layer is partly
	/// covered the microblend's normal adds its detail.
	void BlendLayer( inout Surface s, float mask, float opacity, float2 uv, float2 dx, float2 dy, float4 transform, Texture2D color, Texture2D normal,
		Texture2D roughness, Texture2D metalness, float4 tint, float4 roughnessLevels, float4 metalnessLevels, float normalStrength,
		Texture2D microblend, float4 microblendTransform, float2 microblendParams, float coat )
	{
		if ( mask <= 0.001 || opacity <= 0.001 )
			return;

		float4 detail = microblend.SampleGrad( g_sWrap, uv * microblendTransform.xy + microblendTransform.zw, dx * microblendTransform.xy, dy * microblendTransform.xy );
		float contrast = max( microblendParams.x, 0.00001 );
		float coverage = saturate( lerp( detail.a + mask - 1.0, mask, contrast ) / contrast );
		float weight = coverage * opacity;
		if ( weight <= 0.001 )
			return;
		float2 microblendXy = coverage < 1.0 ? ( detail.rg * 2.0 - 1.0 ) * float2( 1, -1 ) * microblendParams.y : float2( 0, 0 );

		float2 layerUv = uv * transform.xy + transform.zw;
		float2 layerDx = dx * transform.xy;
		float2 layerDy = dy * transform.xy;

		LayerSample l;
		if ( g_flAntiTile > 0.5 )
			l = SampleLayerVaried( layerUv, layerDx, layerDy, color, normal, roughness, metalness );
		else
			l = SampleLayer( layerUv, layerDx, layerDy, color, normal, roughness, metalness );

		float3 albedo = l.Albedo;
		float3 average = AverageColor( color, g_sWrap );
		if ( tint.a > 0.5 )
		{
			albedo = SrgbGammaToLinear( albedo );
			average = SrgbGammaToLinear( average );
		}

		s.Color = lerp( s.Color, albedo * tint.rgb, weight );
		s.Average = lerp( s.Average, average * tint.rgb, weight );
		s.Normal = lerp( s.Normal, UnpackNormal( l.NormalXy, normalStrength ), weight );
		s.Roughness = lerp( s.Roughness, Levels( l.Roughness, roughnessLevels ), weight );
		s.Metalness = lerp( s.Metalness, Levels( l.Metalness, metalnessLevels ), weight );
		s.Microblend = lerp( s.Microblend, microblendXy, weight );
		s.Coat = lerp( s.Coat, coat, weight );
	}

	/// Car paint: the layers lit as they are, seen through a smooth lacquer that tints them more towards the edges, with
	/// the lacquer's own reflection on top. The lacquer follows the body's shape (the mesh's normal map), not the
	/// layers' grain, and is lit as a second, dielectric surface; what it reflects is light the paint below doesn't get.
	float4 ShadeCoated( PixelInput i, Material m, float coat, float3 coatNormal )
	{
		const float CoatRoughness = 0.04;

		float3 toCamera = -normalize( i.vPositionWithOffsetWs.xyz );
		float facing = saturate( dot( coatNormal, toCamera ) );
		float edge = g_vCoatGrazing.w > 0.0 ? pow( 1.0 - facing, g_vCoatGrazing.w ) : 0.0;
		m.Albedo *= lerp( 1.0, lerp( g_vCoatFacing, g_vCoatGrazing.rgb, edge ), coat );

		Material lacquer = m;
		lacquer.Albedo = 0.0;
		lacquer.Metalness = 0.0;
		lacquer.Roughness = CoatRoughness;
		lacquer.Normal = coatNormal;
		lacquer.Emission = 0.0;

		float4 paint = ShadeWithDistantSun( i, m, false );
		float4 reflection = ShadeWithDistantSun( i, lacquer, false );

		// Schlick's Fresnel for lacquer (F0 0.04): the share of light the coat reflects rather than lets through
		float reflected = ( 0.04 + 0.96 * pow( 1.0 - facing, 5.0 ) ) * coat * dot( g_vCoatReflection, float3( 0.2126, 0.7152, 0.0722 ) );
		float4 color = float4( paint.rgb * ( 1.0 - reflected ) + reflection.rgb * g_vCoatReflection * coat, paint.a );

		if ( g_bFogEnabled )
			color.rgb = Fog::Apply( i.vPositionWithOffsetWs.xyz + g_vHighPrecisionLightingOffsetWs.xyz, i.vPositionSs.xy, color.rgb );

		return color;
	}

	float4 MainPs( PixelInput i ) : SV_Target0
	{
		float2 uv = i.vTextureCoords.xy;
		float2 dx = ddx( uv );
		float2 dy = ddy( uv );

		Surface s;
		s.Color = float3( 0.5, 0.5, 0.5 );
		s.Average = s.Color;
		s.Normal = float3( 0, 0, 1 );
		s.Roughness = 0.5;
		s.Metalness = 0.0;
		s.Microblend = float2( 0, 0 );
		s.Coat = 0.0;

		BlendLayer( s, 1.0, 1.0, uv, dx, dy, g_vLayerUv0, g_tLayerColor0, g_tLayerNormal0, g_tLayerRoughness0, g_tLayerMetalness0, g_vLayerTint0, g_vLayerRoughness0, g_vLayerMetalness0, g_vLayerParams0.x, g_tLayerMicroblend0, g_vLayerMicroblendUv0, g_vLayerMicroblend0, g_vLayerParams0.z );
		BlendLayer( s, ( g_flLayerCount > 1.5 ) ? g_tMasks.Sample( g_sMask, float3( uv, 0 ) ).r : 0.0, g_vLayerParams1.y, uv, dx, dy, g_vLayerUv1, g_tLayerColor1, g_tLayerNormal1, g_tLayerRoughness1, g_tLayerMetalness1, g_vLayerTint1, g_vLayerRoughness1, g_vLayerMetalness1, g_vLayerParams1.x, g_tLayerMicroblend1, g_vLayerMicroblendUv1, g_vLayerMicroblend1, g_vLayerParams1.z );
		BlendLayer( s, ( g_flLayerCount > 2.5 ) ? g_tMasks.Sample( g_sMask, float3( uv, 1 ) ).r : 0.0, g_vLayerParams2.y, uv, dx, dy, g_vLayerUv2, g_tLayerColor2, g_tLayerNormal2, g_tLayerRoughness2, g_tLayerMetalness2, g_vLayerTint2, g_vLayerRoughness2, g_vLayerMetalness2, g_vLayerParams2.x, g_tLayerMicroblend2, g_vLayerMicroblendUv2, g_vLayerMicroblend2, g_vLayerParams2.z );
		BlendLayer( s, ( g_flLayerCount > 3.5 ) ? g_tMasks.Sample( g_sMask, float3( uv, 2 ) ).r : 0.0, g_vLayerParams3.y, uv, dx, dy, g_vLayerUv3, g_tLayerColor3, g_tLayerNormal3, g_tLayerRoughness3, g_tLayerMetalness3, g_vLayerTint3, g_vLayerRoughness3, g_vLayerMetalness3, g_vLayerParams3.x, g_tLayerMicroblend3, g_vLayerMicroblendUv3, g_vLayerMicroblend3, g_vLayerParams3.z );
		BlendLayer( s, ( g_flLayerCount > 4.5 ) ? g_tMasks.Sample( g_sMask, float3( uv, 3 ) ).r : 0.0, g_vLayerParams4.y, uv, dx, dy, g_vLayerUv4, g_tLayerColor4, g_tLayerNormal4, g_tLayerRoughness4, g_tLayerMetalness4, g_vLayerTint4, g_vLayerRoughness4, g_vLayerMetalness4, g_vLayerParams4.x, g_tLayerMicroblend4, g_vLayerMicroblendUv4, g_vLayerMicroblend4, g_vLayerParams4.z );
		BlendLayer( s, ( g_flLayerCount > 5.5 ) ? g_tMasks.Sample( g_sMask, float3( uv, 4 ) ).r : 0.0, g_vLayerParams5.y, uv, dx, dy, g_vLayerUv5, g_tLayerColor5, g_tLayerNormal5, g_tLayerRoughness5, g_tLayerMetalness5, g_vLayerTint5, g_vLayerRoughness5, g_vLayerMetalness5, g_vLayerParams5.x, g_tLayerMicroblend5, g_vLayerMicroblendUv5, g_vLayerMicroblend5, g_vLayerParams5.z );
		BlendLayer( s, ( g_flLayerCount > 6.5 ) ? g_tMasks.Sample( g_sMask, float3( uv, 5 ) ).r : 0.0, g_vLayerParams6.y, uv, dx, dy, g_vLayerUv6, g_tLayerColor6, g_tLayerNormal6, g_tLayerRoughness6, g_tLayerMetalness6, g_vLayerTint6, g_vLayerRoughness6, g_vLayerMetalness6, g_vLayerParams6.x, g_tLayerMicroblend6, g_vLayerMicroblendUv6, g_vLayerMicroblend6, g_vLayerParams6.z );
		BlendLayer( s, ( g_flLayerCount > 7.5 ) ? g_tMasks.Sample( g_sMask, float3( uv, 6 ) ).r : 0.0, g_vLayerParams7.y, uv, dx, dy, g_vLayerUv7, g_tLayerColor7, g_tLayerNormal7, g_tLayerRoughness7, g_tLayerMetalness7, g_vLayerTint7, g_vLayerRoughness7, g_vLayerMetalness7, g_vLayerParams7.x, g_tLayerMicroblend7, g_vLayerMicroblendUv7, g_vLayerMicroblend7, g_vLayerParams7.z );

		// Terrain cells' baked maps (they're the meshes with a baked colour) run north to south the other way from the
		// texture coordinates, which follow the layer masks: V is mirrored, as for the terrain proxies. Their global
		// normal is the height field's own normal (red east, green north, up), checked against the cells' slopes; read
		// as detail relative to the surface's frame, it would tilt every slope a second time.
		float2 cellUv = float2( uv.x, 1.0 - uv.y );
		float3 meshNormal;
		if ( g_flMacroColor > 0.5 )
		{
			float2 globalXy = g_tGlobalNormal.Sample( g_sClamp, cellUv * g_vGlobalNormalUv.xy + g_vGlobalNormalUv.zw ).rg * 2.0 - 1.0;
			float3 geometric = normalize( i.vNormalWs );
			float3 east = normalize( float3( i.vTangentUWs.xy, 0.0 ) + float3( 1e-5, 0, 0 ) );
			float3 north = cross( float3( 0, 0, 1 ), east );
			float3 world = normalize( east * globalXy.x + north * globalXy.y + float3( 0, 0, 1 ) * sqrt( saturate( 1.0 - dot( globalXy, globalXy ) ) ) );
			meshNormal = normalize( float3( dot( world, i.vTangentUWs.xyz ), dot( world, i.vTangentVWs.xyz ), dot( world, geometric ) ) );
		}
		else
		{
			float2 globalXy = g_tGlobalNormal.Sample( g_sWrap, uv ).rg * 2.0 - 1.0;
			meshNormal = UnpackNormal( globalXy * float2( 1, -1 ), 1.0 );
		}

		// Whiteout blend: the mesh's own normal map carries the shape, the layers add surface detail.
		float3 detail = normalize( s.Normal + float3( s.Microblend, 0 ) );
		float3 normalTs = normalize( float3( meshNormal.xy + detail.xy, meshNormal.z * detail.z ) );

		Material m = Material::Init( i );
		m.Albedo = s.Color;
		if ( g_flMacroColor > 0.5 )
		{
			float2 macroUv = cellUv * g_vMacroUv.xy + g_vMacroUv.zw;
			float3 macro = SrgbGammaToLinear( g_tMacroColor.Sample( g_sClamp, macroUv ).rgb );
			float3 luma = float3( 0.2126, 0.7152, 0.0722 );

			// Most cells bake the ground's colour, which the layers' light and dark grains vary within reason, never
			// washing it out to white
			float3 baked = macro * clamp( dot( s.Color, luma ) / max( dot( s.Average, luma ), 0.01 ), 0.6, 1.5 );

			// Others bake only shading in grey (drainage, erosion), which the game multiplies into the layers' colour;
			// taken for the colour, it turns the ground pale grey. Its average tells the two apart.
			float3 average = SrgbGammaToLinear( AverageColor( g_tMacroColor, g_sClamp ) );
			float chroma = ( max( average.r, max( average.g, average.b ) ) - min( average.r, min( average.g, average.b ) ) ) / max( max( average.r, max( average.g, average.b ) ), 0.001 );
			float3 shaded = s.Color * clamp( dot( macro, luma ) / max( dot( average, luma ), 0.01 ), 0.5, 1.5 );

			m.Albedo = lerp( shaded, baked, smoothstep( 0.15, 0.25, chroma ) );
		}
		m.Normal = Vec3TsToWsNormalized( normalTs, i.vNormalWs, i.vTangentUWs, i.vTangentVWs );
		m.Roughness = saturate( s.Roughness );
		m.Metalness = saturate( s.Metalness );
		m.AmbientOcclusion = 1.0;
		m.Transmission = 0.0;
		m.Opacity = 1.0;
		Cp2077Ground::Blend( i.vPositionWithOffsetWs.xyz + g_vHighPrecisionLightingOffsetWs.xyz, i.vNormalWs.xyz, m );

		#if ( S_CLEAR_COAT )
			if ( s.Coat > 0.001 && !DepthNormals::WantsDepthNormals() )
				return ShadeCoated( i, m, s.Coat, Vec3TsToWsNormalized( meshNormal, i.vNormalWs, i.vTangentUWs, i.vTangentVWs ) );
		#endif

		return ShadeWithDistantSun( i, m );
	}
}
