
HEADER
{
	Description = "Cyberpunk 2077 material approximation";
}

FEATURES
{
	#include "common/features.hlsl"
	Feature( F_ALPHA_TEST, 0..1, "Translucent" );
	Feature( F_TRANSLUCENT, 0..1, "Translucent" );
	FeatureRule( Allow1( F_ALPHA_TEST, F_TRANSLUCENT ), "Alpha Test and Translucent are not compatible" );
}

MODES
{
	Forward();
	Depth( S_MODE_DEPTH );
	ToolsShadingComplexity( "tools_shading_complexity.shader" );
}

COMMON
{
	StaticCombo( S_RENDER_BACKFACES, F_RENDER_BACKFACES, Sys( ALL ) );
	#include "common/shared.hlsl"
}

struct VertexInput
{
	#include "common/vertexinput.hlsl"
};

struct PixelInput
{
	#include "common/pixelinput.hlsl"
};

VS
{
	#include "common/vertex.hlsl"

	// Decals, stickers and lenses lie exactly on the surface they cover. Drawn as they are, which of the two wins the
	// depth test changes with the angle, and from frame to frame as the view jitters, so they flicker. Overlays are
	// pulled towards the camera by this share of their distance (depth is reversed: nearer is larger).
	float g_flDepthPull < Default( 0 ); >;

	PixelInput MainVs( VertexInput v )
	{
		PixelInput i = FinalizeVertex( ProcessVertex( v ) );
		i.vPositionPs.z *= 1.0 + g_flDepthPull;
		return i;
	}
}

