#include "sbox/pass.slangh"
Mode( Default );

Texture3D<float4> Atlas < Attribute( "Atlas" ); >;
float4 ProbePosition < Attribute( "ProbePosition" ); >;
RWStructuredBuffer<float4> Ambient < Attribute( "Ambient" ); >;
SamplerState LinearClamp < Filter( TRILINEAR ); AddressU( CLAMP ); AddressV( CLAMP ); AddressW( CLAMP ); >;

[shader("compute")]
[numthreads(1, 1, 1)]
void MainCs( uint3 id : SV_DispatchThreadID )
{
	float3 sum = 0;
	[unroll] for ( int face = 0; face < 6; face++ )
	{
		float3 uv = ProbePosition.xyz + float3( 0, 0, face * ProbePosition.w );
		sum += Atlas.SampleLevel( LinearClamp, uv, 0 ).rgb;
	}
	Ambient[0] = float4( floor( saturate( sum / 6 ) * 255 ) / 255, 1 );
}
