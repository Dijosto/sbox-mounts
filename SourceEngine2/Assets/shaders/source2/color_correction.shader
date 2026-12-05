// HEADER: Description = "Compiled volume color correction";

#include "sbox/pass.slangh"
Mode( Default );
Mode( Forward );

#include "sbox/post/shared.slangh"
#include "sbox/post/common.slangh"
#include "sbox/math.slangh"

struct VertexInput
{
	float3 Position : POSITION < Semantic( PosXyz ); >;
	float2 Uv : TEXCOORD0 < Semantic( LowPrecisionUv ); >;
};

struct PixelInput
{
	float4 Position : SV_Position;
	float2 Uv : TEXCOORD0;
};

[shader( "vertex" )] PixelInput MainVs( VertexInput i )
{
	PixelInput o;
	o.Position = float4( i.Position.xy, 0, 1 );
	o.Uv = i.Uv;
	return o;
}

Texture2D ColorBuffer < Attribute( "ColorBuffer" ); SrgbRead( true ); >;
Texture3D g_tGradingVolume < SrgbRead( false ); >;
float Blend < Attribute( "blend" ); Default( 1 ); >;

[shader( "pixel" )] float4 MainPs( PixelInput i ) : SV_Target0
{
	float4 source = ColorBuffer.SampleLevel( g_sBilinearClamp, i.Uv, 0 );
	uint width, height, depth;
	g_tGradingVolume.GetDimensions( width, height, depth );
	float3 dims = float3( width, height, depth );
	float3 displayColor = SrgbLinearToGamma( source.rgb );
	float3 uvw = (saturate( displayColor ) * (dims - 1) + 0.5) / dims;
	float3 graded = g_tGradingVolume.SampleLevel( g_sBilinearClamp, uvw, 0 ).rgb;
	return float4( SrgbGammaToLinear( lerp( displayColor, graded, Blend ) ), source.a );
}
