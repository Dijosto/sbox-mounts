// The effect shaders of Bloons TD 6's towers, bloons, projectiles and maps that draw more than a picture: flames, glows,
// wind, dissolving bosses, waving flags, drifting clouds and skies, worked out as the game's own shaders work them out.
// F_EFFECT says which. Every value is the material's property of the same name with g in front of it (g_Speed for
// _Speed), its colours made linear; a picture's tiling and offset are g<name>_ST and its size g<name>_TexelSize, as
// Unity gives them. The pictures are g_tEffect0 to g_tEffect3 in the order the material's loader lists them. Unity's
// UVs run up where ours run down, so the sums are done in Unity's and every picture is read the other way up; positions
// and directions are Unity's too (metres, y up). F_TRANSLUCENT says the game blends it, and F_EFFECT_BLEND how: over,
// added, or premultiplied.
#include "sbox/pass.slangh"

Mode( Forward );
Mode( Depth, S_MODE_DEPTH );

#include "sbox/features.slangh"
Feature( F_EFFECT, 0..50( 0="Flag", 1="Molotov", 2="ParticleGlow", 3="WindBoost", 4="Ethereal", 5="FireballCore", 6="Dissolve", 7="PhayzeCamoDownURP", 8="PhayzeCamoDownDamage", 9="BenjaminMatrix", 10="DroneLight", 11="ColorChange", 12="WorldGradient", 13="CloudMove", 14="Cloud02", 15="Cloud1", 16="Aurora", 17="GodRay", 18="UnlitScrolling", 19="VertexMoveWPOXZ", 20="TexturesLerp", 21="UnlitWithDiffuseLerp", 22="TwoTextureLerp", 23="WPOShadow", 24="FakeLit", 25="MonkeyBoostDiscoFloor", 26="SimpleFresnel", 27="ScrollingCutOut", 28="ScrollingTransparentCutOut", 29="SkyChange", 30="PhayzeSky", 31="SkyGradient", 32="Flame", 33="BottomGlow", 34="ColorSwap", 35="CircusGunFire", 36="3DMoabDesaturate", 37="Gradient_3Color", 38="GrayscaleShader", 39="SpikyBall", 40="ChameleonShader", 41="FireStorm", 42="Inferno", 43="MatrixRune", 44="Ghost", 45="CartoonParticle", 46="Explosion", 47="Dissolve_Particle_Alpha", 48="Dissolve_Particle_Additive", 49="CartoonAddictive", 50="Butterfly" ), "Effect" );
Feature( F_TRANSLUCENT, 0..1, "Blending" );
Feature( F_EFFECT_BLEND, 0..2( 0="Over", 1="Added", 2="Premultiplied" ), "Blending" );
FeatureRule( Requires1( F_EFFECT_BLEND, F_TRANSLUCENT ), "Blends only what is translucent" );

StaticCombo( S_EFFECT, F_EFFECT, Sys( ALL ) );
StaticCombo( S_TRANSLUCENT, F_TRANSLUCENT, Sys( ALL ) );
StaticCombo( S_EFFECT_BLEND, F_EFFECT_BLEND, Sys( ALL ) );
#define MATERIAL_CONTROLLED_BACKFACES 1
#define S_ALPHA_TEST 0
// No lighting and no reflections: the colour drawn is the one worked out.
#define S_UNLIT 1
#include "sbox/system.slangh"
#include "sbox/shading.slangh"

struct VS_INPUT
{
	#include "sbox/standard_vertex_input.slangh"
	// The mesh's own colours, as the game's shaders read them (white where it has none).
	float4 vColor : COLOR0 < Semantic( Color ); >;
};

struct PS_INPUT
{
	#include "sbox/standard_pixel_input.slangh"
	// What an effect works out at its vertices for its pixels, and where the pixel is in its renderer's own object.
	float4 vCarried : TEXCOORD14;
	float3 vObjectPosition : TEXCOORD15;
};

float g_flUnitScale < Default( 1.0 ); >;

// The pictures, which some effects read at their vertices too.
#define COLOR_SAMPLER_DEFINED
Texture2D g_tColor < Channel( RGBA, Box( TextureColor ), Srgb ); OutputFormat( BC7 ); SrgbRead( true ); >;
Texture2D g_tEffect0 < Channel( RGBA, Box( TextureEffect0 ), Srgb ); OutputFormat( BC7 ); SrgbRead( true ); >;
Texture2D g_tEffect1 < Channel( RGBA, Box( TextureEffect1 ), Srgb ); OutputFormat( BC7 ); SrgbRead( true ); >;
Texture2D g_tEffect2 < Channel( RGBA, Box( TextureEffect2 ), Srgb ); OutputFormat( BC7 ); SrgbRead( true ); >;
Texture2D g_tEffect3 < Channel( RGBA, Box( TextureEffect3 ), Srgb ); OutputFormat( BC7 ); SrgbRead( true ); >;
#include "sbox/samplers.slangh"

float3 UnityOf( float3 engine ) { return float3( -engine.y, engine.z, engine.x ); }
float3 EngineOf( float3 unity ) { return float3( unity.z, -unity.x, unity.y ); }

// Shader Graph's noise, hashed the way its deterministic nodes hash. Material values are chosen between with lerp,
// not branched on: a GPU-driven draw can't branch on them.
float EffectHash( float2 p )
{
	uint2 v = uint2( int2( round( p ) ) );
	v.y ^= 1103515245u;
	v.x += v.y;
	v.x *= v.y;
	v.x ^= v.x >> 5u;
	v.x *= 0x27d4eb2du;
	return float( v.x >> 8u ) * ( 1.0 / float( 0x00ffffff ) );
}

float ValueNoise( float2 uv )
{
	float2 i = floor( uv ), f = frac( uv );
	f = f * f * ( 3.0 - 2.0 * f );
	float bottom = lerp( EffectHash( i ), EffectHash( i + float2( 1, 0 ) ), f.x );
	float top = lerp( EffectHash( i + float2( 0, 1 ) ), EffectHash( i + float2( 1, 1 ) ), f.x );
	return lerp( bottom, top, f.y );
}

float SimpleNoise( float2 uv, float scale )
{
	return ValueNoise( uv * scale ) * 0.125 + ValueNoise( uv * scale * 0.5 ) * 0.25 + ValueNoise( uv * scale * 0.25 ) * 0.5;
}

