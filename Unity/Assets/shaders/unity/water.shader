// The water of Bloons TD 6's maps, worked out as the game's own shaders work it out: panning sea and lakes, waterfalls
// (and the sulfur one), splashes, ripples, shore foam, pools, whirlpools, the puke wave and the moonlit terrains
// whose water is distorted under a moon's light. F_WATER says which. Every value is the material's
// property of the same name with g in front of it (g_Water_Speed for _Water_Speed), its colours made linear; the
// pictures are g_tWater0 to g_tWater2 in the order the game's shader names them. Unity's UVs run up where ours run
// down, so the sums are done in Unity's and every picture is read the other way up.
#include "sbox/pass.slangh"

Mode( Forward );
Mode( Depth, S_MODE_DEPTH );

#include "sbox/features.slangh"
Feature( F_TRANSLUCENT, 0..1, "Blending" );
Feature( F_UNITY_ADDITIVE, 0..1, "Blending" );
Feature( F_WATER, 0..9( 0="Panning", 1="Waterfall", 2="Sulfur Waterfall", 3="Splash", 4="Ripples", 5="Shore Foam", 6="Pool", 7="Whirlpool", 8="Puke", 9="Moon" ), "Water" );

StaticCombo( S_TRANSLUCENT, F_TRANSLUCENT, Sys( ALL ) );
StaticCombo( S_WATER, F_WATER, Sys( ALL ) );
#define MATERIAL_CONTROLLED_BACKFACES 1
#define S_ALPHA_TEST 0
// No lighting and no reflections: the colour drawn is the one worked out.
#define S_UNLIT 1
#include "sbox/system.slangh"
#include "sbox/shading.slangh"

struct VS_INPUT
{
	#include "sbox/standard_vertex_input.slangh"
};

struct PS_INPUT
{
	#include "sbox/standard_pixel_input.slangh"
};

// Shader Graph's noise, hashed the way its deterministic nodes hash. Material values are chosen between with lerp,
// not branched on: a GPU-driven draw can't branch on them.
float WaterHash( float2 p )
{
	uint2 v = uint2( int2( round( p ) ) );
	v.y ^= 1103515245u;
	v.x += v.y;
	v.x *= v.y;
	v.x ^= v.x >> 5u;
	v.x *= 0x27d4eb2du;
	return float( v.x >> 8u ) * ( 1.0 / float( 0x00ffffff ) );
}

#if ( PROGRAM == VFX_PROGRAM_VS )
#include "sbox/standard_vertex_processing.slangh"

// The vertex waves, which run in Unity's space of the renderer's own object: these carry a point of the model to and
// from it (rows of the object's transform and of its inverse, in Unity's world), and Unity's metres to our units.
float4 g_vToObject0 < Default4( 1.0, 0.0, 0.0, 0.0 ); >;
float4 g_vToObject1 < Default4( 0.0, 1.0, 0.0, 0.0 ); >;
float4 g_vToObject2 < Default4( 0.0, 0.0, 1.0, 0.0 ); >;
float4 g_vFromObject0 < Default4( 1.0, 0.0, 0.0, 0.0 ); >;
float4 g_vFromObject1 < Default4( 0.0, 1.0, 0.0, 0.0 ); >;
float4 g_vFromObject2 < Default4( 0.0, 0.0, 1.0, 0.0 ); >;
float g_flUnitScale < Default( 1.0 ); >;

float g_Vertex_Animation < Default( 0.0 ); >;
float g_Noise_Speed < Default( 0.0 ); >;
float g_Wave_Noise_Scale < Default( 0.0 ); >;
float g_Wave_Noise_Intensity < Default( 0.0 ); >;
float g_Wave_Speed < Default( 0.0 ); >;
float g_Wave_Height < Default( 0.0 ); >;
float g_Use_Vertex_Animation < Default( 0.0 ); >;
float g_Overall_Displacement < Default( 0.0 ); >;
float g_Water_Noise_Speed < Default( 0.0 ); >;
float g_Water_Noise_Scale < Default( 0.0 ); >;
float g_Water_Noise_Intensity < Default( 0.0 ); >;

float3 UnityOf( float3 engine ) { return float3( -engine.y, engine.z, engine.x ); }
float3 EngineOf( float3 unity ) { return float3( unity.z, -unity.x, unity.y ); }
float3 ToObject( float3 world ) { return float3( dot( g_vToObject0.xyz, world ), dot( g_vToObject1.xyz, world ), dot( g_vToObject2.xyz, world ) ); }
float3 FromObject( float3 local ) { return float3( dot( g_vFromObject0.xyz, local ), dot( g_vFromObject1.xyz, local ), dot( g_vFromObject2.xyz, local ) ); }

