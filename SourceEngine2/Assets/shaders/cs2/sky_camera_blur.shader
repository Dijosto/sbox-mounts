import sbox.post.v1;



public struct SkyCameraBlur : IPostProcess
{
	[Attribute( "BlueNoise" )] Texture2D Noise;
	float3 BlurOrigin;
	float BlurStrength = 0.03;

	public float4 Shade( PostInput input )
	{
		// The main depth prepass leaves the far plane clear where the sky will draw.
		int2 pixel = int2( input.Position.xy );
		if ( Depth::GetNormalized( pixel ) > 0.0001 ) discard;

		float4 clip = Position3WsToPs( BlurOrigin );
		if ( abs( clip.w ) < 0.00001 ) discard;
		float2 origin = clip.xy / clip.w * float2( 0.5, -0.5 ) + 0.5;
		float2 direction = origin - input.Uv;
		float distance = length( direction );
		if ( distance < 0.00001 ) discard;

		float2 span = direction / distance * (BlurStrength * saturate( distance * 2 ));
		uint width, height;
		Noise.GetDimensions( width, height );
		float jitter = frac( g_flTime + Noise.Load( int3( uint2( pixel ) % max( uint2( width, height ), 1u ), 0 ) ).g ) - 0.5;
		float3 sum = 0;
		uint count = 0;
		for ( int i = 0; i < 32; ++i )
		{
			float2 uv = saturate( input.Uv + span * ((i - 16) / 32.0 + jitter) );
			int2 samplePixel = min( int2( uv * g_vViewportSize ), int2( g_vViewportSize ) - 1 );
			if ( Depth::GetNormalized( samplePixel ) > 0.0001 ) continue;
			sum += g_tPostSceneColor.Load( int3( samplePixel, 0 ) ).rgb;
			++count;
		}
		return count > 0 ? float4( sum / count, 1 ) : input.Scene( input.Uv );
	}
}