float2 GradientDirection( float2 p )
{
	float x = EffectHash( p );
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

// A particle drawn in these is one object of its own: its renderer gives it the numbers Unity packs after its UV (its
// custom data and the like, in order) and which frame of a sheet it shows (Unity's UV scale and offset).
float4 g_vUnityParticleStreams < Attribute( "UnityParticleStreams" ); Default4( 0.0, 0.0, 0.0, 0.0 ); >;
// The part of its picture a particle shows: Unity's UV scale less one, and offset. Zero, as draws that don't set it
// read it, is the whole picture.
float4 g_vUnityParticleSheet < Attribute( "UnityParticleSheet" ); Default4( 0.0, 0.0, 0.0, 0.0 ); >;

// What each effect reads of its material.
// unlit/Flag
float4 g_MainTex_ST < Default4( 1.0, 1.0, 0.0, 0.0 ); >;
float g_Frequency < Default( 1.0 ); >;
float g_Amplitude < Default( 1.0 ); >;
float g_Speed < Default( 1.0 ); >;
float g_Stiffness < Default( 1.0 ); >;
// Shader Graphs/Molotov
float4 g_Flame_Light_Colour < Default4( 1.0, 0.8313726, 0.0, 1.0 ); >;
float g_Blend_Point < Default( 1.0 ); >;
float4 g_Flame_Dark_Colour < Default4( 1.0, 0.3333333, 0.0, 1.0 ); >;
float g_Distortion_Amount < Default( 0.0 ); >;
float4 g_Flame_Movement_Tiling < Default4( 1.0, 1.0, 0.0, 0.0 ); >;
float g_Flame_Speed < Default( 1.3 ); >;
float4 g_Inner_Flame_Secondary_Colour < Default4( 1.0, 0.9113284, 0.4764151, 1.0 ); >;
float g_Inner_Flame_Secondary_Size < Default( 0.0 ); >;
float g_Inner_Flame_Size < Default( 0.0 ); >;
float4 g_Inner_Flame_Colour < Default4( 1.0, 0.9587088, 0.759434, 1.0 ); >;
float g_Ember_Culling < Default( 4.5 ); >;
float g_Ember_Size < Default( 6.0 ); >;
float g_Alpha_Clipping < Default( 0.0 ); >;
// Shader Graph's legacy Gradient Noise node (the mod-289 permutation hash, not the deterministic one).
float2 MolotovGradientDirection( float2 p )
{
	p = p % 289.0;
	float x = ( 34.0 * p.x + 1.0 ) * p.x % 289.0 + p.y;
	x = ( 34.0 * x + 1.0 ) * x % 289.0;
	x = frac( x / 41.0 ) * 2.0 - 1.0;
	return normalize( float2( x - floor( x + 0.5 ), abs( x ) - 0.5 ) );
}
float MolotovGradientNoise( float2 at, float scale )
{
	float2 p = at * scale;
	float2 ip = floor( p );
	float2 fp = frac( p );
	float d00 = dot( MolotovGradientDirection( ip ), fp );
	float d01 = dot( MolotovGradientDirection( ip + float2( 0.0, 1.0 ) ), fp - float2( 0.0, 1.0 ) );
	float d10 = dot( MolotovGradientDirection( ip + float2( 1.0, 0.0 ) ), fp - float2( 1.0, 0.0 ) );
	float d11 = dot( MolotovGradientDirection( ip + float2( 1.0, 1.0 ) ), fp - float2( 1.0, 1.0 ) );
	fp = fp * fp * fp * ( fp * ( fp * 6.0 - 15.0 ) + 10.0 );
	return lerp( lerp( d00, d01, fp.y ), lerp( d10, d11, fp.y ), fp.x ) + 0.5;
}
// Shader Graphs/ParticleGlow
float4 g_Tint < Default4( 0.7254902, 0.7254902, 0.7254902, 0.5019608 ); >;
float g_Glow < Default( 1.0 ); >;
float g_pow < Default( 0.5 ); >;
float4 g_Tiling < Default4( 1.0, 1.0, 0.0, 0.0 ); >;
float4 g_Offset_Vector < Default4( 0.0, 0.0, 0.0, 0.0 ); >;
// Shader Graphs/WindBoost
float4 g_Wind_Color < Default4( 1.0, 1.0, 1.0, 1.0 ); >;
float4 g_Wind_Tiling < Default4( 3.0, 3.0, 0.0, 0.0 ); >;
float4 g_Speed_Vector < Default4( 2.0, 2.0, 0.0, 0.0 ); >;
float g_WindOpacity < Default( 0.5 ); >;
float4 g_Texture2D_ST < Default4( 1.0, 1.0, 0.0, 0.0 ); >;
// Shader Graphs/Ethereal
float g_Opacity < Default( 0.0 ); >;
float4 g_Tiling1 < Default4( 0.005, 1.0, 0.0, 0.0 ); >;
float4 g_Colour2 < Default4( 0.282353, 0.6980392, 0.2588235, 0.0 ); >;
float4 g_Colour3 < Default4( 0.0, 0.254902, 0.01176471, 0.0 ); >;
// Shader Graphs/FireballCore
float4 g_FresInner < Default4( 1.0, 0.3568628, 0.1764706, 0.0 ); >;
float4 g_FresOuter < Default4( 1.0, 0.9058824, 0.5058824, 0.0 ); >;
float4 g_FlameColor < Default4( 1.0, 0.8626189, 0.4575472, 0.0 ); >;
float g_InnerIntensity < Default( 1.0 ); >;
float g_OuterIntensity < Default( 1.0 ); >;
float g_Pulse_Intensity < Default( 1.0 ); >;
// Shader Graphs/Dissolve
float g_Swipe < Default( 0.0 ); >;
float4 g_LineColor < Default4( 0.0, 0.5074851, 0.5754717, 0.0 ); >;
float4 g_TintColor < Default4( 0.02352941, 0.3490196, 0.1411765, 1.0 ); >;
// Shader Graphs/PhayzeCamoDownURP
float4 g_CloudTiling2 < Default4( 1.0, 1.0, 0.0, 0.0 ); >;
float4 g_CloudTiling1 < Default4( -1.0, -1.0, 0.0, 0.0 ); >;
float g_CloudPanSpeed < Default( 1.0 ); >;
float g_CloudOpacity < Default( 0.0 ); >;
float4 g_ColourTiling < Default4( 2.0, 2.0, 0.0, 0.0 ); >;
float4 g_Twin1Colour < Default4( 0.0, 0.0, 0.0, 0.0 ); >;
float4 g_Twin2Colour < Default4( 0.0, 0.0, 0.0, 0.0 ); >;
float4 g_StarTiling1 < Default4( 1.0, 1.0, 0.0, 0.0 ); >;
float4 g_StarTiling2 < Default4( -1.0, -1.0, 0.0, 0.0 ); >;
float g_StarCycleSpeed < Default( 2.0 ); >;
float g_Lerp < Default( 0.0 ); >;
// Shader Graphs/PhayzeCamoDownDamage
float g_StaticScale < Default( 300.0 ); >;
// Shader Graph's legacy Gradient Noise node (the mod-289 permutation hash, not the deterministic one).
float2 PhayzeCamoDownDamageGradientDirection( float2 p )
{
	p = p % 289.0;
	float x = ( 34.0 * p.x + 1.0 ) * p.x % 289.0 + p.y;
	x = ( 34.0 * x + 1.0 ) * x % 289.0;
	x = frac( x / 41.0 ) * 2.0 - 1.0;
	return normalize( float2( x - floor( x + 0.5 ), abs( x ) - 0.5 ) );
}
float PhayzeCamoDownDamageGradientNoise( float2 at, float scale )
{
	float2 p = at * scale;
	float2 ip = floor( p );
	float2 fp = frac( p );
	float d00 = dot( PhayzeCamoDownDamageGradientDirection( ip ), fp );
	float d01 = dot( PhayzeCamoDownDamageGradientDirection( ip + float2( 0.0, 1.0 ) ), fp - float2( 0.0, 1.0 ) );
	float d10 = dot( PhayzeCamoDownDamageGradientDirection( ip + float2( 1.0, 0.0 ) ), fp - float2( 1.0, 0.0 ) );
	float d11 = dot( PhayzeCamoDownDamageGradientDirection( ip + float2( 1.0, 1.0 ) ), fp - float2( 1.0, 1.0 ) );
	fp = fp * fp * fp * ( fp * ( fp * 6.0 - 15.0 ) + 10.0 );
	return lerp( lerp( d00, d01, fp.y ), lerp( d10, d11, fp.y ), fp.x ) + 0.5;
}
// BenjaminMatrix
float g_CellSize < Default( 1.0 ); >;
float g_OffsetY < Default( 0.0 ); >;
float4 g_DisplaceDirection < Default4( 0.0, 1.0, 0.0, 0.0 ); >;
float g_Transform < Default( 0.0 ); >;
// Unlit/DroneLight
float g_FlashSpeed < Default( 0.0 ); >;
float g_FlashOnOff < Default( 0.0 ); >;
float4 g_ColorTint < Default4( 0.1, 0.1, 0.1, 1.0 ); >;
// Unlit/ColorChange
float4 g_Color01 < Default4( 0.2, 0.5764706, 0.5882353, 1.0 ); >;
float4 g_Color02 < Default4( 0.9215687, 0.7098039, 0.6470588, 1.0 ); >;
float4 g_Color03 < Default4( 0.2784314, 0.4156863, 0.5882353, 1.0 ); >;
float g_LerpTex1Tex2 < Default( 0.0 ); >;
float g_LerpTex2Tex3 < Default( 0.0 ); >;
float g_LerpTex3Tex1 < Default( 0.0 ); >;
float g_Brightness < Default( 1.0 ); >;
float g_Saturation < Default( 1.0 ); >;
// Unlit/WorldGradient
float g_Multi < Default( 1.0 ); >;
float g_Offset < Default( 0.0 ); >;
float4 g_Color1 < Default4( 0.7167467, 0.764151, 0.5082325, 0.0 ); >;
float4 g_Color2 < Default4( 1.0, 0.5251994, 0.3160377, 0.0 ); >;
float4 g_Color3 < Default4( 0.2495995, 0.6373566, 0.745283, 0.0 ); >;
float g_Darker < Default( 0.5 ); >;
float g_Bright < Default( 1.0 ); >;
// Shader Graphs/CloudMove
float g_Min < Default( 0.0 ); >;
float g_Max < Default( 0.0 ); >;
float g_Strength < Default( 2.0 ); >;
float4 g_Color_Top < Default4( 1.0, 1.0, 1.0, 0.0 ); >;
float4 g_Color_Bottom < Default4( 1.0, 1.0, 1.0, 0.0 ); >;
float4 g_Rim_Color < Default4( 1.0, 1.0, 1.0, 0.0 ); >;
float4 g_Color_Under < Default4( 1.0, 1.0, 1.0, 0.0 ); >;
float g_Above_Lighting < Default( 1.0 ); >;
float g_Under_Lighting < Default( 1.0 ); >;
float g_Night_Time_Lerp < Default( 0.0 ); >;
float g_Flow_Speed < Default( 1.0 ); >;
float g_Flow_Strength < Default( 1.0 ); >;
float g_Turbulence < Default( 1.0 ); >;
float g_Flow_Spread < Default( 3.0 ); >;
// Unity's _MainLightPosition: the way to the game's one main light, 'DIrectionalLight' in its shared asset references.
static const float3 CloudMoveToLight = float3( -0.5771728, 0.5974860, -0.5566704 );
// Shader Graph's Voronoi node (deterministic Tchou hash), distance output only: the distance to the nearest of the
// cells' moving points.
float CloudMoveVoronoi( float2 at, float angleOffset, float cellDensity )
{
	float2 p = at * cellDensity;
	float2 g = floor( p );
	float2 f = frac( p );
	float nearest = 8.0;
	for ( int y = -1; y <= 1; y++ )
	{
		for ( int x = -1; x <= 1; x++ )
		{
			float2 lattice = float2( x, y );
			uint2 v = uint2( int2( g + lattice ) );
			v.y ^= 1103515245u;
			v.x += v.y;
			v.x *= v.y;
			v.x ^= v.x >> 5u;
			v.x *= 0x27d4eb2du;
			float hashSin = float( ( v.y ^ ( v.x << 3u ) ) >> 8u ) * angleOffset * ( 1.0 / float( 0x00ffffff ) );
			float hashCos = float( v.x >> 8u ) * angleOffset * ( 1.0 / float( 0x00ffffff ) );
			float2 cellPoint = float2( sin( hashSin ), cos( hashCos ) ) * 0.5 + lattice - f + 0.5;
			float d = length( cellPoint );
			if ( d < nearest )
				nearest = d;
		}
	}
	return nearest;
}
// NinjaKiwi/BTD6/Cloud02
float g_ScrollSpeed < Default( 1.0 ); >;
float g_NoiseScale < Default( 0.1 ); >;
float g_NoiseScale1 < Default( 1.0 ); >;
float g_NoiseScale2 < Default( 0.5 ); >;
float4 g_Color0 < Default4( 0.0, 0.0, 0.0, 0.0 ); >;
float g_CloudBrightness < Default( 30.0 ); >;
float g_Cut < Default( 0.04 ); >;
float g_StepMax < Default( 0.0 ); >;
float g_StepOffset < Default( 0.0 ); >;
// Shader Graphs/Cloud1
float4 g_Color_0 < Default4( 0.0, 0.0, 0.0, 0.0 ); >;
float4 g_Color_1 < Default4( 1.0, 1.0, 1.0, 0.0 ); >;
float g_Light_Brightness < Default( 30.0 ); >;
float g_Scroll_Speed < Default( 10.0 ); >;
float g_Noise_Scale < Default( 0.1 ); >;
float g_Noise_Scale_1 < Default( 1.0 ); >;
float g_Noise_Scale_2 < Default( 0.5 ); >;
// Shader Graphs/Aurora
float g_NoiseSpeed < Default( 0.1 ); >;
float g_Dissolve < Default( -0.36 ); >;
float g_Alpha < Default( 1.07 ); >;
float g_MaskPower < Default( 1.25 ); >;
float4 g_Color < Default4( 0.3683745, 1.0, 0.2311321, 0.0 ); >;
float4 g_NoiseTiling < Default4( -0.1, 8.39, 0.0, 0.0 ); >;
// NinjaKiwi/BTD6/GodRay
float4 g_Noise_ST < Default4( 1.0, 1.0, 0.0, 0.0 ); >;
float g_BottomCut < Default( 17.78 ); >;
float g_SideCut < Default( 0.912 ); >;
float g_SideOpacity < Default( 1.3 ); >;
float g_OverallOpacity < Default( 10.0 ); >;
float4 g_BeamColor < Default4( 0.8396226, 0.6610465, 0.01980242, 0.0 ); >;
// NinjaKiwi/BTD6/UnlitScrolling
float g_Rate < Default( 1.0 ); >;
float4 g_Scroll < Default4( 0.0, 0.0, 0.0, 0.0 ); >;
float4 g_Flip < Default4( 0.0, 0.0, 0.0, 0.0 ); >;
// NinjaKiwi/BTD6/VertexMoveWPOXZ
float g_WorldRandomScale < Default( 0.06 ); >;
float g_BendAmountX < Default( 0.09411767 ); >;
float g_BendAmountZ < Default( 0.09411767 ); >;
// NinjaKiwi/Textures Lerp
// Shader Graphs/UnlitWithDiffuseLerp
// TwoTextureLerp
float4 g_TextureSample0_ST < Default4( 1.0, 1.0, 0.0, 0.0 ); >;
float4 g_TextureSample1_ST < Default4( 1.0, 1.0, 0.0, 0.0 ); >;
// Shader Graphs/WPOShadow
float g_GradientPos < Default( -5.5 ); >;
float g_GradientPos1 < Default( 1.0 ); >;
// Shader Graphs/FakeLit
float g_WorldXOffset < Default( 0.0 ); >;
float g_WorldZOffset < Default( 0.0 ); >;
float g_WorldScale < Default( 1.0 ); >;
float g_Mul < Default( 1.0 ); >;
float g_Pow < Default( 1.0 ); >;
// Shader Graphs/MonkeyBoostDiscoFloor
float g_HueShift < Default( 50.0 ); >;
// Shader Graphs/SimpleFresnel
float g_Intensity < Default( 1.0 ); >;
float4 g_Light_Colour < Default4( 1.0, 1.0, 1.0, 0.0 ); >;
float g_Fresnel_Pow < Default( 2.47 ); >;
// Unity's _MainLightPosition: the way to the game's one main light, 'DIrectionalLight' in its shared asset
// references (rotation 0.4699, 0.0288, 0.5730, 0.6708, the only light at full intensity), in Unity's world.
static const float3 SimpleFresnelToLight = float3( -0.5771728, 0.5974860, -0.5566704 );
// Shader Graphs/ScrollingCutOut
float4 g_Direction < Default4( 0.0, 0.0, 0.0, 0.0 ); >;
float g_Clip_Threshold < Default( 0.0 ); >;
float4 g_Scale < Default4( 0.0, 0.0, 0.0, 0.0 ); >;
// Shader Graphs/ScrollingTransparentCutOut
// Unlit/SkyChange
float4 g_Sky1Color1 < Default4( 0.2783019, 0.8342768, 1.0, 1.0 ); >;
float4 g_Sky1Color2 < Default4( 0.2783019, 0.8342768, 1.0, 1.0 ); >;
float4 g_Sky2Color1 < Default4( 0.2783019, 0.8342768, 1.0, 1.0 ); >;
float4 g_Sky2Color2 < Default4( 0.2783019, 0.8342768, 1.0, 1.0 ); >;
float4 g_Sky3Color1 < Default4( 0.2783019, 0.8342768, 1.0, 1.0 ); >;
float4 g_Sky3Color2 < Default4( 0.2783019, 0.8342768, 1.0, 1.0 ); >;
float g_GradientPosition < Default( 1.0 ); >;
// Shader Graphs/PhayzeSky
float g_Cloud_Opacity < Default( 0.5 ); >;
float4 g_Cloud_Tiling_1 < Default4( -1.0, -1.0, 0.0, 0.0 ); >;
float4 g_Cloud_Tiling_2 < Default4( 1.0, 1.0, 0.0, 0.0 ); >;
float g_Cloud_Pan_Speed < Default( 0.9 ); >;
float4 g_Cloud_Colour_1 < Default4( 1.0, 1.0, 1.0, 0.0 ); >;
float4 g_Cloud_Colour_2 < Default4( 1.0, 1.0, 1.0, 0.0 ); >;
float g_Star_Fade_speed < Default( 3.0 ); >;
float4 g_Star_Tiling_1 < Default4( 1.0, 1.0, 0.0, 0.0 ); >;
float4 g_Star_Tiling_2 < Default4( -1.0, -1.0, 0.0, 0.0 ); >;
// NinjaKiwi/BTD6/SkyGradient
float4 g_ColorTop < Default4( 1.0, 1.0, 1.0, 1.0 ); >;
float4 g_ColorMid < Default4( 1.0, 1.0, 1.0, 1.0 ); >;
float4 g_ColorBot < Default4( 1.0, 1.0, 1.0, 1.0 ); >;
float g_Middle < Default( 1.0 ); >;
float g_speedX < Default( 0.0 ); >;
float4 g_CloudUVOffset < Default4( 1.0, 1.0, 0.0, 0.0 ); >;
float4 g_MoonColor < Default4( 1.0, 1.0, 1.0, 1.0 ); >;
// NinjaKiwi/BTD6/Flame
float g_Cutoff < Default( 0.5 ); >;
float4 g_Mask_ST < Default4( 1.0, 1.0, 0.0, 0.0 ); >;
float4 g_FireNoise_ST < Default4( 1.0, 1.0, 0.0, 0.0 ); >;
float g_FlameSpeed < Default( 0.0 ); >;
float g_OverlyPow < Default( 2.0 ); >;
float g_MaskPow < Default( 2.0 ); >;
float g_NoisePow < Default( 1.0 ); >;
float g_OuterClip < Default( 0.06 ); >;
float g_MiddleClip < Default( 0.34 ); >;
float g_InnerClip < Default( 0.5 ); >;
float4 g_NoiseFlame < Default4( 0.8396226, 0.6610465, 0.01980242, 0.0 ); >;
float4 g_BaseFlame < Default4( 0.9339623, 0.2580341, 0.09251513, 0.0 ); >;
float g_BaseFlameIntensity < Default( 1.0 ); >;
float4 g_InnerFlame < Default4( 1.0, 1.0, 1.0, 0.0 ); >;
float g_InnerFlameIntensity < Default( 1.0 ); >;
// NinjaKiwi/BTD6/BottomGlow
float g_TintIntensity < Default( 0.0 ); >;
float4 g_GlowColor < Default4( 0.0, 0.0, 0.0, 0.0 ); >;
float g_GlowIntensity < Default( 0.0 ); >;
float g_StartingPoint < Default( 0.0 ); >;
float g_GlowDistribution < Default( 0.0 ); >;
float4 g_NoiseTex_ST < Default4( 1.0, 1.0, 0.0, 0.0 ); >;
// Unlit/ColorSwap
float g_ColorChange < Default( 0.0 ); >;
// NinjaKiwi/BTD6/CircusGunFire
float4 g_caustics_ST < Default4( 1.0, 1.0, 0.0, 0.0 ); >;
float g_Step < Default( 0.52 ); >;
float g_Step01 < Default( 0.0 ); >;
float g_MaskSpeed < Default( 0.5 ); >;
float g_Color1Intensity < Default( 0.0 ); >;
// NinjaKiwi/BTD6/3DMoabDesaturate
// NinjaKiwi/BTD6/Gradient_3Color
// Shader Graphs/GrayscaleShader
// NinjaKiwi/BTD6/SpikyBall
float4 g_InnerColor < Default4( 0.0, 0.0, 0.0, 1.0 ); >;
float4 g_OuterColor < Default4( 0.0, 0.0, 0.0, 1.0 ); >;
// BTD6/ChameleonShader
float4 g_SecondTex_ST < Default4( 1.0, 1.0, 0.0, 0.0 ); >;
// NinjaKiwi/BTD6/FireStorm
float g_AlphaMin < Default( 0.0 ); >;
float g_AlphaMax < Default( 0.0 ); >;
float g_HighlightVFX < Default( 1.0 ); >;
float g_CentreVFX < Default( 1.0 ); >;
float4 g_BrightnessColor < Default4( 1.0, 1.0, 1.0, 0.0 ); >;
float g_HighlightPow < Default( 0.0 ); >;
float g_HighlightIntensity < Default( 0.0 ); >;
// Inferno
float4 g_T1XY < Default4( 1.0, 1.0, 0.0, 0.0 ); >;
float4 g_T2XY < Default4( 1.0, 1.0, 0.0, 0.0 ); >;
float4 g_T1SpdXY < Default4( 0.5, 0.2, 0.0, 0.0 ); >;
float4 g_T2SpdXY < Default4( 0.3, 0.4, 0.0, 0.0 ); >;
float g_2ndColorBrightness < Default( 1.0 ); >;
float4 g_2ndColor < Default4( 1.0, 0.920817, 0.0, 0.0 ); >;
float g_OverAllBrightness < Default( 1.0 ); >;
float g_AlphaErosion < Default( 1.0 ); >;
float g_SphereClip < Default( 1.0 ); >;
// NinjaKiwi/BTD6/MatrixRune
// NinjaKiwi/BTD6/Ghost
float g_FresnelPow < Default( 0.0 ); >;
// NinjaKiwi/BTD6/CartoonParticle
// NinjaKiwi/BTD6/Explosion
float4 g_SmokeBlack < Default4( 0.1415094, 0.1415094, 0.1415094, 0.0 ); >;
float4 g_SmokeGrey < Default4( 0.3113208, 0.3113208, 0.3113208, 0.0 ); >;
float4 g_SmokeWhite < Default4( 0.4528302, 0.4528302, 0.4528302, 0.0 ); >;
float g_StepBlackGrey < Default( 0.42 ); >;
float g_StepGreyWhite < Default( 0.97 ); >;
float g_ErosionMax < Default( 0.0 ); >;
float4 g_Fire02Color < Default4( 1.0, 0.2643778, 0.0, 0.0 ); >;
float g_Fire02Intensity < Default( 5.0 ); >;
float4 g_Fire01Color < Default4( 1.0, 0.2643778, 0.0, 0.0 ); >;
float g_Fire01Intensity < Default( 5.0 ); >;
// Shader Graphs/Dissolve_Particle_Alpha
float4 g_Texture_ST < Default4( 1.0, 1.0, 0.0, 0.0 ); >;
float4 g_Dissolve_ST < Default4( 1.0, 1.0, 0.0, 0.0 ); >;
float g_TextureRandomOffset < Default( 0.0 ); >;
float g_TextureSharpness < Default( 0.4 ); >;
float g_TextureAdjustment < Default( 0.0 ); >;
float g_Texture_GradientRatio < Default( 0.5 ); >;
float g_DissolveRandomOffset < Default( 0.0 ); >;
float g_DissolveSharpness < Default( 0.4 ); >;
float g_DissolveAdjustment < Default( 0.5 ); >;
float4 g_Colour1 < Default4( 0.0, 0.06603397, 0.6415094, 1.0 ); >;
float g_ColourAdjustment < Default( 0.0 ); >;
// Shader Graphs/Dissolve_Particle_Additive
// BTD6/CartoonAddictive
// NinjaKiwi/BTD6/VFX/Butterfly
float g_Emission < Default( 1.5 ); >;
float g_WingPower < Default( 0.2 ); >;
float g_Wingmaxdown < Default( 0.5 ); >;

#if ( PROGRAM == VFX_PROGRAM_VS )
#include "sbox/standard_vertex_processing.slangh"

// What moves its vertices does so in Unity's space of the renderer's own object: these carry a point of the model to
// and from it (rows of the object's transform and of its inverse, in Unity's world).
float4 g_vToObject0 < Default4( 1.0, 0.0, 0.0, 0.0 ); >;
float4 g_vToObject1 < Default4( 0.0, 1.0, 0.0, 0.0 ); >;
float4 g_vToObject2 < Default4( 0.0, 0.0, 1.0, 0.0 ); >;
float4 g_vFromObject0 < Default4( 1.0, 0.0, 0.0, 0.0 ); >;
float4 g_vFromObject1 < Default4( 0.0, 1.0, 0.0, 0.0 ); >;
float4 g_vFromObject2 < Default4( 0.0, 0.0, 1.0, 0.0 ); >;

float3 ToObject( float3 world ) { return float3( dot( g_vToObject0.xyz, world ), dot( g_vToObject1.xyz, world ), dot( g_vToObject2.xyz, world ) ); }
float3 FromObject( float3 local ) { return float3( dot( g_vFromObject0.xyz, local ), dot( g_vFromObject1.xyz, local ), dot( g_vFromObject2.xyz, local ) ); }

[shader( "vertex" )] PS_INPUT MainVs( VS_INPUT i )
{
	VS_INPUT moved = i;
	float t = g_flTime;
	float2 uv = float2( i.vTexCoord.x, 1.0 - i.vTexCoord.y ) * ( 1.0 + g_vUnityParticleSheet.xy ) + g_vUnityParticleSheet.zw;
	float4 streams = g_vUnityParticleStreams;
	// Where the vertex is in Unity's world and which way it faces there, before it moves.
	PS_INPUT unmoved = VS_SharedStandardProcessing( i );
	// The mesh's own colour, times the tint its renderer gives it (a particle's colour, for a particle's quad).
	float4 paint = i.vColor * unmoved.vVertexColor;
	// The vertex in the renderer's own object, in Unity's metres, and its normal there.
	float3 objectPosition = ToObject( UnityOf( i.vPositionOs ) / g_flUnitScale ) + float3( g_vToObject0.w, g_vToObject1.w, g_vToObject2.w );
	float3 normalOs;
	float4 tangentOs;
	VS_DecodeObjectSpaceNormalAndTangent( i, normalOs, tangentOs );
	float3 objectNormal = normalize( ToObject( UnityOf( normalOs ) ) );
	float3 vertexWorld = UnityOf( unmoved.vPositionWs ) / g_flUnitScale;
	float3 vertexWorldNormal = normalize( UnityOf( unmoved.vNormalWs ) );
	float3x4 objectToWorld = GetTransformMatrix( i.nInstanceTransformID, i.nBoneIndex.x );
	// Amplify's Object Scale x: the length of the first row of Unity's object-to-world matrix (how far Unity's world x
	// goes with each of the object's axes).
	float3 worldRowX = float3(
		UnityOf( mul( ( float3x3 )objectToWorld, EngineOf( FromObject( float3( 1.0, 0.0, 0.0 ) ) ) ) ).x,
		UnityOf( mul( ( float3x3 )objectToWorld, EngineOf( FromObject( float3( 0.0, 1.0, 0.0 ) ) ) ) ).x,
		UnityOf( mul( ( float3x3 )objectToWorld, EngineOf( FromObject( float3( 0.0, 0.0, 1.0 ) ) ) ) ).x );
	float objectScaleX = length( worldRowX );
	// How far the vertex moves, in that object's space and in Unity's world, and what it hands on to its pixels.
	float3 offset = 0;
	float3 worldOffset = 0;
	float4 carried = 0;

#if ( S_EFFECT == 0 ) // unlit/Flag
	// The cloth waves along its length (the UV's x): a sine wave runs out from the pole, growing with distance from it
	// by the stiffness power, and pushes the vertex along the object's z.
	float flagReach = pow( abs( uv.x ), g_Stiffness ) * g_Amplitude;
	float flagWave = sin( ( uv.x - t * g_Speed ) * g_Frequency );
	offset = float3( 0.0, 0.0, flagWave * flagReach );
#elif ( S_EFFECT == 9 ) // BenjaminMatrix
	// The model is cut into cubes of CellSize; each cube gets three random numbers from its cell (ceil of the position).
	float3 matrixCell = ceil( objectPosition / g_CellSize );
	float3 matrixRandom = frac( sin( float3( dot( matrixCell, float3( 15400.0, 87000.0, 87000.0 ) ),
	dot( matrixCell, float3( 35300.0, 17000.0, 95000.0 ) ),
	dot( matrixCell, float3( 49700.0, 20800.0, 30000.0 ) ) ) ) * 429400.0 );
	matrixRandom = matrixRandom * 2.0 - 0.98;
	// A sweep along the object's x (scaled by the object's x scale, 20 units per step) moves with Transform; each cube's
	// own random number staggers when the sweep reaches it.
	float matrixStep = g_Transform - 0.5;
	float matrixAlong = ( objectPosition.x - g_OffsetY ) / ( objectScaleX * 20.0 );
	float matrixReached = saturate( -matrixRandom.x * 0.6 + ( matrixStep * 3.0 - matrixAlong ) );
	// The cubes the sweep has not reached fly apart along DisplaceDirection by their random amounts.
	offset = ( 1.0 - matrixReached ) * ( matrixRandom * 0.6 ) * ( matrixStep * 6.0 ) * g_DisplaceDirection.xyz;
	// The pixels need the object's x scale too.
	carried.x = objectScaleX;
#elif ( S_EFFECT == 13 ) // Shader Graphs/CloudMove
	// The cloud billows: a Voronoi pattern over the object's x/y, drifting with time and churning with Turbulence, pushes
	// each vertex out along its normal.
	float flowDistance = CloudMoveVoronoi( ( objectPosition.xy + t ) * g_Flow_Speed, t * g_Turbulence, g_Flow_Spread );
	offset = vertexWorldNormal * ( flowDistance * g_Flow_Strength );
#elif ( S_EFFECT == 19 ) // NinjaKiwi/BTD6/VertexMoveWPOXZ
	// Each plant sways on its own beat: the vertex's world x + z, scaled, shifts the phase of a cosine of time.
	float swayPhase = ( ( vertexWorld.x + vertexWorld.z ) * g_WorldRandomScale + t ) * g_Speed;
	float swayWave = cos( swayPhase );
	// The noise picture (read at the vertex's UV) says how much each vertex bends: its red along x, its blue along z.
	float4 swayNoise = g_tEffect1.SampleLevel( g_sBilinearWrap, float2( uv.x, 1.0 - uv.y ), 0 );
	offset = float3( swayWave * g_BendAmountX * swayNoise.r, 0.0, swayWave * g_BendAmountZ * swayNoise.b );
#elif ( S_EFFECT == 33 ) // NinjaKiwi/BTD6/BottomGlow
	// A glow rising from the model's bottom: strongest low down, gone by a height set by _StartingPoint and _GlowDistribution,
	// worked out at each vertex from its height in its own object.
	carried.x = 1.0 - saturate( ( objectPosition.y + g_StartingPoint ) * g_GlowDistribution * 0.01 );
#elif ( S_EFFECT == 50 ) // NinjaKiwi/BTD6/VFX/Butterfly
	// The wings (the part of the mesh beyond a fifth across) flap along their normals, each butterfly at its own phase (the
	// particle's first custom number).
	float wingMask = min( pow( frac( uv.x - 0.2 ), 20.0 ) * 2000.0, 1.0 );
	float wingBeat = ( sin( t * g_Speed + streams.x ) + 1.0 ) * ( g_Wingmaxdown + 1.0 ) * 0.5 - 1.0;
	worldOffset = wingMask * wingBeat * vertexWorldNormal * g_WingPower;
#endif

	moved.vPositionOs += EngineOf( FromObject( offset ) ) * g_flUnitScale;
	PS_INPUT o = VS_SharedStandardProcessing( moved );
	o.vPositionWs += EngineOf( worldOffset ) * g_flUnitScale;
	o.vPositionPs = Position3WsToPs( o.vPositionWs );
	o.vVertexColor = paint;
	o.vCarried = carried;
	o.vObjectPosition = objectPosition;
	return VS_CommonProcessing_Post( o );
}

#endif // VS

#if ( PROGRAM == VFX_PROGRAM_PS )
#if S_TRANSLUCENT
	// The game's own blend: over what is behind, added to it, or added after its own alpha has darkened it.
	#define BLEND_MODE_ALREADY_SET
	RenderState( BlendEnable, !S_MODE_DEPTH );
	RenderState( SrcBlend, S_EFFECT_BLEND == 2 ? ONE : SRC_ALPHA );
	RenderState( DstBlend, S_EFFECT_BLEND == 1 ? ONE : INV_SRC_ALPHA );
#endif

#include "sbox/standard_pixel_processing.slangh"

// A picture read at a Unity UV, bilinear and repeating as the game's are, or held at its edges.
#define PICTURE( texture, at ) Tex2DS( texture, g_sBilinearWrap, float2( ( at ).x, 1.0 - ( at ).y ) )
#define PICTURE_CLAMPED( texture, at ) Tex2DS( texture, g_sBilinearClamp, float2( ( at ).x, 1.0 - ( at ).y ) )

[shader( "pixel" )] PS_OUTPUT MainPs( PS_INPUT i )
{
	FinalCombinerInput_t surface = PS_CommonProcessing( i );
	float t = g_flTime;
	float2 uv = float2( i.vTextureCoords.x, 1.0 - i.vTextureCoords.y ) * ( 1.0 + g_vUnityParticleSheet.xy ) + g_vUnityParticleSheet.zw;
	float4 streams = g_vUnityParticleStreams;
	float4 paint = i.vVertexColor;
	float4 carried = i.vCarried;
	float3 objectPosition = i.vObjectPosition;
	// Where the pixel is, which way the surface faces and where the camera is, in Unity's world (metres, y up); and
	// where it is on the screen, as Unity's screen position (0 to 1, up from the bottom).
	float3 world = UnityOf( surface.vPositionWs ) / g_flUnitScale;
	float3 normal = normalize( UnityOf( surface.vNormalWs ) );
	float3 toCamera = normalize( UnityOf( g_vCameraPositionWs - surface.vPositionWs ) );
	float2 screen = float2( i.vPositionSs.x * g_vInvViewportSize.x, 1.0 - i.vPositionSs.y * g_vInvViewportSize.y );
	float3 colour = 0;
	float alpha = 1.0;

#if ( S_EFFECT == 0 ) // unlit/Flag
	// The flag's picture, with its tiling and offset.
	float4 flagPicture = PICTURE( g_tEffect0, uv * g_MainTex_ST.xy + g_MainTex_ST.zw );
	colour = flagPicture.rgb;
	alpha = flagPicture.a;
#elif ( S_EFFECT == 1 ) // Shader Graphs/Molotov
	// Embers: a gradient noise rising up the flame (a bit faster than the flame itself), sharpened hard into specks.
	float2 molotovEmberUv = uv * float2( 1.3, 1.0 ) + float2( 0.0, ( -g_Flame_Speed - 0.2 ) * t );
	float molotovEmbers = MolotovGradientNoise( molotovEmberUv, -g_Ember_Size );
	molotovEmbers = ( molotovEmbers - 0.5 + 0.14 ) * 24.0625 - 8.96;
	// The flame's movement mask scrolls up.
	float3 molotovMask = PICTURE( g_tEffect1, uv * g_Flame_Movement_Tiling.xy + float2( 0.0, t * -g_Flame_Speed ) ).rgb;
	// Toward the top (by the ember-culling power of the height) the mask gives way to the embers.
	float molotovHeight = abs( uv.y );
	float molotovTop = pow( molotovHeight, g_Ember_Culling );
	float3 molotovFaded = molotovMask - molotovTop * molotovMask;
	float3 molotovShape = saturate( molotovTop * ( molotovFaded * molotovEmbers - molotovFaded ) + molotovFaded );
	// The main picture, warped by the mask (more toward the top) as far as Distortion Amount says, brightened.
	float2 molotovWarp = molotovMask.rg * pow( molotovHeight, 0.7 ) - uv;
	float2 molotovMainUv = ( g_Distortion_Amount * 0.1 ) * molotovWarp + uv;
	float3 molotovMain = PICTURE( g_tEffect0, molotovMainUv ).rgb * 3.405797;
	molotovShape *= molotovMain;
	// Cut out where the shape's red is below the clipping level (Shader Graph's alpha clip at 0.5 of shape * vertex alpha).
	float molotovKeep = molotovShape.r >= g_Alpha_Clipping + 0.01 ? 1.0 : 0.0;
	clip( molotovKeep * paint.a - 0.5 );
	alpha = molotovKeep * paint.a;
	// Colours: dark to light up the flame; where the shape passes the secondary size, the secondary colour (warmed toward
	// the top); where it passes the inner size, the inner colour (fading out toward the top).
	float3 molotovFlame = lerp( g_Flame_Dark_Colour.rgb, g_Flame_Light_Colour.rgb, pow( molotovHeight, g_Blend_Point ) );
	float3 molotovSecondary = g_Inner_Flame_Secondary_Colour.rgb + pow( molotovHeight, 7.31 ) * float3( 0.0, 1.8, 0.42 );
	float3 molotovSecondaryOn = step( 2.4 - g_Inner_Flame_Secondary_Size, molotovShape );
	molotovFlame = lerp( molotovFlame, molotovSecondary, molotovSecondaryOn );
	float3 molotovInnerOn = step( 3.0 - g_Inner_Flame_Size, molotovShape );
	molotovFlame = lerp( molotovFlame, g_Inner_Flame_Colour.rgb, molotovInnerOn * ( 1.0 - pow( molotovHeight, 1.68 ) ) );
	colour = molotovFlame * paint.rgb;
#elif ( S_EFFECT == 2 ) // Shader Graphs/ParticleGlow
	// The glow's picture, tiled and offset, sharpened by the power and tinted.
	float4 glowPicture = PICTURE( g_tEffect0, uv * g_Tiling.xy + g_Offset_Vector.xy );
	float4 glowShade = pow( abs( glowPicture ), g_pow ) * g_Tint;
	// The particle's own colour, brightened by the glow (twice over).
	float4 glowParticle = paint * g_Glow;
	glowParticle = glowParticle + glowParticle;
	float4 glowResult = glowShade * glowParticle;
	colour = glowResult.rgb;
	alpha = glowResult.a;
#elif ( S_EFFECT == 3 ) // Shader Graphs/WindBoost
	// The wind streaks are tiled and scroll with time, then take the picture's own tiling and offset.
	float2 windUv = uv * g_Wind_Tiling.xy + t * g_Speed_Vector.xy;
	windUv = windUv * g_Texture2D_ST.xy + g_Texture2D_ST.zw;
	float4 windPicture = PICTURE( g_tEffect0, windUv );
	// Tinted; the picture's red is its opacity.
	colour = windPicture.rgb * g_Wind_Color.rgb;
	alpha = windPicture.r * g_WindOpacity;
#elif ( S_EFFECT == 4 ) // Shader Graphs/Ethereal
	// A noise read by the pixel's world height (both UV axes from it), drifting upward with time.
	float2 etherealNoiseUv = world.y * g_Tiling1.xy * 0.01;
	etherealNoiseUv.y = t * 0.11 + etherealNoiseUv.y;
	float4 etherealNoise = PICTURE( g_tEffect0, etherealNoiseUv );
	// The noise blends the two colours, the emissive picture is added, and the main picture shows through by Opacity.
	float3 etherealGlow = lerp( g_Colour2.rgb, g_Colour3.rgb, etherealNoise.rgb ) + PICTURE( g_tEffect2, uv ).rgb;
	colour = lerp( etherealGlow, PICTURE( g_tEffect1, uv ).rgb, g_Opacity );
	alpha = 1.0;
#elif ( S_EFFECT == 5 ) // Shader Graphs/FireballCore
	// A fresnel rim: 1 at the silhouette, 0 facing the camera.
	float fireballRim = 1.0 - saturate( dot( normal, toCamera ) );
	// The rim runs from (1 - inner intensity) to the outer intensity, and blends the inner colour to the outer one.
	float fireballInner = 1.0 - g_InnerIntensity;
	float fireballBlend = fireballRim * ( g_OuterIntensity - fireballInner ) + fireballInner;
	float3 fireballCore = lerp( g_FresInner.rgb, g_FresOuter.rgb, fireballBlend );
	// A pulse picture scrolls down the ball and flares it toward the flame colour.
	float2 fireballPulseUv = uv * float2( 2.0, 1.44 );
	fireballPulseUv.y = t * -1.82 + fireballPulseUv.y;
	float fireballPulse = saturate( PICTURE( g_tEffect0, fireballPulseUv ).r * g_Pulse_Intensity );
	colour = lerp( fireballCore, g_FlameColor.rgb, fireballPulse );
	alpha = 1.0;
#elif ( S_EFFECT == 6 ) // Shader Graphs/Dissolve
	// The dissolve front is a height in the object's own space, made ragged by the noise picture: the noise (spread to
	// -30..30) is pushed by the swipe, 200 per unit away from the middle.
	float dissolveHeight = objectPosition.y;
	float3 dissolveFront = PICTURE( g_tEffect0, uv ).rgb * 60.0 - 30.0 + ( g_Swipe - 0.5 ) * 200.0;
	// Below the front the model is there (alpha 1), above it gone (alpha 0).
	alpha = dissolveFront.r >= dissolveHeight ? 1.0 : 0.0;
	// A band 3.3 units deep under the front glows in the line colour (each colour channel by its own noise channel).
	float3 dissolveLine = float3( dissolveHeight + 3.3 >= dissolveFront.r ? 1.0 : 0.0,
	dissolveHeight + 3.3 >= dissolveFront.g ? 1.0 : 0.0,
	dissolveHeight + 3.3 >= dissolveFront.b ? 1.0 : 0.0 );
	// The body blends from the tint to the main picture as the swipe goes on.
	float3 dissolveBody = lerp( g_TintColor.rgb, PICTURE( g_tEffect1, uv ).rgb, g_Swipe );
	colour = lerp( dissolveBody, g_LineColor.rgb, dissolveLine );
#elif ( S_EFFECT == 7 ) // Shader Graphs/PhayzeCamoDownURP
	// Two cloud layers projected down the object's y (read by its x/z), both panning along x.
	float camoPan = t * g_CloudPanSpeed * 0.01;
	float2 camoCloudUv2 = ( 0.01 / g_CloudTiling2.xy ) * objectPosition.xz + float2( camoPan, 0.0 );
	float2 camoCloudUv1 = ( 0.01 / g_CloudTiling1.xy ) * objectPosition.xz + float2( camoPan, 0.0 );
	float camoClouds = PICTURE( g_tEffect0, camoCloudUv1 ).g + PICTURE( g_tEffect0, camoCloudUv2 ).g;
	// The split picture (read by the object's x/y) shares the clouds between the twins' two colours.
	float4 camoSplit = PICTURE( g_tEffect1, objectPosition.xy * g_ColourTiling.xy * 0.01 );
	float3 camoCloudColour = camoClouds * ( g_Twin1Colour.rgb * camoSplit.r + camoSplit.g * g_Twin2Colour.rgb );
	// Stars: two tilings of the FX picture's red, cycling between each other with a sine of time.
	float camoCycle = ( sin( t * g_StarCycleSpeed ) + 1.0 ) * 0.5;
	float camoStarA = PICTURE( g_tEffect0, uv * g_StarTiling1.xy ).r;
	float camoStarB = PICTURE( g_tEffect0, uv * g_StarTiling2.xy ).r;
	float camoStars = lerp( camoStarA, camoStarB, camoCycle );
	// Clouds (by their opacity) plus stars, kept to the mesh mask, added onto the mesh's own picture by _Lerp.
	float3 camoSpace = ( g_CloudOpacity * camoCloudColour + camoStars ) * PICTURE( g_tEffect2, uv ).rgb;
	colour = g_Lerp * camoSpace + PICTURE( g_tEffect3, uv ).rgb;
	alpha = 1.0;
#elif ( S_EFFECT == 8 ) // Shader Graphs/PhayzeCamoDownDamage
	// Damage static: a fine gradient noise whose UV spins about (0.5, 2.49) at 100 degrees a second.
	float staticAngle = t * 1.74532926;
	float staticSin = sin( staticAngle );
	float staticCos = cos( staticAngle );
	float2 staticFrom = uv - float2( 0.5, 2.49 );
	float2 staticUv = float2( dot( staticFrom, float2( staticCos, staticSin ) ), dot( staticFrom, float2( -staticSin, staticCos ) ) ) + float2( 0.5, 2.49 );
	float staticNoise = PhayzeCamoDownDamageGradientNoise( staticUv, g_StaticScale );
	// The static, kept to the mesh mask's red, over the mesh's own picture.
	float4 damageMask = PICTURE( g_tEffect2, uv );
	float3 damageBase = staticNoise * damageMask.r + PICTURE( g_tEffect3, uv ).rgb;
	// Two cloud layers projected down the object's y (read by its x/z); only the first tiling's layer pans.
	float damagePan = t * g_CloudPanSpeed * 0.01;
	float2 damageCloudUv1 = ( 0.01 / g_CloudTiling1.xy ) * objectPosition.xz + float2( damagePan, 0.0 );
	float2 damageCloudUv2 = objectPosition.xz * ( 0.01 / g_CloudTiling2.xy );
	float damageClouds = PICTURE( g_tEffect0, damageCloudUv1 ).g + PICTURE( g_tEffect0, damageCloudUv2 ).g;
	// The split picture (read by the object's x/y) shares the clouds between the twins' two colours.
	float4 damageSplit = PICTURE( g_tEffect1, objectPosition.xy * g_ColourTiling.xy * 0.01 );
	float3 damageCloudColour = damageClouds * ( g_Twin1Colour.rgb * damageSplit.r + damageSplit.g * g_Twin2Colour.rgb );
	// Stars: two tilings of the FX picture's red, cycling between each other with a sine of time.
	float damageCycle = ( sin( t * g_StarCycleSpeed ) + 1.0 ) * 0.5;
	float damageStarA = PICTURE( g_tEffect0, uv * g_StarTiling1.xy ).r;
	float damageStarB = PICTURE( g_tEffect0, uv * g_StarTiling2.xy ).r;
	float damageStars = lerp( damageStarA, damageStarB, damageCycle );
	// Clouds plus stars, kept to the mesh mask's green, added onto the base by _Lerp.
	float3 damageSpace = ( g_CloudOpacity * damageCloudColour + damageStars ) * damageMask.g;
	colour = g_Lerp * damageSpace + damageBase;
	alpha = 1.0;
#elif ( S_EFFECT == 9 ) // BenjaminMatrix
	// The same sweep per pixel, by the pixel's undisplaced object position.
	float3 matrixCellPs = ceil( objectPosition / g_CellSize );
	float matrixRandomPs = frac( sin( dot( matrixCellPs, float3( 15400.0, 87000.0, 87000.0 ) ) ) * 429400.0 ) * 2.0 - 0.98;
	float matrixAlongPs = ( objectPosition.x - g_OffsetY ) / ( carried.x * 20.0 );
	float matrixShown = saturate( -matrixRandomPs * 0.6 + ( ( g_Transform - 0.5 ) * 3.0 - matrixAlongPs ) );
	// Reached parts are the picture as it is; the rest is the picture with its colours shifted (a fixed per-channel
	// weighting), and fully transparent where nothing has been reached (alpha is ceil of the sweep).
	float3 matrixPicture = PICTURE( g_tEffect0, uv ).rgb;
	colour = matrixPicture * float3( 0.397890389, 1.62264156, 0.252581 ) + ( matrixShown * matrixPicture ) * float3( 0.602109611, -0.622641563, 0.747419 );
	alpha = ceil( matrixShown );
#elif ( S_EFFECT == 10 ) // Unlit/DroneLight
	// The light flashes: a sine of time, cut off below zero; the on/off switch blends between always lit (1) and flashing.
	float droneFlash = 1.0 + g_FlashOnOff * ( max( sin( t * g_FlashSpeed ), 0.0 ) - 1.0 );
	// The picture's red is the unlit look and its green, 2.5 times over, the lit one; the flash blends between them.
	float4 dronePicture = PICTURE( g_tEffect0, uv );
	float droneShade = droneFlash * ( dronePicture.g * 2.5 - dronePicture.r ) + dronePicture.r;
	colour = droneShade * g_ColorTint.rgb;
	alpha = droneShade * g_ColorTint.a;
#elif ( S_EFFECT == 11 ) // Unlit/ColorChange
	// A flat colour: the first blends to the second, that to the third, that back to the first.
	float4 changeColour = lerp( g_Color01, g_Color02, g_LerpTex1Tex2 );
	changeColour = lerp( changeColour, g_Color03, g_LerpTex2Tex3 );
	changeColour = lerp( changeColour, g_Color01, g_LerpTex3Tex1 );
	// Brightened, then raised to the "saturation" power (the asm's log/exp, no abs: negatives would go NaN as in Unity).
	changeColour = pow( changeColour * g_Brightness, g_Saturation );
	colour = changeColour.rgb;
	alpha = changeColour.a;
#elif ( S_EFFECT == 12 ) // Unlit/WorldGradient
	// The picture tinted by the first colour and brightened.
	float3 gradientBase = PICTURE( g_tEffect0, uv ).rgb * g_Color1.rgb * g_Bright;
	// It blends to itself tinted by the second colour, then the third, then the first again (the base tinted by Color1
	// a second time, as the shader does).
	float3 gradientTone = lerp( gradientBase, gradientBase * g_Color2.rgb * g_Bright, g_LerpTex1Tex2 );
	gradientTone = lerp( gradientTone, gradientBase * g_Color3.rgb * g_Bright, g_LerpTex2Tex3 );
	gradientTone = lerp( gradientTone, gradientBase * g_Color1.rgb * g_Bright, g_LerpTex3Tex1 );
	// Darkened toward Darker along the world z axis.
	float3 gradientDark = gradientTone * g_Darker;
	float3 gradientRest = gradientTone - gradientTone * g_Darker;
	float gradientAlong = saturate( ( 1.0 - world.z - g_Offset ) * g_Multi * 0.1 );
	colour = gradientAlong * gradientRest + gradientDark;
	alpha = 1.0;
#elif ( S_EFFECT == 13 ) // Shader Graphs/CloudMove
	// A gradient noise over the UV roughens the normal's length; facing the camera by it picks top to bottom colour.
	float cloudNoise = GradientNoise( uv, 5.5 ) * g_Strength;
	float cloudFacing = saturate( dot( normal * cloudNoise, toCamera ) );
	float cloudRim = saturate( ( cloudFacing - g_Min ) * ( 1.0 / ( g_Max - g_Min ) ) );
	cloudRim = 1.0 - ( cloudRim * -2.0 + 3.0 ) * ( cloudRim * cloudRim );
	float3 cloudColour = lerp( g_Color_Top.rgb, g_Color_Bottom.rgb, cloudFacing );
	// Edges away from the camera (outside the Min..Max smoothstep) take the rim colour.
	cloudColour = lerp( cloudColour, g_Rim_Color.rgb, cloudRim );
	// Lit by the main light: the light's angle to the normal, to the Above power, times Under, blends to the under colour.
	float3 cloudToLight = normalize( -CloudMoveToLight );
	float cloudUnder = saturate( pow( abs( dot( cloudToLight, normal ) ), g_Above_Lighting ) * g_Under_Lighting );
	cloudColour = lerp( cloudColour, g_Color_Under.rgb, cloudUnder );
	// At night it blends to the tint (scaled by the saturation, held to 0..1).
	colour = lerp( cloudColour, saturate( g_Saturation ) * g_Tint.rgb, g_Night_Time_Lerp );
	alpha = 1.0;
#elif ( S_EFFECT == 14 ) // NinjaKiwi/BTD6/Cloud02
	// Three cloud layers read across the ground by world x/z: x slides with ScrollSpeed (each layer at its own rate),
	// z with plain time.
	float cloudScroll = g_ScrollSpeed * t;
	float cloudZ = world.z + t;
	float2 cloudUvA = float2( world.x + cloudScroll * 0.6, cloudZ ) * g_NoiseScale * 0.01;
	float2 cloudUvB = float2( world.x + cloudScroll * -0.4, cloudZ ) * g_NoiseScale1 * 0.01;
	float2 cloudUvC = float2( world.x + cloudScroll * 0.8, cloudZ ) * g_NoiseScale2 * 0.01;
	// The first noise's red plus the second's green, masked by the other picture's blue.
	float cloudDensity = PICTURE( g_tEffect0, cloudUvB ).g + PICTURE( g_tEffect0, cloudUvA ).r;
	cloudDensity = saturate( cloudDensity * PICTURE( g_tEffect1, cloudUvC ).b );
	colour = lerp( g_Color0.rgb, g_Color1.rgb, cloudDensity );
	// The cloud's edge is a smoothstep of the density between (StepMax - StepOffset) and StepMax ...
	float cloudLow = saturate( g_StepMax - g_StepOffset );
	float cloudEdge = saturate( ( cloudDensity - cloudLow ) * ( 1.0 / ( g_StepMax - cloudLow ) ) );
	cloudEdge = cloudEdge * cloudEdge * ( cloudEdge * -2.0 + 3.0 );
	// ... faded out toward the quad's borders (Cut in from each edge) and brightened.
	float cloudBorder = ( ( 1.0 - uv.y - g_Cut ) * ( uv.y - g_Cut ) ) * ( ( 1.0 - uv.x - g_Cut ) * ( uv.x - g_Cut ) );
	alpha = cloudEdge * ( cloudBorder * g_CloudBrightness );
#elif ( S_EFFECT == 15 ) // Shader Graphs/Cloud1
	// Three cloud layers read by world x/z, sliding along x at their own rates.
	float cloud1Scroll = t * g_Scroll_Speed;
	float2 cloud1UvA = float2( cloud1Scroll * 0.5 + world.x, world.z ) * g_Noise_Scale * 0.01;
	float2 cloud1UvB = float2( cloud1Scroll * -0.4 + world.x, world.z ) * g_Noise_Scale_1 * 0.01;
	float2 cloud1UvC = float2( cloud1Scroll * 1.5 + world.x, world.z ) * g_Noise_Scale_2 * 0.01;
	// The first noise's red plus the second's green, masked by the third read's blue.
	float cloud1Density = PICTURE( g_tEffect0, cloud1UvB ).g + PICTURE( g_tEffect0, cloud1UvA ).r;
	cloud1Density = saturate( PICTURE( g_tEffect0, cloud1UvC ).b * cloud1Density );
	float3 cloud1Colour = lerp( g_Color_0.rgb, g_Color_1.rgb, cloud1Density );
	// Lit brightest across the middle of the quad, dark toward its edges.
	float cloud1Light = ( uv.y - 0.04 ) * ( 0.96 - uv.y ) * ( ( 1.0 - uv.x ) * uv.x ) * g_Light_Brightness;
	colour = cloud1Colour * cloud1Light;
	alpha = 1.0;
#elif ( S_EFFECT == 16 ) // Shader Graphs/Aurora
	// The aurora's curtains: a gradient noise stretched by the tiling, drifting with time.
	float auroraNoise = GradientNoise( uv * g_NoiseTiling.xy + t * g_NoiseSpeed, g_NoiseScale );
	// The mask picture, sharpened by its power, times the noise.
	float3 auroraMask = pow( abs( PICTURE( g_tEffect0, uv ).rgb ), g_MaskPower ) * auroraNoise;
	// The noise to the Dissolve power (held to 1) thins it out.
	float auroraThin = min( pow( abs( auroraNoise ), g_Dissolve ), 1.0 );
	float3 auroraShade = saturate( auroraThin * auroraMask ) * g_Color.rgb;
	// Tinted by the colour a second time, scaled by Alpha; alpha stays 1 (added on).
	colour = auroraShade * ( g_Alpha * g_Color.rgb );
	alpha = 1.0;
#elif ( S_EFFECT == 17 ) // NinjaKiwi/BTD6/GodRay
	// The beam's noise drifts with time; its red times its green, softened by a 0.3 power, is the beam's body.
	float4 rayNoise = PICTURE( g_tEffect0, uv * g_Noise_ST.xy + g_Noise_ST.zw + t * g_Speed_Vector.xy );
	float rayBody = min( pow( rayNoise.r * rayNoise.g, 0.3 ), 1.0 );
	// Faded in from the bottom edge, and toward both sides.
	rayBody *= saturate( uv.y * g_BottomCut );
	float raySides = saturate( ( 1.0 - uv.x - g_SideCut ) * ( uv.x - g_SideCut ) );
	alpha = pow( raySides, g_SideOpacity ) * rayBody * g_OverallOpacity;
	colour = g_BeamColor.rgb;
#elif ( S_EFFECT == 18 ) // NinjaKiwi/BTD6/UnlitScrolling
	// The UV is flipped on each axis as far as Flip says (0 keeps it, 1 mirrors it), then scrolls with time.
	float2 scrollUv = ( 1.0 - g_Flip.xy ) * uv + g_Flip.xy * ( 1.0 - uv );
	scrollUv += g_Rate * g_Scroll.xy * t;
	float4 scrollPicture = PICTURE( g_tEffect0, scrollUv );
	colour = scrollPicture.rgb;
	alpha = scrollPicture.a;
#elif ( S_EFFECT == 19 ) // NinjaKiwi/BTD6/VertexMoveWPOXZ
	// The picture, tinted.
	float4 swayPicture = PICTURE( g_tEffect0, uv ) * g_Tint;
	colour = swayPicture.rgb;
	alpha = swayPicture.a;
#elif ( S_EFFECT == 20 ) // NinjaKiwi/Textures Lerp
	// Three pictures: the first blends to the second, that to the third, that back to the first.
	float4 lerpFirst = PICTURE( g_tEffect0, uv );
	float4 lerpSecond = PICTURE( g_tEffect1, uv );
	float4 lerpThird = PICTURE( g_tEffect2, uv );
	float4 lerpMix = lerp( lerpFirst, lerpSecond, g_LerpTex1Tex2 );
	lerpMix = lerp( lerpMix, lerpThird, g_LerpTex2Tex3 );
	lerpMix = lerp( lerpMix, lerpFirst, g_LerpTex3Tex1 );
	colour = lerpMix.rgb;
	alpha = lerpMix.a;
#elif ( S_EFFECT == 21 ) // Shader Graphs/UnlitWithDiffuseLerp
	// The main picture blends to the second one by _Lerp.
	float3 diffuseSecond = PICTURE( g_tEffect0, uv ).rgb;
	float3 diffuseMain = PICTURE( g_tEffect1, uv ).rgb;
	colour = lerp( diffuseMain, diffuseSecond, g_Lerp );
	alpha = 1.0;
#elif ( S_EFFECT == 22 ) // TwoTextureLerp
	// The first picture, faded into the second by _Lerp (alpha too).
	float4 first = PICTURE( g_tEffect0, uv * g_TextureSample0_ST.xy + g_TextureSample0_ST.zw );
	float4 second = PICTURE( g_tEffect1, uv * g_TextureSample1_ST.xy + g_TextureSample1_ST.zw );
	float4 mixed = g_Lerp * ( second - first ) + first;
	colour = mixed.rgb;
	alpha = mixed.a;
#elif ( S_EFFECT == 23 ) // Shader Graphs/WPOShadow
	// The picture, tinted by _Color0 low down and untinted higher up; it fades in with world height.
	float3 shadowPicture = PICTURE( g_tEffect0, uv ).rgb;
	float shadowHeight = world.y * 0.09 - g_GradientPos;
	float shadowUntint = saturate( shadowHeight - g_GradientPos1 );
	float3 shadowTinted = shadowPicture * g_Color0.rgb;
	colour = shadowUntint * ( shadowPicture - shadowPicture * g_Color0.rgb ) + shadowTinted;
	alpha = saturate( shadowHeight );
#elif ( S_EFFECT == 24 ) // Shader Graphs/FakeLit
	// A highlight picture laid over the world from above (by world x and z) brightens the model's picture.
	float3 highlight = PICTURE( g_tEffect1, world.xz * g_WorldScale + float2( g_WorldXOffset, g_WorldZOffset ) ).rgb;
	float3 highlightTint = pow( abs( highlight ), g_Pow ) * g_Mul * g_Color.rgb;
	float3 basePicture = PICTURE( g_tEffect0, uv ).rgb;
	colour = highlight * ( highlightTint * basePicture - basePicture ) + basePicture;
	alpha = 1.0;
#elif ( S_EFFECT == 25 ) // Shader Graphs/MonkeyBoostDiscoFloor
	// The floor's hue jumps back and forth by _HueShift degrees, flipping _Speed times a second (Shader Graph's Hue node, degrees).
	float discoFlip = 1.0 - round( frac( t * g_Speed ) ) * 2.0;
	float discoOffset = discoFlip * g_HueShift;
	float3 discoIn = PICTURE( g_tEffect0, uv ).rgb;
	// RGB to HSV
	float4 discoK = float4( 0.0, -1.0 / 3.0, 2.0 / 3.0, -1.0 );
	float4 discoP = lerp( float4( discoIn.bg, discoK.wz ), float4( discoIn.gb, discoK.xy ), step( discoIn.b, discoIn.g ) );
	float4 discoQ = lerp( float4( discoP.xyw, discoIn.r ), float4( discoIn.r, discoP.yzx ), step( discoP.x, discoIn.r ) );
	float discoD = discoQ.x - min( discoQ.w, discoQ.y );
	float discoE = 1e-10;
	float discoV = ( discoD == 0.0 ) ? discoQ.x : ( discoQ.x + discoE );
	float3 discoHsv = float3( abs( discoQ.z + ( discoQ.w - discoQ.y ) / ( 6.0 * discoD + discoE ) ), discoD / ( discoQ.x + discoE ), discoV );
	// shift the hue, wrapped into 0..1
	float discoHue = discoHsv.x + discoOffset / 360.0;
	discoHsv.x = ( discoHue < 0.0 ) ? discoHue + 1.0 : ( discoHue > 1.0 ) ? discoHue - 1.0 : discoHue;
	// HSV back to RGB
	float4 discoK2 = float4( 1.0, 2.0 / 3.0, 1.0 / 3.0, 3.0 );
	float3 discoP2 = abs( frac( discoHsv.xxx + discoK2.xyz ) * 6.0 - discoK2.www );
	colour = discoHsv.z * lerp( discoK2.xxx, saturate( discoP2 - discoK2.xxx ), discoHsv.y );
	alpha = 1.0;
#elif ( S_EFFECT == 26 ) // Shader Graphs/SimpleFresnel
	// A rim of _Light_Colour around the edges, brighter on the side facing away from the main light.
	float fresnelAwayFromLight = ( 1.0 - dot( normal, -SimpleFresnelToLight ) ) * g_Intensity;
	float fresnelRim = pow( abs( 1.0 - saturate( dot( normal, toCamera ) ) ), g_Fresnel_Pow );
	float3 fresnelColour = saturate( fresnelRim * g_Light_Colour.rgb );
	// smoothed (x*x*(3-2x))
	fresnelColour = fresnelColour * fresnelColour * ( fresnelColour * -2.0 + 3.0 );
	colour = fresnelColour * fresnelAwayFromLight;
	alpha = 1.0;
#elif ( S_EFFECT == 27 ) // Shader Graphs/ScrollingCutOut
	// The picture scrolls along _Direction (UV per second) at _Scale tiling, cut out where its alpha is under _Clip_Threshold.
	float4 scrolled = PICTURE( g_tEffect0, uv * g_Scale.xy + t * g_Direction.xy );
	clip( scrolled.a - g_Clip_Threshold );
	colour = scrolled.rgb;
	alpha = 1.0;
#elif ( S_EFFECT == 28 ) // Shader Graphs/ScrollingTransparentCutOut
	// The picture scrolls along _Direction (UV per second) at _Scale tiling, cut out where its alpha is under _Clip_Threshold, blended by its alpha.
	float4 scrolled = PICTURE( g_tEffect0, uv * g_Scale.xy + t * g_Direction.xy );
	clip( scrolled.a - g_Clip_Threshold );
	colour = scrolled.rgb;
	alpha = scrolled.a;
#elif ( S_EFFECT == 29 ) // Unlit/SkyChange
	// Three two-colour sky gradients up the UV (shaped by _GradientPosition); the sky changes from one to the next by the three lerps.
	float skyRamp = min( pow( abs( 1.0 - uv.y ), g_GradientPosition ), 1.0 );
	float4 sky1 = skyRamp * ( g_Sky1Color2 - g_Sky1Color1 ) + g_Sky1Color1;
	float4 sky2 = skyRamp * ( g_Sky2Color2 - g_Sky2Color1 ) + g_Sky2Color1;
	float4 sky3 = skyRamp * ( g_Sky3Color2 - g_Sky3Color1 ) + g_Sky3Color1;
	float4 skyNow = g_LerpTex1Tex2 * ( sky2 - sky1 ) + sky1;
	skyNow = g_LerpTex2Tex3 * ( sky3 - skyNow ) + skyNow;
	skyNow = g_LerpTex3Tex1 * ( sky1 - skyNow ) + skyNow;
	colour = skyNow.rgb;
	alpha = skyNow.a;
#elif ( S_EFFECT == 30 ) // Shader Graphs/PhayzeSky
	// Stars: the picture's red at two tilings, each to the 4th power, twinkling between the two with sin(time).
	float starsA = PICTURE( g_tEffect0, uv * g_Star_Tiling_1.xy ).r;
	float starsB = PICTURE( g_tEffect0, uv * g_Star_Tiling_2.xy ).r;
	starsA = starsA * starsA;
	starsA = starsA * starsA;
	starsB = starsB * starsB;
	float stars = ( sin( t ) * g_Star_Fade_speed ) * ( starsB * starsB - starsA ) + starsA;
	stars = min( max( stars, 0.0 ), 0.4 );
	// Clouds: the picture's green at two tilings, both panning diagonally, tinted and faded by _Cloud_Opacity.
	float cloudPan = t * g_Cloud_Pan_Speed * 0.01;
	float cloudsA = PICTURE( g_tEffect0, uv * g_Cloud_Tiling_1.xy + cloudPan ).g;
	float cloudsB = PICTURE( g_tEffect0, uv * g_Cloud_Tiling_2.xy + cloudPan ).g;
	float cloudClear = 1.0 - g_Cloud_Opacity;
	float3 clouds = ( cloudClear * -cloudsB + cloudsB ) * g_Cloud_Colour_1.rgb + ( cloudClear * -cloudsA + cloudsA ) * g_Cloud_Colour_2.rgb;
	// Stars and clouds screened together.
	colour = 1.0 - ( 1.0 - stars ) * ( 1.0 - clouds );
	alpha = 1.0;
#elif ( S_EFFECT == 31 ) // NinjaKiwi/BTD6/SkyGradient
	// A three-colour sky up the UV: bottom to middle below _Middle, middle to top above it.
	float4 skyUpper = ( ( uv.y - g_Middle ) / ( 1.0 - g_Middle ) ) * ( g_ColorTop - g_ColorMid ) + g_ColorMid;
	skyUpper *= ( uv.y >= g_Middle ) ? 1.0 : 0.0;
	float4 skyLower = ( uv.y / g_Middle ) * ( g_ColorMid - g_ColorBot ) + g_ColorBot;
	float4 sky = skyLower * ( ( g_Middle >= uv.y ) ? 1.0 : 0.0 ) + skyUpper;
	// The moon: the picture's red, tinted.
	sky = PICTURE( g_tEffect0, uv * g_MainTex_ST.xy + g_MainTex_ST.zw ).r * g_MoonColor + sky;
	// Clouds: the same picture's green at its own UV, drifting sideways at _speedX, added faintly.
	float2 cloudUv = uv * g_CloudUVOffset.xy + g_CloudUVOffset.zw;
	cloudUv.x = t * g_speedX + cloudUv.x;
	sky = PICTURE( g_tEffect0, cloudUv ).g * 0.2 + sky;
	colour = sky.rgb;
	alpha = sky.a;
#elif ( S_EFFECT == 32 ) // NinjaKiwi/BTD6/Flame
	// The flame's shape: the mask's red to _MaskPow; outside _OuterClip it is cut away.
	float flameMask = pow( abs( PICTURE( g_tEffect0, uv * g_Mask_ST.xy + g_Mask_ST.zw ).r ), g_MaskPow );
	float flameOuter = ( min( flameMask, 1.0 ) >= g_OuterClip ) ? 1.0 : 0.0;
	clip( flameOuter * paint.a - g_Cutoff );
	alpha = flameOuter * paint.a;
	// The fire noise scrolls up the flame at _FlameSpeed and carves the mask into bands.
	float2 flameNoiseUv = uv * g_FireNoise_ST.xy + g_FireNoise_ST.zw;
	flameNoiseUv.y = t * g_FlameSpeed + flameNoiseUv.y;
	float flameNoise = pow( abs( PICTURE( g_tEffect1, flameNoiseUv ).r ), g_NoisePow );
	float flameBand = min( flameNoise * flameMask, 1.0 );
	float flameMiddle = ( flameBand >= g_MiddleClip ) ? 1.0 : 0.0;
	float flameInner = ( flameBand >= g_InnerClip ) ? 1.0 : 0.0;
	// Base colour outside, noise colour in the middle band, inner colour at the core.
	float3 flameBase = g_BaseFlame.rgb * g_BaseFlameIntensity;
	float3 flameColour = flameMiddle * ( g_NoiseFlame.rgb * g_InnerFlameIntensity - flameBase ) + flameBase;
	flameColour = flameInner * ( g_InnerFlame.rgb - flameColour ) + flameColour;
	// An overlay of the noise colour growing up the UV.
	flameColour = ( uv.y * g_OverlyPow * g_NoiseFlame.rgb ) * g_InnerFlameIntensity + flameColour;
	colour = flameColour * paint.rgb;
#elif ( S_EFFECT == 33 ) // NinjaKiwi/BTD6/BottomGlow
	float glowAmount = carried.x;
	float4 glowNoise = PICTURE( g_tEffect1, uv * g_NoiseTex_ST.xy + g_NoiseTex_ST.zw ) * glowAmount;
	float4 glow = glowNoise * ( g_GlowColor * g_GlowIntensity );
	// The tinted picture with the glow added.
	float4 bottomGlow = PICTURE( g_tEffect0, uv ) * ( g_Tint * g_TintIntensity ) + glow;
	colour = bottomGlow.rgb;
	alpha = bottomGlow.a;
#elif ( S_EFFECT == 34 ) // Unlit/ColorSwap
	// Where the picture's alpha marks it, its colour is tinted by _Color1, swapped towards _Color2 by _ColorChange.
	float4 swapPicture = PICTURE( g_tEffect0, uv );
	float3 swapTint = ( swapPicture.a * g_ColorChange ) * ( g_Color2.rgb - g_Color1.rgb ) + g_Color1.rgb;
	colour = swapPicture.a * ( swapPicture.rgb * swapTint - swapPicture.rgb ) + swapPicture.rgb;
	alpha = 1.0;
#elif ( S_EFFECT == 35 ) // NinjaKiwi/BTD6/CircusGunFire
	// Caustics scrolling up (V) at _FlameSpeed, times a mask scrolling sideways (U) at _MaskSpeed.
	float2 fireCausticsUv = uv * g_caustics_ST.xy + g_caustics_ST.zw;
	fireCausticsUv.y = t * g_FlameSpeed + fireCausticsUv.y;
	float2 fireMaskUv = uv * g_Mask_ST.xy + g_Mask_ST.zw;
	fireMaskUv.x = t * g_MaskSpeed + fireMaskUv.x;
	float fireValue = saturate( PICTURE( g_tEffect0, fireCausticsUv ).r * PICTURE( g_tEffect1, fireMaskUv ).r );
	// Shown where the value is at least _Step - _Step01; the band below _Step takes _Color1 (scaled by the value), above it _Color2.
	float fireShown = ( fireValue >= g_Step - g_Step01 ) ? 1.0 : 0.0;
	float fireBand = max( ( ( fireValue >= g_Step ) ? -1.0 : -0.0 ) + fireShown, 0.0 );
	colour = fireBand * ( g_Color1.rgb * ( fireValue * g_Color1Intensity ) - g_Color2.rgb ) + g_Color2.rgb;
	alpha = fireShown;
#elif ( S_EFFECT == 36 ) // NinjaKiwi/BTD6/3DMoabDesaturate
	// The MOAB's picture made grey, tinted and brightened, lifted by _Color01, with the noise picture added in the tint.
	float4 moabPicture = PICTURE( g_tEffect0, uv );
	float moabGrey = dot( moabPicture.rgb, float3( 0.3, 0.59, 0.11 ) );
	float3 moabColour = ( moabGrey * g_ColorTint.rgb ) * g_Brightness + g_Color01.rgb;
	colour = PICTURE( g_tEffect1, uv ).rgb * g_ColorTint.rgb + moabColour;
	alpha = moabPicture.a;
#elif ( S_EFFECT == 37 ) // NinjaKiwi/BTD6/Gradient_3Color
	// A three-colour gradient up the UV: bottom to middle below _Middle, middle to top above it (alpha too).
	float4 gradUpper = ( ( uv.y - g_Middle ) / ( 1.0 - g_Middle ) ) * ( g_ColorTop - g_ColorMid ) + g_ColorMid;
	gradUpper *= ( uv.y >= g_Middle ) ? 1.0 : 0.0;
	float4 gradLower = ( uv.y / g_Middle ) * ( g_ColorMid - g_ColorBot ) + g_ColorBot;
	float4 gradient = gradLower * ( ( g_Middle >= uv.y ) ? 1.0 : 0.0 ) + gradUpper;
	colour = gradient.rgb;
	alpha = gradient.a;
#elif ( S_EFFECT == 38 ) // Shader Graphs/GrayscaleShader
	// The picture, its colour faded towards its luminance as _Saturation drops (Shader Graph Saturation node).
	float3 greyPicture = PICTURE( g_tEffect0, uv ).rgb;
	float greyLuma = dot( greyPicture, float3( 0.2126729, 0.7151522, 0.0721750 ) );
	colour = g_Saturation * ( greyPicture - greyLuma ) + greyLuma;
	alpha = 1.0;
#elif ( S_EFFECT == 39 ) // NinjaKiwi/BTD6/SpikyBall
	// The picture picks, per channel, between the outer colour (0) and the brightened inner colour (1).
	float4 spikyPicture = PICTURE( g_tEffect0, uv );
	float4 spiky = spikyPicture * ( g_InnerColor * g_InnerIntensity - g_OuterColor ) + g_OuterColor;
	colour = spiky.rgb;
	alpha = spiky.a;
#elif ( S_EFFECT == 40 ) // BTD6/ChameleonShader
	// The chameleon's skin turns from its own colours to the rainbow's as far as _Lerp says.
	float3 own = PICTURE( g_tEffect0, uv * g_MainTex_ST.xy + g_MainTex_ST.zw ).rgb;
	float3 rainbow = PICTURE( g_tEffect1, uv * g_SecondTex_ST.xy + g_SecondTex_ST.zw ).rgb;
	colour = lerp( own, rainbow, g_Lerp );
	alpha = 1.0;
#elif ( S_EFFECT == 41 ) // NinjaKiwi/BTD6/FireStorm
	// The picture's red picks between the two flame colours, smoothly between the two steps; its blue lifts the centre to the
	// bright colour, and its green adds a highlight. Its alpha, stepped the same way, times the particle's, is the opacity.
	float4 stormPicture = PICTURE( g_tEffect0, uv );
	float stormStep = saturate( ( stormPicture.r - g_Min ) / ( g_Max - g_Min ) );
	stormStep = stormStep * stormStep * ( 3.0 - 2.0 * stormStep );
	float3 stormColour = lerp( g_Color0.rgb, g_Color1.rgb, stormStep );
	if ( g_CentreVFX != 0 ) stormColour = lerp( stormColour, g_BrightnessColor.rgb, stormPicture.b );
	float stormHighlight = g_HighlightVFX != 0 ? pow( stormPicture.g * g_HighlightIntensity, g_HighlightPow ) : 0.0;
	colour = stormColour + stormHighlight;
	float stormFade = saturate( ( stormPicture.a - g_AlphaMin ) / ( g_AlphaMax - g_AlphaMin ) );
	alpha = stormFade * stormFade * ( 3.0 - 2.0 * stormFade ) * paint.a;
#elif ( S_EFFECT == 42 ) // Inferno
	// Two layers of the noise scroll across the ring; thinned towards its edges across, eroded, and cut where the particle's
	// alpha leaves too little of it.
	float infernoEdge = pow( 4.0 * uv.x * ( 1.0 - uv.x ), g_SphereClip );
	float4 infernoNoise2 = PICTURE( g_tEffect0, uv * g_T2XY.xy + t * g_T2SpdXY.xy );
	float4 infernoNoise1 = PICTURE( g_tEffect0, uv * g_T1XY.xy + t * g_T1SpdXY.xy );
	float infernoShape = infernoEdge * infernoNoise2.r * ( infernoNoise1.r + 1.0 - 2.0 * g_AlphaErosion ) * 3.0;
	clip( infernoShape * paint.a - g_Cutoff );
	alpha = infernoShape * paint.a;
	// Where the two layers are both bright, the second colour, made brighter.
	float infernoStep = saturate( ( saturate( infernoNoise2.r * infernoNoise1.r ) - g_Min ) / ( g_Max - g_Min ) );
	infernoStep = infernoStep * infernoStep * ( 3.0 - 2.0 * infernoStep );
	colour = lerp( g_Color0.rgb, g_2ndColor.rgb * g_2ndColorBrightness, infernoStep ) * g_OverAllBrightness;
#elif ( S_EFFECT == 43 ) // NinjaKiwi/BTD6/MatrixRune
	// The runes slide across, each column by the mask's green, and glow green and blue as they pulse with time.
	float2 runeAt = uv * g_Tiling.x;
	float4 runeMask = PICTURE( g_tEffect0, runeAt );
	float4 rune = PICTURE( g_tEffect1, float2( t * ( runeMask.g - 0.5 ) + runeAt.x, runeAt.y ) );
	float runeShade = saturate( rune.r * abs( sin( t ) ) + 0.4 );
	colour = runeShade * ( float3( 0.708009481, 1.0, 0.636792421 ) - rune.r * float3( 0.194259405, 1.0, 0.0 ) ) + rune.r * float3( 0.194259405, 1.0, 0.0 );
	alpha = runeShade;
#elif ( S_EFFECT == 44 ) // NinjaKiwi/BTD6/Ghost
	// The picture, brighter where it is clear, with a white rim where the surface turns from the camera.
	float ghostRim = min( pow( max( 1.0 - dot( toCamera, normal ), 0.0 ), g_FresnelPow ), 1.0 );
	ghostRim *= ghostRim;
	float4 ghostPicture = PICTURE( g_tEffect0, uv );
	colour = ghostRim * 0.5 + ghostPicture.rgb * ( 1.8 - ghostPicture.a ) * 2.0;
	alpha = paint.a;
#elif ( S_EFFECT == 45 ) // NinjaKiwi/BTD6/CartoonParticle
	// Two colours picked between by the picture's red (tiled, not offset), a highlight from its green, cut out by its alpha.
	float4 cartoonPicture = PICTURE( g_tEffect0, uv * g_MainTex_ST.xy );
	float cartoonStep = saturate( ( cartoonPicture.r - g_Min ) / ( g_Max - g_Min ) );
	cartoonStep = cartoonStep * cartoonStep * ( 3.0 - 2.0 * cartoonStep );
	colour = lerp( g_Color0.rgb, g_Color1.rgb, cartoonStep ) + ( g_HighlightVFX != 0 ? cartoonPicture.g : 0.0 );
	alpha = cartoonPicture.a >= g_AlphaMin ? 1.0 : 0.0;
#elif ( S_EFFECT == 46 ) // NinjaKiwi/BTD6/Explosion
	// The particle's custom data erodes it: its first number is how far the fire has burnt into smoke, its second where the
	// smoke is cut away. The picture's red steps the smoke through three greys, its green is the fire, its blue the opacity.
	float4 explodePicture = PICTURE( g_tEffect0, uv * g_TextureSample0_ST.xy + g_TextureSample0_ST.zw );
	float explodeStep = saturate( ( explodePicture.g - streams.x ) / ( saturate( streams.x + g_ErosionMax ) - streams.x ) );
	explodeStep = explodeStep * explodeStep * ( 3.0 - 2.0 * explodeStep );
	float3 explodeFire = lerp( g_Fire01Color.rgb * g_Fire01Intensity, g_Fire02Color.rgb * g_Fire02Intensity, explodeStep );
	float3 explodeSmoke = lerp( g_SmokeBlack.rgb, g_SmokeGrey.rgb, explodePicture.r >= g_StepBlackGrey ? 1.0 : 0.0 );
	explodeSmoke = lerp( explodeSmoke, g_SmokeWhite.rgb, explodePicture.r >= g_StepGreyWhite ? 1.0 : 0.0 );
	colour = lerp( explodeSmoke, explodeFire, explodeStep );
	alpha = ( explodePicture.g >= streams.y ? 1.0 : 0.0 ) * explodePicture.b * paint.a;
#elif ( S_EFFECT == 47 ) // Shader Graphs/Dissolve_Particle_Alpha
	// The shape: the picture (premultiplied, adjusted) mixed towards a round falloff from the middle, then sharpened.
	float4 dissolvePicture = PICTURE( g_tEffect1, ( uv + streams.x * g_TextureRandomOffset ) * g_Texture_ST.xy + g_Texture_ST.zw );
	float3 dissolveShape = dissolvePicture.a * dissolvePicture.rgb + g_TextureAdjustment;
	dissolveShape = saturate( lerp( dissolveShape, 1.0 - 2.0 * length( uv - 0.5 ), g_Texture_GradientRatio ) );
	dissolveShape = saturate( ( dissolveShape - g_TextureSharpness ) / ( 1.0 - 2.0 * g_TextureSharpness ) );
	dissolveShape = dissolveShape * dissolveShape * ( 3.0 - 2.0 * dissolveShape );
	// What the noise leaves as the particle's alpha falls, sharpened the same way.
	float4 dissolveNoise = PICTURE( g_tEffect0, ( uv + streams.x * g_DissolveRandomOffset ) * g_Dissolve_ST.xy + g_Dissolve_ST.zw );
	float dissolveLeft = saturate( ( dissolveNoise.r + g_DissolveAdjustment ) * paint.a );
	dissolveLeft = saturate( ( dissolveLeft - g_DissolveSharpness ) / ( 1.0 - 2.0 * g_DissolveSharpness ) );
	dissolveLeft = dissolveLeft * dissolveLeft * ( 3.0 - 2.0 * dissolveLeft );
	float dissolveAlpha = dissolveShape.x * dissolveLeft;
	clip( dissolveAlpha - 0.1 );
	// Coloured from the first colour to the second by how much is left, times the particle's colour.
	colour = lerp( g_Colour1.rgb, g_Colour2.rgb, saturate( dissolveLeft * dissolveShape + g_ColourAdjustment ) ) * paint.rgb;
	alpha = dissolveAlpha * paint.a;
#elif ( S_EFFECT == 48 ) // Shader Graphs/Dissolve_Particle_Additive
	// The shape: the picture (premultiplied, adjusted) mixed towards a round falloff from the middle, then sharpened.
	float4 dissolvePicture = PICTURE( g_tEffect1, ( uv + streams.x * g_TextureRandomOffset ) * g_Texture_ST.xy + g_Texture_ST.zw );
	float3 dissolveShape = dissolvePicture.a * dissolvePicture.rgb + g_TextureAdjustment;
	dissolveShape = saturate( lerp( dissolveShape, 1.0 - 2.0 * length( uv - 0.5 ), g_Texture_GradientRatio ) );
	dissolveShape = saturate( ( dissolveShape - g_TextureSharpness ) / ( 1.0 - 2.0 * g_TextureSharpness ) );
	dissolveShape = dissolveShape * dissolveShape * ( 3.0 - 2.0 * dissolveShape );
	// What the noise leaves as the particle's alpha falls, sharpened the same way.
	float4 dissolveNoise = PICTURE( g_tEffect0, ( uv + streams.x * g_DissolveRandomOffset ) * g_Dissolve_ST.xy + g_Dissolve_ST.zw );
	float dissolveLeft = saturate( ( dissolveNoise.r + g_DissolveAdjustment ) * paint.a );
	dissolveLeft = saturate( ( dissolveLeft - g_DissolveSharpness ) / ( 1.0 - 2.0 * g_DissolveSharpness ) );
	dissolveLeft = dissolveLeft * dissolveLeft * ( 3.0 - 2.0 * dissolveLeft );
	float dissolveAlpha = dissolveShape.x * dissolveLeft;
	clip( dissolveAlpha - 0.1 );
	// Coloured from the first colour to the second by how much is left, times the particle's colour.
	colour = lerp( g_Colour1.rgb, g_Colour2.rgb, saturate( dissolveLeft * dissolveShape + g_ColourAdjustment ) ) * paint.rgb;
	alpha = dissolveAlpha * paint.a;
#elif ( S_EFFECT == 49 ) // BTD6/CartoonAddictive
	// The picture stepped smoothly between the two levels, times the particle's colour and the tint, half again as bright.
	float4 addPicture = PICTURE( g_tEffect0, uv * g_MainTex_ST.xy + g_MainTex_ST.zw );
	float4 addStep = saturate( ( addPicture - g_Min ) / ( g_Max - g_Min ) );
	addStep = addStep * addStep * ( 3.0 - 2.0 * addStep );
	float4 addResult = addStep * paint * 1.5 * g_TintColor;
	colour = addResult.rgb;
	alpha = addResult.a;
#elif ( S_EFFECT == 50 ) // NinjaKiwi/BTD6/VFX/Butterfly
	float4 butterflyPicture = PICTURE( g_tEffect0, uv * g_MainTex_ST.xy + g_MainTex_ST.zw ) * g_Color;
	colour = butterflyPicture.rgb * paint.rgb * g_Emission;
	alpha = butterflyPicture.a * paint.a;
#endif

	surface.vDiffuseColor = 0;
	surface.vSpecularColor = 0;
	// The game draws to a target without HDR, which holds what a shader writes to 0..1 before blending.
	surface.vEmissive = saturate( colour );
	surface.flOpacity = saturate( alpha );
	return PS_FinalCombiner( surface );
}

#endif // PS