float ValueNoise( float2 uv )
{
	float2 i = floor( uv ), f = frac( uv );
	f = f * f * ( 3.0 - 2.0 * f );
	float bottom = lerp( WaterHash( i ), WaterHash( i + float2( 1, 0 ) ), f.x );
	float top = lerp( WaterHash( i + float2( 0, 1 ) ), WaterHash( i + float2( 1, 1 ) ), f.x );
	return lerp( bottom, top, f.y );
}

float SimpleNoise( float2 uv, float scale )
{
	return ValueNoise( uv * scale ) * 0.125 + ValueNoise( uv * scale * 0.5 ) * 0.25 + ValueNoise( uv * scale * 0.25 ) * 0.5;
}

float2 GradientDirection( float2 p )
{
	float x = WaterHash( p );
	return normalize( float2( x - floor( x + 0.5 ), abs( x ) - 0.5 ) );
}

float GradientNoise( float2 uv, float scale )
{
	float2 p = uv * scale, ip = floor( p ), fp = frac( p );
	float d00 = dot( GradientDirection( ip ), fp );
	float d01 = dot( GradientDirection( ip + float2( 0, 1 ) ), fp - float2( 0, 1 ) );
	float d10 = dot( GradientDirection( ip + float2( 1, 0 ) ), fp - float2( 1, 0 ) );
	float d11 = dot( GradientDirection( ip + float2( 1, 1 ) ), fp - float2( 1, 1 ) );
	fp = fp * fp * fp * ( fp * ( fp * 6.0 - 15.0 ) + 10.0 );
	return lerp( lerp( d00, d01, fp.y ), lerp( d10, d11, fp.y ), fp.x ) + 0.5;
}

[shader( "vertex" )] PS_INPUT MainVs( VS_INPUT i )
{
	VS_INPUT moved = i;
	float t = g_flTime;
	float2 uv = float2( i.vTexCoord.x, 1.0 - i.vTexCoord.y );
	float3 world = UnityOf( i.vPositionOs ) / g_flUnitScale;
	float3 offset = 0;

#if ( S_WATER == 0 )
	// Panning water rises and falls along its normal, in a swell and in noise drifting over it.
	float3 normalOs;
	float4 tangentOs;
	VS_DecodeObjectSpaceNormalAndTangent( i, normalOs, tangentOs );
	float3 normal = normalize( ToObject( UnityOf( normalOs ) ) );
	float noise = SimpleNoise( uv + t * g_Noise_Speed * 0.1, g_Wave_Noise_Scale );
	float height = g_Wave_Noise_Intensity - 2.0 * noise * g_Wave_Noise_Intensity + ( sin( t * g_Wave_Speed ) + 1.0 ) * g_Wave_Height * 0.5;
	offset = normal * height * abs( sign( g_Vertex_Animation ) );
#elif ( S_WATER == 1 || S_WATER == 2 )
	// A waterfall shudders with noise running down it, and is drawn in (or out) across its width and depth.
	float3 local = ToObject( world ) + float3( g_vToObject0.w, g_vToObject1.w, g_vToObject2.w );
	float noise = GradientNoise( uv + float2( 0.0, t * g_Water_Noise_Speed * 0.1 ), g_Water_Noise_Scale );
	float shake = g_Water_Noise_Intensity - 2.0 * noise * g_Water_Noise_Intensity;
	offset = ( shake + local * float3( 0.0, g_Overall_Displacement, g_Overall_Displacement ) ) * abs( sign( g_Use_Vertex_Animation ) );
#endif

	moved.vPositionOs += EngineOf( FromObject( offset ) ) * g_flUnitScale;
	PS_INPUT o = VS_SharedStandardProcessing( moved );
	return VS_CommonProcessing_Post( o );
}

#endif // VS

#if ( PROGRAM == VFX_PROGRAM_PS )
StaticCombo( S_UNITY_ADDITIVE, F_UNITY_ADDITIVE, Sys( ALL ) );
#if S_TRANSLUCENT
	// Unity's own blend: over what is behind.
	#define BLEND_MODE_ALREADY_SET
	RenderState( BlendEnable, !S_MODE_DEPTH );
	RenderState( SrcBlend, SRC_ALPHA );
	RenderState( DstBlend, S_UNITY_ADDITIVE ? ONE : INV_SRC_ALPHA );
