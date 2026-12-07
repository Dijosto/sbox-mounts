#include "sbox/pass.slangh"
Mode( Default );

Texture2D<float4> Cookie < Attribute( "Cookie" ); >;
RWTexture2D<float4> Projected < Attribute( "Projected" ); >;
float2 UvScale < Attribute( "UvScale" ); >;
SamplerState LinearClamp < Filter( BILINEAR ); AddressU( CLAMP ); AddressV( CLAMP ); >;

[shader("compute")]
[numthreads(8, 8, 1)]
void MainCs( uint3 id : SV_DispatchThreadID )
{
	uint width, height;
	Projected.GetDimensions( width, height );
	if ( id.x >= width || id.y >= height ) return;

	float2 uv = ((float2( id.xy ) + 0.5) / float2( width, height ) - 0.5) * UvScale + 0.5;
	float3 color = all( uv >= 0 ) && all( uv <= 1 ) ? Cookie.SampleLevel( LinearClamp, uv, 0 ).rgb : 0;
	Projected[id.xy] = float4( color, 1 );
}
