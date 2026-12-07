#include "sbox/pass.slangh"
Mode( Default );

Texture2D<float4> Cookie < Attribute( "Cookie" ); >;
RWTexture2D<float4> Projected < Attribute( "Projected" ); >;
float2 UvScale < Attribute( "UvScale" ); >;
float2 UvOffset < Attribute( "UvOffset" ); >;
float Roundness < Attribute( "Roundness" ); >;
float2 Softness < Attribute( "Softness" ); >;
SamplerState LinearClamp < Filter( BILINEAR ); AddressU( CLAMP ); AddressV( CLAMP ); >;

// Distance along the ray to a superellipse with these half-extents.
float EdgeDistance( float2 point, float2 extent, float exponent )
{
	float2 axes = pow( point * extent.yx, exponent );
	return extent.x * extent.y * pow( max( axes.x + axes.y, 1.1754944e-38 ), -1 / exponent );
}

float Aperture( float2 point )
{
	float2 softness = saturate( Softness );
	if ( Roundness == 0 )
	{
		float2 fade = smoothstep( 0, max( softness, 1e-6 ), 1 - point );
		return fade.x * fade.y;
	}

	float exponent = 2 / Roundness;
	float outer = EdgeDistance( point, 1, exponent );
	float inner = EdgeDistance( point, 1 - softness, exponent );
	return inner < outer ? 1 - smoothstep( inner, outer, 1 ) : float( outer > 1 );
}

[shader("compute")]
[numthreads(8, 8, 1)]
void MainCs( uint3 id : SV_DispatchThreadID )
{
	uint width, height;
	Projected.GetDimensions( width, height );
	if ( id.x >= width || id.y >= height ) return;

	float2 uv = ((float2( id.xy ) + 0.5) / float2( width, height ) - 0.5) * UvScale + 0.5 + UvOffset;
	float3 color = 0;
	if ( all( uv >= 0 ) && all( uv <= 1 ) )
		color = Roundness < 0 ? Cookie.SampleLevel( LinearClamp, uv, 0 ).rgb : Aperture( abs( uv * 2 - 1 ) );
	Projected[id.xy] = float4( color, 1 );
}
