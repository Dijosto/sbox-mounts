float3 RvWorldNormalGrad( float3 normalWs, float3 dpdx, float3 dpdy, float2 dx, float2 dy, float4 packed, float packedNormal )
{
	float2 xy = 2 * float2( lerp( packed.r, 1-packed.a, packedNormal ), packed.g ) - 1;
	float3 n = dot( normalWs, normalWs ) > 1e-10 ? normalize( normalWs ) : float3( 0, 0, 1 );
	float det = dx.x*dy.y - dx.y*dy.x;
	float3 tangent = (dpdx*dy.y - dpdy*dx.y) * sign( det );
	tangent -= n * dot( tangent, n );
	if ( dot( tangent, tangent ) > 1e-14 )
	{
		tangent = normalize( tangent );
		float3 bitangent = cross( n, tangent );
		// sign() of zero would drop the bitangent.
		bitangent *= dot( bitangent, (dpdy*dx.x - dpdx*dy.x)*sign( det ) ) < 0 ? -1 : 1;
		float3 perturbed = tangent*xy.x + bitangent*xy.y + n*sqrt( saturate( 1-dot( xy, xy ) ) );
		if ( dot( perturbed, perturbed ) > 1e-10 )
			n = normalize( perturbed );
	}
	return n;
}

float3 RvWorldNormal( float3 normalWs, float3 positionWs, float2 normalUV, float4 packed, float packedNormal )
{
	return RvWorldNormalGrad( normalWs, ddx( positionWs ), ddy( positionWs ), ddx( normalUV ), ddy( normalUV ), packed, packedNormal );
}