#endif

#define COLOR_SAMPLER_DEFINED
Texture2D g_tColor < Channel( RGBA, Box( TextureColor ), Srgb ); OutputFormat( BC7 ); SrgbRead( true ); >;
Texture2D g_tWater0 < Channel( RGBA, Box( TextureWater0 ), Srgb ); OutputFormat( BC7 ); SrgbRead( true ); >;
Texture2D g_tWater1 < Channel( RGBA, Box( TextureWater1 ), Srgb ); OutputFormat( BC7 ); SrgbRead( true ); >;
Texture2D g_tWater2 < Channel( RGBA, Box( TextureWater2 ), Srgb ); OutputFormat( BC7 ); SrgbRead( true ); >;
#include "sbox/samplers.slangh"
#include "sbox/standard_pixel_processing.slangh"

// The pictures are filtered as the game's are, bilinear, and repeat; the shore's foam is held at its ends along V.
SamplerState g_sWaterClampV < Filter( BILINEAR ); AddressU( WRAP ); AddressV( CLAMP ); >;
#if ( S_WATER == 5 )
	#define WATER_SAMPLER g_sWaterClampV
#else
	#define WATER_SAMPLER g_sBilinearWrap
#endif

// A picture read at a Unity UV; the whirlpool and the puke read theirs at the middle of a texel, at full size.
#define PICTURE( texture, at ) Tex2DS( texture, WATER_SAMPLER, float2( ( at ).x, 1.0 - ( at ).y ) )
#define PICTURE_CLAMPED( texture, at ) Tex2DS( texture, g_sBilinearClamp, float2( ( at ).x, 1.0 - ( at ).y ) )
#define PICTURE_TEXEL( texture, at ) texture.SampleLevel( WATER_SAMPLER, float2( ( at ).x, 1.0 - ( at ).y ), 0 )

// The middle of the texel a Unity UV falls in, as Shader Graph's point reads take it (its V half a texel the other way).
float2 TexelMiddle( float2 at, float4 size )
{
	return float2( ( floor( at.x * size.z - 0.5 ) + 0.5 ) * size.x, ( floor( at.y * size.w + 0.5 ) + 0.5 ) * size.y );
}

// Overlay blending, by Shader Graph's Blend node: the base's dark half multiplied, its light half screened.
float3 Overlay( float3 base, float3 blend )
{
	float3 dark = 2.0 * base * blend, light = 1.0 - 2.0 * ( 1.0 - base ) * ( 1.0 - blend );
	return lerp( light, dark, step( base, 0.5 ) );
}

float Smooth( float x ) { return x * x * ( 3.0 - 2.0 * x ); }