PS
{
	StaticCombo( S_ALPHA_TEST, F_ALPHA_TEST, Sys( ALL ) );
	StaticCombo( S_TRANSLUCENT, F_TRANSLUCENT, Sys( ALL ) );

	// Every texture is uploaded raw: base colours are sRGB-encoded but sampled as linear data, so the
	// g_fl*Srgb switches linearize them here. Normal maps are tangent-space XY with +Y pointing up the image,
	// towards decreasing V (the game's own maps measure that way, SpeedTree billboards most visibly), so Y is
	// negated against the engine's tangent frame, whose bitangent runs along increasing V; Z is reconstructed.
	CreateInputTexture2D( TextureColor, Linear, 8, "None", "_color", ",0/,0/0", Default4( 1, 1, 1, 1 ) );
	CreateInputTexture2D( TextureNormal, Linear, 8, "None", "_normal", ",0/,0/0", Default4( 0.5, 0.5, 1, 1 ) );
	CreateInputTexture2D( TextureRoughness, Linear, 8, "None", "_rough", ",0/,0/0", Default4( 1, 1, 1, 1 ) );
	CreateInputTexture2D( TextureMetalness, Linear, 8, "None", "_metal", ",0/,0/0", Default4( 1, 1, 1, 1 ) );
	CreateInputTexture2D( TextureEmissive, Linear, 8, "None", "_selfillum", ",0/,0/0", Default4( 0, 0, 0, 1 ) );
	CreateInputTexture2D( TextureOpacity, Linear, 8, "None", "_trans", ",0/,0/0", Default4( 1, 1, 1, 1 ) );
	CreateInputTexture2D( TextureMask, Linear, 8, "None", "_mask", ",0/,0/0", Default4( 1, 1, 1, 1 ) );
	CreateInputTexture2D( TextureGradient, Linear, 8, "None", "_color", ",0/,0/0", Default4( 1, 1, 1, 1 ) );
	Texture2D g_tColor < Channel( RGBA, Box( TextureColor ), Linear ); OutputFormat( BC7 ); SrgbRead( false ); >;
	Texture2D g_tNormal < Channel( RGBA, Box( TextureNormal ), Linear ); OutputFormat( BC7 ); SrgbRead( false ); >;
	Texture2D g_tRoughness < Channel( RGBA, Box( TextureRoughness ), Linear ); OutputFormat( BC7 ); SrgbRead( false ); >;
	Texture2D g_tMetalness < Channel( RGBA, Box( TextureMetalness ), Linear ); OutputFormat( BC7 ); SrgbRead( false ); >;
	Texture2D g_tEmissive < Channel( RGBA, Box( TextureEmissive ), Linear ); OutputFormat( BC7 ); SrgbRead( false ); >;
	Texture2D g_tOpacity < Channel( RGBA, Box( TextureOpacity ), Linear ); OutputFormat( BC7 ); SrgbRead( false ); >;
	Texture2D g_tMask < Channel( RGBA, Box( TextureMask ), Linear ); OutputFormat( BC7 ); SrgbRead( false ); >;
	Texture2D g_tGradient < Channel( RGBA, Box( TextureGradient ), Linear ); OutputFormat( BC7 ); SrgbRead( false ); >;

	#define MATERIAL_ALPHA_TEXTURE g_tColor
	#include "common/pixel.hlsl"
	#include "cyberpunk2077_sun.hlsl"
	#include "cyberpunk2077_ground.hlsl"

	SamplerState g_sWrap < Filter( ANISOTROPIC ); AddressU( WRAP ); AddressV( WRAP ); MaxAniso( 16 ); >;
	SamplerState g_sClamp < Filter( BILINEAR ); AddressU( CLAMP ); AddressV( CLAMP ); >;

	float4 g_vColorUv < Default4( 1, 1, 0, 0 ); >;
	float4 g_vNormalUv < Default4( 1, 1, 0, 0 ); >;
	// A sheet of x columns by y rows played at z frames per second (zero for none), and scrolling in UVs per second
	float3 g_vFlipbook < Default3( 1, 1, 0 ); >;
	float2 g_vUvScroll < Default2( 0, 0 ); >;
	float3 g_vColorTint < Default3( 1, 1, 1 ); >;
	float g_flColorSrgb < Default( 1 ); >;
	float g_flEmissiveSrgb < Default( 1 ); >;
	float g_flGradientSrgb < Default( 1 ); >;
	// Single-channel colour or emissive maps, read as grey rather than red
	float g_flColorGrey < Default( 0 ); >;
	float g_flEmissiveGrey < Default( 0 ); >;
	float2 g_vRoughnessRange < Default2( 0, 1 ); >;
	float2 g_vMetalnessRange < Default2( 0, 1 ); >;
	float g_flNormalStrength < Default( 1 ); >;
	float3 g_vEmission < Default3( 0, 0, 0 ); >;
	float g_flOpacity < Default( 1 ); >;
	float g_flGradientMode < Default( 0 ); >;
	float g_flBillboard < Default( 0 ); >;

	// Rooms behind lit windows (window_parallax_interior, window_very_long_distance): x and y a room's width and
	// height in inches, z the share of rooms left dark, w how far their light's colour temperature varies. Zero for
	// anything else. Their emission only shows at night.
	float4 g_vWindowRooms < Default4( 0, 0, 0, 0 ); >;

	// Whether it's dark enough for lights to be on, a scene-wide attribute: 0 by day (the default), 1 at night
	float g_flCp2077Night < Attribute( "Cp2077Night" ); Default( 0 ); >;

	float3 Linearize( float3 color, float srgb )
	{
		return srgb > 0.5 ? SrgbGammaToLinear( color ) : color;
	}

	// SpeedTree billboards are a star of vertical one-sided cards, each a view of the tree from its own direction. The
	// game shows only the cards facing the camera; drawn all at once, the oblique ones smear across each other. The
	// card's plane comes from the position derivatives, since its vertex normals are bent for lighting.
	float BillboardFade( float3 positionWithOffsetWs )
	{
		float3 face = cross( ddx( positionWithOffsetWs ), ddy( positionWithOffsetWs ) );
		float2 across = normalize( face.xy + 1e-6 );
		float2 toCamera = normalize( -positionWithOffsetWs.xy + 1e-6 );

		// Neighbouring views are 45 degrees apart: full strength within about 18 degrees of a card, gone by 37
		return smoothstep( 0.8, 0.95, abs( dot( across, toCamera ) ) );
	}

	float WindowHash( float3 cell )
	{
		return frac( sin( dot( cell, float3( 12.9898, 78.233, 37.719 ) ) ) * 43758.5453 );
	}

	// A window's light at night: the room cell it looks into (along the facade, up it, and which facade) is either
	// left dark or lit, at a colour temperature of its own. Cells follow the surface's own plane, from the position
	// derivatives: smoothed vertex normals vary across a facade and would break its rooms into speckle.
	float3 WindowLight( float3 positionWithOffsetWs, float3 normalWs )
	{
		float3 positionWs = positionWithOffsetWs + g_vHighPrecisionLightingOffsetWs.xyz;
		float3 face = normalize( cross( ddx( positionWithOffsetWs ), ddy( positionWithOffsetWs ) ) + 1e-6 );
		face *= dot( face, normalWs ) < 0 ? -1.0 : 1.0;

		float3 across = normalize( cross( float3( 0, 0, 1 ), face ) + float3( 1e-4, 1e-4, 0 ) );
		float3 cell = floor( float3(
			dot( positionWs, across ) / g_vWindowRooms.x,
			positionWs.z / g_vWindowRooms.y,
			dot( positionWs, face ) / g_vWindowRooms.x + 0.5 ) );

		float lit = step( g_vWindowRooms.z, WindowHash( cell ) );
		float temperature = ( WindowHash( cell + 17.0 ) - 0.5 ) * g_vWindowRooms.w;
		return lit * float3( 1.0 + temperature * 0.3, 1.0, 1.0 - temperature * 0.5 );
	}

	// Where the color and normal maps have moved to by now: the current frame's tile, plus the scroll
	float2 UvAnimation()
	{
		float2 offset = frac( g_vUvScroll * g_flTime );
		if ( g_vFlipbook.z > 0 )
		{
			float2 whole = floor( g_vFlipbook.xy );
			float frame = fmod( floor( g_flTime * g_vFlipbook.z ), whole.x * whole.y );
			offset += float2( fmod( frame, whole.x ), floor( frame / whole.x ) ) / g_vFlipbook.xy;
		}

		return offset;
	}

	float4 MainPs( PixelInput i ) : SV_Target0
	{
		float2 uv = i.vTextureCoords.xy;
		float2 animation = UvAnimation();
		float2 colorUv = uv * g_vColorUv.xy + g_vColorUv.zw + animation;
		float2 normalUv = uv * g_vNormalUv.xy + g_vNormalUv.zw + animation;

		float4 color = g_tColor.Sample( g_sWrap, colorUv );
		if ( g_flColorGrey > 0.5 )
			color.rgb = color.rrr;
		if ( g_flGradientMode > 0.5 )
		{
			// 1: recolour a greyscale map through a gradient. 2: hair, root-to-tip gradient in row 0 tinted by the
			// strand ID gradient in row 1, both looked up by greyscale maps.
			float3 gradient = g_tGradient.Sample( g_sClamp, float2( color.r, 0.25 ) ).rgb;
			if ( g_flGradientMode > 1.5 )
				gradient *= g_tGradient.Sample( g_sClamp, float2( g_tMask.Sample( g_sWrap, uv ).r, 0.75 ) ).rgb;

			color.rgb = Linearize( gradient, g_flGradientSrgb );
		}
		else
		{
			color.rgb = Linearize( color.rgb, g_flColorSrgb );
		}

		float2 normalXy = ( g_tNormal.Sample( g_sWrap, normalUv ).rg * 2.0 - 1.0 ) * float2( 1, -1 ) * g_flNormalStrength;
		float3 normalTs = normalize( float3( normalXy, sqrt( saturate( 1.0 - dot( normalXy, normalXy ) ) ) ) );

		Material m = Material::Init( i );
		m.Albedo = color.rgb * g_vColorTint;
		m.Normal = Vec3TsToWsNormalized( normalTs, i.vNormalWs, i.vTangentUWs, i.vTangentVWs );
		m.Roughness = lerp( g_vRoughnessRange.x, g_vRoughnessRange.y, g_tRoughness.Sample( g_sWrap, colorUv ).r );
		m.Metalness = lerp( g_vMetalnessRange.x, g_vMetalnessRange.y, g_tMetalness.Sample( g_sWrap, colorUv ).r );
		float3 emissive = g_tEmissive.Sample( g_sWrap, colorUv ).rgb;
		if ( g_flEmissiveGrey > 0.5 )
			emissive = emissive.rrr;
		// The mask says where it glows: a proxy sign's lettering, a facade's windows. White for everything else.
		m.Emission = Linearize( emissive, g_flEmissiveSrgb ) * g_vEmission * g_tMask.Sample( g_sWrap, colorUv ).r;
		if ( g_vWindowRooms.x > 0 )
			m.Emission *= WindowLight( i.vPositionWithOffsetWs.xyz, normalize( i.vNormalWs ) ) * g_flCp2077Night;
		m.Opacity = color.a * g_tOpacity.Sample( g_sWrap, uv ).r * g_flOpacity;
		if ( g_flBillboard > 0.5 )
			m.Opacity *= BillboardFade( i.vPositionWithOffsetWs.xyz );

		#if ( S_ALPHA_TEST )
			// The engine scales alpha up by 0.25 per mip before alpha testing, to make up for box-filtered mips losing
			// coverage. The game's mips already keep it (a leaf atlas covers 25-28% at every mip down to 8 pixels), so
			// that would fatten distant leaves into solid cards and bring faded billboard cards back. Divide by the
			// same factor, worked out the same way, so the two cancel.
			float2 alphaTexels = colorUv * float2( TextureDimensions2DS( g_tColor, 0 ) );
			float2 alphaDx = ddx( alphaTexels );
			float2 alphaDy = ddy( alphaTexels );
			float alphaMip = max( 0.0, 0.5 * log2( max( dot( alphaDx, alphaDx ), dot( alphaDy, alphaDy ) ) ) );
			m.Opacity /= 1.0 + alphaMip * 0.25;
		#endif

		m.AmbientOcclusion = 1.0;
		m.Transmission = 0.0;
		m.TextureCoords = colorUv;

		#if ( !S_TRANSLUCENT )
			Cp2077Ground::Blend( i.vPositionWithOffsetWs.xyz + g_vHighPrecisionLightingOffsetWs.xyz, i.vNormalWs.xyz, m );
		#endif

		return ShadeWithDistantSun( i, m );
	}
}
