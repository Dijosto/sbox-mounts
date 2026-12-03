HEADER
{
	Description = "Unreal Engine 2 particle strips";
}

FEATURES
{
	Feature( F_UE2_BLEND, 0..6( 0="Overwrite", 1="Modulate", 2="Alpha", 3="Alpha Modulate", 4="Translucent", 5="Darken", 6="Brighten" ), "Blending" );
}

MODES
{
	Forward();
}

COMMON
{
	#include "common/shared.hlsl"
}

struct VertexInput
{
	float3 position : POSITION < Semantic( None ); >;
	float4 color : COLOR0 < Semantic( None ); >;
	float2 uv : TEXCOORD0 < Semantic( None ); >;
};

struct PixelInput
{
	float4 position : SV_Position;
	float4 color : COLOR0;
	float2 uv : TEXCOORD0;
};

VS
{
	PixelInput MainVs( VertexInput v )
	{
		PixelInput o;
		o.position = Position3WsToPs( v.position );
		o.color = v.color;
		o.uv = v.uv;
		return o;
	}
}

PS
{
	#define S_MODE_DEPTH 0
	#define F_UE2_WRITE_DEPTH 0
	#include "ue2/blendstate.fxc"
	RenderState( CullMode, NONE );

	CreateInputTexture2D( TextureColor, Srgb, 8, "", "_color", "Color", Default4( 1, 1, 1, 1 ) );
	Texture2D g_tColor < Channel( RGBA, Box( TextureColor ), Srgb ); OutputFormat( BC7 ); SrgbRead( true ); >;

	float4 MainPs( PixelInput i ) : SV_Target0
	{
		return g_tColor.Sample( g_sAniso, i.uv ) * i.color;
	}
}