// Panning
float4 g_Water_Speed;
float4 g_Ripple_Scale;
float4 g_Ripple_Colour;
float4 g_Medium_Water_Colour;
float4 g_Dark_Water_Colour;
float4 g_Light_Water_Colour;
float g_Ripple_Distortion_Intensity;
float4 g_Water_Shadow_Scale;
float g_Water_Shadow_Speed;
float4 g_Water_Texture_Scale;
float4 g_Ripple_Distortion_Scale;
// Waterfalls
float4 g_Foam_Noise_Tiling;
float4 g_Water_Noise_Tiling;
float g_Waterfall_Flow_Speed;
float4 g_Foam_Colour_Light;
float4 g_Foam_Colour_Dark;
float4 g_Waterfall_Bottom_Colour;
float4 g_Waterfall_Top_Colour;
float g_Water_Distortion_Amount;
float4 g_Water_Froth_Colour;
float g_Water_Froth_Amount;
float g_Froth_Noise_Density;
float g_Colour_Blend_Point;
float g_Alpha_Clipping;
float g_Alpha_Softness < Default( 1.0 ); >;
float g_Alpha_Clip_Point;
// Splash and ripples
float g_MainRippleSpeed;
float4 g_Noise_Tiling;
float g_Ripple_Width;
float g_Ripple_Frequency;
float g_Ripple_Speed;
float4 g_Noise_Scale;
float g_Ripple_Thickness;
// Shore foam
float4 g_Wet_Sand;
float4 g_Sand;
float4 g_Wave_Colour;
float g_Wave_Speed;
float g_Wave_Scroll_Speed;
// Pools
float4 g_DepthLight;
float4 g_DepthDark;
float g_DepthMaxDist < Default( 1.0 ); >;
float g_Lerp;
float g_DoTint;
float g_NoiseCutoff;
float4 g_NoiseScroll;
float g_FoamDist < Default( 1.0 ); >;
float g_DistortionAmount;
float4 g_FoamColor;
float4 g_Tint;
float g_DepthContrast < Default( 1.0 ); >;
float g_DepthRange < Default( 1.0 ); >;
// Whirlpools
float g_Swirl_Scale;
float g_Swirl_Length_Scale;
float g_Swirl_Rotation_Speed;
float g_Swirl_Brightness;
float4 g_Water_Colour_Rim;
float4 g_Water_Colour_Centre;
float4 g_Swirl_Colour;
float4 g_Swirl_Texture_TexelSize < Default4( 1.0, 1.0, 1.0, 1.0 ); >;
// The puke wave
float4 g_Noise01UVTile;
float4 g_Noise02UVTile;
float4 g_Tex1SpeedXY;
float4 g_Tex2SpeedXY;
float g_1stTexStep;
float g_2ndTexStep;
float4 g_Color_0;
float4 g_Color_1;
float4 g_Color_2;
float g_VerticalMaskOffset;
float g_VerticalMaskDistribution;
float4 g_Noise01_TexelSize < Default4( 1.0, 1.0, 1.0, 1.0 ); >;
float4 g_Noise02_TexelSize < Default4( 1.0, 1.0, 1.0, 1.0 ); >;
// Moonlit terrain: its mask held at its edges, or repeating, as the material's picture is set.
float g_DistortSpeed;
float4 g_DistortTiling;
float4 g_DistortOffset;
float g_DistortionIntensity;
float4 g_MoonColor;
float4 g_MoonTIlingXY;
float4 g_MoonOffsetXY;
float g_MoonIntensity;
float g_flWater2Clamped;
// The pool's pictures' tiling and offset (Unity's _ST).
float4 g_vWater0ST < Default4( 1.0, 1.0, 0.0, 0.0 ); >;
float4 g_vWater1ST < Default4( 1.0, 1.0, 0.0, 0.0 ); >;

