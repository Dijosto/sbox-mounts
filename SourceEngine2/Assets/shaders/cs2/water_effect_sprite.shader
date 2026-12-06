import sbox.pass.v1;

struct SpriteVertex
{
	float3 Position : POSITION;
	float4 Uv : TEXCOORD0;
	float4 Tint : COLOR0;
};

struct SpritePixel
{
	float4 Position : SV_Position;
	float2 Uv : TEXCOORD0;
	float4 Tint : COLOR0;
};

[Attribute( "SpriteTexture" ), Srgb] Texture2D SpriteTexture;
[Attribute( "SpriteAlphaLayer" )] Texture2D AlphaLayer;
[Attribute( "SpriteAlphaLayerWeight" )] float AlphaLayerWeight;
[Sampler( Filter.Trilinear, Address.Clamp )] SamplerState SpriteSampler;

[shader( "vertex" )]
SpritePixel MainVs( SpriteVertex v )
{
	SpritePixel o;
	o.Position = Position3WsToPs( v.Position + Vector3VsToWs( float3( v.Uv.zw, 0 ) ) );
	o.Uv = v.Uv.xy;
	o.Tint = v.Tint;
	return o;
}

[Blend( BlendMode.Additive ), TwoSided, NoDepthWrite, NoDepthTest]
[shader( "pixel" )]
float4 MainPs( SpritePixel i ) : SV_Target0
{
	float4 color = SpriteTexture.Sample( SpriteSampler, i.Uv );
	if ( AlphaLayerWeight > 0 )
	{
		// MIX_A retains accumulated RGB in the incoming layer before ADD.
		color += AlphaLayerWeight * float4( color.rgb, AlphaLayer.Sample( SpriteSampler, i.Uv ).a );
	}
	return color * i.Tint;
}
