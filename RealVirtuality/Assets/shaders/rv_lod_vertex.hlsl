float4 g_vRvLodEye < Attribute( "RvLodEye" ); >;
float4 g_vRvRangeEye < Attribute( "RvRangeEye" ); >;
float3 g_vRvLodBand < Attribute( "RvLodBand" ); >;

// Each mesh owns an interval in the same pixel mask. At the switch, its
// neighbour takes exactly the samples it relinquishes, including in depth.
float2 RvLodInterval( uint instanceId, float rangeFadeWidth, out float remaining )
{
	remaining = 1;
	if ( g_vRvRangeEye.w == 0 ) return float2( 0, 1 );
	float3x4 transform = GetTransformMatrix( instanceId );
	float3 origin = mul( transform, float4( 0, 0, 0, 1 ) );
	float scale = max( length( mul( transform, float4( 0, 0, 1, 0 ) ) ), 0.0001 );
	float metric = g_vRvLodEye.w < 0 ? -g_vRvLodEye.w : distance( origin, g_vRvLodEye.xyz ) * g_vRvLodEye.w;
	float2 progress = saturate( (metric / (scale * max( g_vRvLodBand.xy, 0.0001 )) - g_vRvLodBand.z) / (1 - g_vRvLodBand.z) );
	float2 interval = float2( g_vRvLodBand.y > 0 ? progress.y : 0, g_vRvLodBand.x > 0 ? progress.x : 1 );
	float3 delta = origin - g_vRvRangeEye.xyz;
	if ( g_vRvRangeEye.w < 0 ) delta.z = 0;
	remaining = saturate( (1 - length( delta ) / abs( g_vRvRangeEye.w )) / max( rangeFadeWidth, 0.0001 ) );
	return interval;
}

float2 RvLodInterval( uint instanceId )
{
	float remaining;
	float2 interval = RvLodInterval( instanceId, 1 - g_vRvLodBand.z, remaining );
	return interval * remaining;
}