[shader( "pixel" )] PS_OUTPUT MainPs( PS_INPUT i )
{
	float2 uv = float2( i.vTextureCoords.x, 1.0 - i.vTextureCoords.y );
	float t = g_flTime;
	float3 colour = 0;
	float alpha = 1.0;

#if ( S_WATER == 0 )
	// Dark, medium and light water from the picture's red, shadows drifting over it from its green, and ripples from
	// its blue overlaid in their colour.
	float shade = PICTURE( g_tWater0, uv * g_Water_Shadow_Scale.xy + t * g_Water_Shadow_Speed * 0.1 ).g;
	float shadow = 1.0 - Smooth( saturate( shade * 1.85185182 ) );
	float body = PICTURE( g_tWater0, uv * g_Water_Texture_Scale.xy ).r;
	float distortion = PICTURE( g_tWater0, uv * g_Ripple_Distortion_Scale.xy ).g;
	colour = lerp( g_Dark_Water_Colour.rgb, g_Medium_Water_Colour.rgb, Smooth( saturate( body * 2.22222233 ) ) );
	colour = lerp( colour, g_Light_Water_Colour.rgb, Smooth( saturate( ( body - 0.2 ) * 1.25 ) ) );
	colour = lerp( colour, colour * g_Medium_Water_Colour.rgb, abs( shadow ) );
	float2 bent = uv + g_Ripple_Distortion_Intensity * 0.1 * ( distortion - uv );
	float ripple = PICTURE( g_tWater0, bent * g_Ripple_Scale.xy + t * g_Water_Speed.xy * 0.1 ).b;
	colour = lerp( colour, Overlay( colour, g_Ripple_Colour.rgb ), ripple );
#elif ( S_WATER == 1 || S_WATER == 2 )
	// From the bottom colour up to the top's, foam in the noise's bright patches, froth along the middle.
	float flow = t * g_Waterfall_Flow_Speed * 0.1;
	float bend = PICTURE( g_tWater1, uv * float2( 4.0, 0.7 ) + flow ).g;
	float2 bent = uv + g_Water_Distortion_Amount * 0.01 * ( bend - uv );
	float froth = PICTURE( g_tWater0, uv * g_Foam_Noise_Tiling.xy + flow ).r;
	float3 water = PICTURE( g_tWater1, bent * g_Water_Noise_Tiling.xy + float2( 0.0, flow ) ).rgb;
	float light = step( 0.61, water.g ), dark = 1.0 - step( 0.43, water.b );
	float3 body = lerp( g_Waterfall_Bottom_Colour.rgb, g_Waterfall_Top_Colour.rgb, pow( abs( uv.y ), g_Colour_Blend_Point ) );
#if ( S_WATER == 1 )
	colour = lerp( body, g_Waterfall_Bottom_Colour.rgb * 0.95, light );
	colour = lerp( colour, lerp( g_Foam_Colour_Dark.rgb, g_Foam_Colour_Light.rgb, uv.y * uv.y ), dark );
#else
	colour = lerp( body, Overlay( g_Foam_Colour_Light.rgb, body ), light );
	colour = lerp( colour, Overlay( body, g_Foam_Colour_Dark.rgb ), dark );
#endif
	float from = g_Water_Froth_Amount - 3.42;
	float frothing = ( abs( uv.y - 0.5 ) * ( 5.47 - from ) + from ) * froth;
	colour = lerp( colour, g_Water_Froth_Colour.rgb, step( g_Froth_Noise_Density, frothing ) );
	float edge = PICTURE( g_tWater1, float2( uv.x, uv.y * 0.11 ) ).r;
	alpha = lerp( 1.0, uv.y * 6.0 / g_Alpha_Softness - g_Alpha_Clip_Point + edge * edge, abs( sign( g_Alpha_Clipping ) ) );
#elif ( S_WATER == 3 )
	// A splash's rim, as wide as the material says, rippled by noise rising through it.
	float below = 1.0 - uv.y;
	float2 rise = float2( 0.0, t * g_MainRippleSpeed );
	float level = abs( below ) + PICTURE( g_tWater0, uv * g_Noise_Tiling.xy + rise ).r;
	level += PICTURE( g_tWater0, uv * g_Noise_Tiling.xy * 2.0 + rise ).g * pow( abs( below ), 0.47 );
	alpha = Smooth( saturate( ( level - ( g_Ripple_Width + 0.93 ) ) * 5.88235235 ) );
	colour = g_Ripple_Colour.rgb;
#elif ( S_WATER == 4 )
	// Rings travelling out along V, broken up by noise, as thick as the material says.
	float wave = sin( uv.y * g_Ripple_Frequency + t * g_Ripple_Speed );
	float noise = PICTURE( g_tWater0, uv * g_Noise_Scale.xy ).g;
	float below = 1.0 - uv.y;
	float level = ( pow( abs( below ), 2.71 ) + noise ) * abs( below ) + wave;
	alpha = step( 2.5 - g_Ripple_Thickness, level );
	colour = g_Ripple_Colour.rgb;
#elif ( S_WATER == 5 )
	// Waves washing up the sand and back, wetting it as they go.
	float swell = sin( t * g_Wave_Speed );
	float reach = Smooth( saturate( ( swell + 0.54 ) * 1.01010096 ) );
	float wet = PICTURE( g_tWater0, float2( uv.x, uv.y * 10.0 + ( swell + 1.2 ) * -0.515 - 7.85 ) ).r;
	float3 sand = lerp( g_Wet_Sand.rgb, g_Sand.rgb, lerp( wet, 1.0, reach ) );
	float3 wave = lerp( g_Wave_Colour.rgb, 1.0, swell );
	float foam = PICTURE( g_tWater2, float2( uv.x * 0.2 + t * g_Wave_Scroll_Speed, uv.y * 0.7 + ( swell + 1.0 ) * -0.145 + 0.4 ) ).b;
	float front = PICTURE( g_tWater1, float2( uv.x, uv.y * 10.0 + ( swell + 1.0 ) * -2.05 - 5.0 ) ).r;
	colour = lerp( wave, sand, front );
	alpha = foam + front;
#elif ( S_WATER == 6 )
	// Deeper towards the middle, with foam where noise, bent by a second picture, rises above the depth.
	float2 bend = PICTURE( g_tWater0, uv * g_vWater0ST.xy + g_vWater0ST.zw ).xy * 2.0 - 1.0;
	float noise = PICTURE( g_tWater1, uv * g_vWater1ST.xy + g_vWater1ST.zw + t * g_NoiseScroll.xy + bend * g_DistortionAmount ).b;
	float depth = saturate( 1.0 - pow( length( uv * 2.0 - 1.0 ), g_DepthContrast ) * g_DepthRange );
	float cutoff = saturate( depth / g_FoamDist ) * g_NoiseCutoff - 0.05;
	float foam = Smooth( saturate( ( noise - cutoff ) * 10.0 ) );
	float4 pool = lerp( g_DepthLight, g_DepthDark, saturate( depth / g_DepthMaxDist ) ) + g_FoamColor * foam;
	float grey = dot( pool.rgb, float3( 0.299, 0.587, 0.114 ) );
	float3 tinted = ( pool.rgb + ( grey - pool.rgb ) * 0.91 ) * 1.3 * g_Tint.rgb;
	colour = lerp( pool.rgb, lerp( pool.rgb, tinted, g_Lerp ), 1.0 - abs( sign( g_DoTint - 1.0 ) ) );
#elif ( S_WATER == 7 )
	// A whirlpool: its picture wound round the middle, turning, lit in streaks travelling inward, over water from
	// the centre's colour out to the rim's.
	float2 from = uv - 0.5;
	float around = atan2( from.x, from.y ) * g_Swirl_Length_Scale;
	float out_ = length( from ), wound = out_ * g_Swirl_Scale;
	float2 at = float2( t * g_Swirl_Rotation_Speed + wound * 1.5, around * 0.159154952 + wound * 1.5 );
	float swirl = step( 0.23, PICTURE_TEXEL( g_tWater0, TexelMiddle( at, g_Swirl_Texture_TexelSize ) ).r );
	float fade = pow( abs( wound * 1.03092778 ), 0.77 );
	float reach = min( out_ * 2.38095236, 1.0 );
	float streak = frac( t * g_Swirl_Rotation_Speed * 3.0 + wound * 6.0 ) * reach;
	float amount = swirl * ( 1.0 - fade ) * streak * min( fade, 1.0 ) * g_Swirl_Brightness;
	float3 water = lerp( g_Water_Colour_Centre.rgb, g_Water_Colour_Rim.rgb, pow( reach, g_Colour_Blend_Point ) );
	colour = lerp( water, g_Swirl_Colour.rgb, abs( amount ) );
#elif ( S_WATER == 8 )
	// Two noises scrolling, each cut at a step: the second's cut shows the wave, the first's adds a colour to it.
	float2 first = uv * g_Noise01UVTile.xy + t * g_Tex1SpeedXY.xy, second = uv * g_Noise02UVTile.xy + t * g_Tex2SpeedXY.xy;
	float inverse = 1.0 - PICTURE_TEXEL( g_tWater0, TexelMiddle( first, g_Noise01_TexelSize ) ).r;
	float cut = step( PICTURE_TEXEL( g_tWater1, TexelMiddle( second, g_Noise02_TexelSize ) ).r, g_2ndTexStep );
	float marked = step( inverse, g_1stTexStep );
	alpha = saturate( ( uv.y - g_VerticalMaskOffset ) * g_VerticalMaskDistribution * ( cut + marked ) );
	colour = lerp( g_Color_1.rgb, g_Color_0.rgb, inverse ) + g_Color_2.rgb * marked;
#elif ( S_WATER == 9 )
	// The terrain's picture, with the moon's light laid over it through a mask that a drifting picture bends.
	float bend = PICTURE( g_tWater1, uv * g_DistortTiling.xy + g_DistortOffset.xy + float2( 0.0, g_DistortSpeed * t ) ).x;
	float2 moon = uv * g_MoonTIlingXY.xy + g_MoonOffsetXY.xy + bend * g_DistortionIntensity;
	float mask = lerp( PICTURE( g_tWater2, moon ).x, PICTURE_CLAMPED( g_tWater2, moon ).x, g_flWater2Clamped );
	float lit = moon.y * mask;
	colour = PICTURE( g_tWater0, uv ).rgb + saturate( lit ) * lit * g_MoonColor.rgb * g_MoonIntensity;
#endif

	FinalCombinerInput_t surface = PS_CommonProcessing( i );
	surface.vDiffuseColor = 0;
	surface.vSpecularColor = 0;
	// The game draws to a target without HDR (its pipeline's m_SupportsHDR is off), which holds what a shader writes
	// to 0..1 before blending: a shore's foam and front together, or a waterfall's softened edge, can't go past.
	surface.vEmissive = saturate( colour );
	surface.flOpacity = saturate( alpha );
	return PS_FinalCombiner( surface );
}

#endif // PS
