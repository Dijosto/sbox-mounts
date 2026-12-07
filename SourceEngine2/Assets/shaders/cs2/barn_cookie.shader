#include "sbox/pass.slangh"
Mode( Default );

Texture2D<float4> Cookie < Attribute( "Cookie" ); >;
RWTexture2D<float4> Projected < Attribute( "Projected" ); >;
float2 UvScale < Attribute( "UvScale" ); >;
int Procedural < Attribute( "Procedural" ); >;
float2 Softness < Attribute( "Softness" ); >;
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
	if ( Procedural != 0 )
	{
		float2 edge = 1 - abs( uv * 2 - 1 );
		float2 fade = smoothstep( 0, max( Softness, 1e-6 ), edge );
		color = fade.x * fade.y;
	}
	Projected[id.xy] = float4( color, 1 );
}
