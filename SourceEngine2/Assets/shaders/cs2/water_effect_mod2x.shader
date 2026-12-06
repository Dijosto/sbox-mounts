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
	float4 Clip : TEXCOORD1;
	float2 Uv : TEXCOORD0;
	float4 Tint : COLOR0;
};

// Modulation maps encode a neutral multiplier at half intensity in texture space.
[Attribute( "SpriteTexture" )] Texture2D SpriteTexture;
[Attribute( "WaterSceneDepth" )] Texture2D SceneDepth;
[Sampler( Filter.Trilinear, Address.Clamp )] SamplerState SpriteSampler;

[shader( "vertex" )]
SpritePixel MainVs( SpriteVertex v )
{
	SpritePixel o;
	o.Position = Position3WsToPs( v.Position + Vector3VsToWs( float3( v.Uv.zw, 0 ) ) );
	o.Clip = o.Position;
	o.Uv = v.Uv.xy;
	o.Tint = v.Tint;
	return o;
}

[Attribute( "WaterSpriteTestDepth" )] bool WaterSpriteTestDepth;
[Attribute( "WaterSpriteOverbright" )] float WaterSpriteOverbright;

void TestWaterDepth( SpritePixel i )
{
	if ( !WaterSpriteTestDepth ) return;
	// The reduced-resolution effects target shares the projection of the opaque scene.
	uint width, height;
	SceneDepth.GetDimensions( width, height );
	float2 uv = i.Clip.xy / i.Clip.w * float2( 0.5, -0.5 ) + 0.5;
	uint2 pixel = min( uint2( saturate( uv ) * uint2( width, height ) ), uint2( width - 1, height - 1 ) );
	// The effects target has its own viewport. Compare in the opaque scene's depth range.
	float spriteDepth = lerp( g_flViewportMinZ, g_flViewportMaxZ, i.Clip.z / i.Clip.w );
	if ( spriteDepth < SceneDepth.Load( int3( pixel, 0 ) ).r ) discard;
}

[Blend( BlendMode.Mod2x ), TwoSided, NoDepthWrite, NoDepthTest]
[shader( "pixel" )]
float4 MainPs( SpritePixel i ) : SV_Target0
{
	TestWaterDepth( i );

	float4 sprite = SpriteTexture.Sample( SpriteSampler, i.Uv );
	float opacity = saturate( sprite.a * i.Tint.a );
	float3 color = lerp( 0.5, sprite.rgb * WaterSpriteOverbright, i.Tint.rgb * opacity );
	return float4( saturate( color ), opacity );
}
