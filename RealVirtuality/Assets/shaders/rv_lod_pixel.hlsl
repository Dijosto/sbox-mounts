// Sample the same screen pixel in both LODs and in the depth and colour passes.
void RvClipLod( float2 pixel, float2 interval )
{
	if ( interval.x <= 0 && interval.y >= 1 ) return;
	float noise = frac( 52.9829189 * frac( dot( floor( pixel ), float2( 0.06711056, 0.00583715 ) ) ) );
	if ( noise < interval.x || noise >= interval.y ) discard;
}
