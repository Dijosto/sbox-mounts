HEADER
{
	Description = "Real Virtuality sea: self-contained clipmap ocean shaded directly from RV Sea, WaterExPars, and Underwater configs";
}

FEATURES
{
	#include "common/features.hlsl"
}

MODES
{
	Forward();
}

COMMON
{
	#define S_SPECULAR 1
	#include "common/shared.hlsl"

	// Infinite clipmap grid parameters driven by RvSea.
	float g_flSeaLevel < Attribute( "SeaLevel" ); Default( 0 ); >;
	float3 g_vGridCamera < Attribute( "GridCamera" ); >;
	int g_nClipmapLevels < Attribute( "ClipmapLevels" ); Default( 0 ); >;
	int g_nClipmapCells < Attribute( "ClipmapCells" ); Default( 64 ); >;
	float g_flClipmapBaseCell < Attribute( "ClipmapBaseCell" ); Default( 8 ); >;

	// Conservative terrain dry-land mip pyramid for discarding inland clipmap triangles before rasterization.
	bool g_bHasTerrainCull < Attribute( "HasTerrainCull" ); Default( 0 ); >;
	float4 g_vTerrainBounds < Attribute( "TerrainBounds" ); Default4( 0, 0, 0, 1 ); >;
	Texture2D g_tTerrainCull < Attribute( "TerrainCull" ); SrgbRead( false ); >;

	// 4-band Gerstner swell matching RvSea's CPU wave sampler.
	// Each band packs (dir.x, dir.y, wavenumber, angularFrequency).
	float g_flWaveTime < Attribute( "WaveTime" ); Default( 0 ); >;
	float g_flWaveHeight < Attribute( "WaveHeight" ); Default( 0 ); >;
	float g_flWaveSteepness < Attribute( "WaveSteepness" ); Default( 0.4 ); >;
	float4 g_vWave0 < Attribute( "Wave0" ); >;
	float4 g_vWave1 < Attribute( "Wave1" ); >;
	float4 g_vWave2 < Attribute( "Wave2" ); >;
	float4 g_vWave3 < Attribute( "Wave3" ); >;

	#define RV_WATER_PIXEL_FADE float2( 0.5, 3.0 )
	#define RV_WATER_MESH_FADE float2( 1.5708, 3.1416 )

	float RvClipmapCell( int level )
	{
		return g_flClipmapBaseCell * exp2( level );
	}

	float2 RvClipmapCenter( float cell, float2 camera )
	{
		float snap = cell * 2.0;
		return round( camera / snap ) * snap;
	}

	// Smoothly morph vertices in the outer eighth of a clipmap ring onto the next coarser grid.
	float RvClipmapMorph( float2 p, float2 camera, float cell, int level )
	{
		if ( level >= g_nClipmapLevels - 1 )
			return 0.0;

		float2 d = abs( p - camera ) / cell;
		float range = g_nClipmapCells * 0.125;
		return saturate( (max( d.x, d.y ) - (g_nClipmapCells * 0.5 - range)) / range );
	}

	void RvEvaluateWaves( float2 rest, float footprint, float2 fade, out float3 offset, out float2 slope )
	{
		float4 waves[4] = { g_vWave0, g_vWave1, g_vWave2, g_vWave3 };
		float weights[4] = { 0.50, 0.27, 0.15, 0.08 };
		offset = 0;
		slope = 0;
		if ( g_flWaveHeight <= 0.0 )
			return;

		float steepness = saturate( g_flWaveSteepness );
		float2 tangentX = float2( 1, 0 );
		float2 tangentY = float2( 0, 1 );

		[unroll]
		for ( int i = 0; i < 4; i++ )
		{
			float4 w = waves[i];
			float resolved = 1.0 - smoothstep( fade.x, fade.y, footprint * w.z );
			float amplitude = g_flWaveHeight * weights[i] * resolved;
			float horizontal = steepness * 0.99 * weights[i] / max( w.z, 0.0001 ) * resolved;
			float phase = w.z * dot( w.xy, rest ) - w.w * g_flWaveTime + i * 1.7;
			float s = sin( phase );
			float c = cos( phase );
			offset.xy += w.xy * (horizontal * c);
			offset.z += amplitude * s;
			slope += w.xy * (w.z * amplitude * c);
			float compression = w.z * horizontal * s;
			tangentX -= w.xy * (compression * w.x);
			tangentY -= w.xy * (compression * w.y);
		}

		float det = tangentX.x * tangentY.y - tangentY.x * tangentX.y;
		slope = float2(
			tangentY.y * slope.x - tangentX.y * slope.y,
			tangentX.x * slope.y - tangentY.x * slope.x ) / max( det, 0.000001 );
	}
}

struct VertexInput
{
	#include "common/vertexinput.hlsl"
};

struct PixelInput
{
	#include "common/pixelinput.hlsl"
	float2 waterPoint : TEXCOORD8;
	float2 waterRest : TEXCOORD9;
	float2 rippleFade : TEXCOORD10;
};

VS
{
	#include "common/vertex.hlsl"

	PixelInput MainVs( VertexInput i )
	{
		PixelInput o = ProcessVertex( i );

		if ( g_nClipmapLevels > 0 )
		{
			int level = (int)i.vTexCoord2.x;
			float2 camera = g_vGridCamera.xy;
			float cell = RvClipmapCell( level );
			float2 center = RvClipmapCenter( cell, camera );
			float2 p = center + i.vTexCoord.xy * cell;

			// Slide odd vertices onto even neighbours near the outer edge so rings meet seamlessly.
			float morph = RvClipmapMorph( p, camera, cell, level );
			float2 index = round( center / cell ) + i.vTexCoord.xy;
			p -= (index - 2.0 * floor( index * 0.5 )) * cell * morph;
			float footprint = cell * (1.0 + morph);

			// Clamp excess vertices onto the coarser level's inner hole edge.
			if ( level < g_nClipmapLevels - 1 )
			{
				float parentCell = cell * 2.0;
				float2 parentCenter = RvClipmapCenter( parentCell, camera );
				float hole = (g_nClipmapCells / 4 + 1) * parentCell;
				p = clamp( p, parentCenter - hole, parentCenter + hole );
			}

			// Cull inland clipmap triangles whose entire +/-2*cell neighborhood is strictly above sea level.
			if ( g_bHasTerrainCull )
			{
				float2 cullUv = (p - g_vTerrainBounds.xy) * g_vTerrainBounds.z;
				float uvMargin = max( cell * 2.0, g_vTerrainBounds.w ) * g_vTerrainBounds.z;
				if ( cullUv.x > uvMargin && cullUv.x < 1.0 - uvMargin && cullUv.y > uvMargin && cullUv.y < 1.0 - uvMargin )
				{
					float mip = ceil( clamp( log2( max( cell * 2.0 / max( g_vTerrainBounds.w, 1.0 ), 1.0 ) ), 0.0, 8.0 ) );
					float dry = g_tTerrainCull.SampleLevel( g_sBilinearClamp, cullUv, mip ).r;
					if ( dry > 0.99 )
					{
						o.vPositionWs = float3( p, g_flSeaLevel );
						o.vPositionPs = asfloat( 0x7fc00000 ).xxxx;
						o.vNormalWs = float3( 0, 0, 1 );
						o.waterPoint = p;
						o.waterRest = p;
						o.rippleFade = 0;
						return FinalizeVertex( o );
					}
				}
			}

			float3 offset;
			float2 slope;
			RvEvaluateWaves( p, footprint, RV_WATER_MESH_FADE, offset, slope );

			o.vPositionWs = float3( p + offset.xy, g_flSeaLevel + offset.z );
			o.vPositionPs = Position3WsToPs( o.vPositionWs );
			o.vNormalWs = normalize( float3( -slope.x, -slope.y, 1.0 ) );
			o.waterPoint = p + offset.xy;
			o.waterRest = p;
		}
		else
		{
			o.waterPoint = o.vPositionWs.xy;
			o.waterRest = o.waterPoint;
		}

		// VSWater fades each band by the eye-to-vertex distance before wave displacement.
		float height = (g_vCameraPositionWs.z - g_flSeaLevel) * 0.0254;
		float distanceMetres = length( float3( (o.waterRest - g_vCameraPositionWs.xy) * 0.0254, height ) );
		float2 range = distanceMetres / (1.0 + abs( height ) * float2( 0.02, 1.0 / 30.0 ));
		o.rippleFade = saturate( (float2( 1000, 35 ) - range) / float2( 700, 20 ) );
		return FinalizeVertex( o );
	}
}

PS
{
	// Use per-pixel environment/reflection instead of one baked probe for the whole ocean.
	#define NEEDS_LIGHT_PROBE false
	#define S_DIFFUSE_TWO_SIDED 1

	// Drawn after opaques, reading framebuffer color + depth; does not write depth.
	#define DEPTH_STATE_ALREADY_SET 1
	#define BLEND_MODE_ALREADY_SET 1
	#define S_TRANSLUCENT 1
	RenderState( BlendEnable, true );
	RenderState( SrcBlend, SRC_ALPHA );
	RenderState( DstBlend, INV_SRC_ALPHA );
	RenderState( DepthWriteEnable, false );

	#include "common/pixel.hlsl"
	#include "common/classes/Depth.hlsl"
	#include "common/classes/ScreenSpaceTrace.hlsl"
	#include "common/classes/DynamicReflections.hlsl"
	#include "common/classes/Fog.hlsl"

	// Single clipmap mesh draws both top surface and underside; SV_IsFrontFace picks the side.
	RenderState( CullMode, NONE );

	BoolAttribute( bWantsFBCopyTexture, true );
	Texture2D g_tFrameBufferCopyTexture < Attribute( "FrameBufferCopyTexture" ); SrgbRead( false ); >;
	float4 g_vFrameBufferCopyRectangle < Attribute( "FrameBufferCopyRectangle" ); Default4( 0.0, 0.0, 1.0, 1.0 ); >;

	// The copy can be larger than the viewport: address it by viewport UV, kept to the viewport's texel centres.
	float3 SampleFrameBufferCopy( float2 pixel )
	{
		float2 halfTexel = g_vInvViewportSize * 0.5;
		float2 uv = clamp( CalculateViewportUv( pixel ), halfTexel, 1.0 - halfTexel );
		return g_tFrameBufferCopyTexture.SampleLevel( g_sBilinearClamp, uv * g_vFrameBufferCopyRectangle.zw, 0 ).rgb;
	}

	SamplerState SeaSampler < Filter( ANISOTROPIC ); MaxAniso( 8 ); AddressU( WRAP ); AddressV( WRAP ); >;

	// Ripple normal map (water2_nohq.paa converted to BC5 RG).
	CreateInputTexture2D( DetailNormal, Linear, 8, "", "_normal", "Detail,10/10", Default3( 0.5, 0.5, 1 ) );
	Texture2D g_tDetailNormal < Channel( RGB, Box( DetailNormal ), Linear ); OutputFormat( BC7 ); SrgbRead( false ); >;
	CreateInputTexture2D( FineNormal, Linear, 8, "", "_fine", "Detail,10/11", Default4( 0.5, 0.5, 1, 0.5 ) );
	Texture2D g_tFineNormal < Channel( RGBA, Box( FineNormal ), Linear ); OutputFormat( BC7 ); SrgbRead( false ); >;
	bool g_bPackedWaterNormals < Default( 0 ); >;
	float g_flDetailScale < Default( 787.4 ); Range( 1, 8192 ); UiGroup( "Detail,10/20" ); >;
	float g_flDetailStrength < Default( 1.2 ); Range( 0, 4 ); UiGroup( "Detail,10/30" ); >;
	float g_flDetailTime < Attribute( "DetailTime" ); Default( 0 ); >;
	bool g_bArma3Ripples < Default( 0 ); >;

	// Shoreline foam texture (edgefoam_dxt1.paa on Arma 3).
	CreateInputTexture2D( ShoreFoam, Srgb, 8, "", "", "Foam,15/10", Default4( 0, 0, 0, 0 ) );
	Texture2D g_tShoreFoam < Channel( RGBA, Box( ShoreFoam ), Srgb ); OutputFormat( RGBA8888 ); SrgbRead( true ); >;
	float g_flShoreFoamStrength < Default( 0 ); Range( 0, 2 ); UiGroup( "Foam,15/20" ); >;
	CreateInputTexture2D( SeaFoam, Linear, 8, "", "_seafoam", "Foam,15/30", Default4( 0, 0, 0, 0 ) );
	Texture2D g_tSeaFoam < Channel( RGBA, Box( SeaFoam ), Linear ); OutputFormat( RGBA8888 ); SrgbRead( false ); >;
	bool g_bSeaFoam < Default( 0 ); >;

	// Optional island landscape reflection cubemap bound by RvSea.
	bool g_bSeaSSR < Attribute( "SeaSSR" ); Default( 1 ); >;
	bool g_bHasReflectionCube < Attribute( "HasReflectionCube" ); Default( 0 ); >;

	// Whether the eye is below the waves over it, from RvSea's own wave evaluation.
	bool g_bCameraUnderwater < Attribute( "CameraUnderwater" ); Default( 0 ); >;
	TextureCube g_tReflectionCube < Attribute( "ReflectionCube" ); SrgbRead( false ); >;
	TextureCube g_tWeatherReflectionCube < Attribute( "WeatherReflectionCube" ); SrgbRead( false ); >;
	float g_flSeaReflectionBlend < Attribute( "SeaReflectionBlend" ); Default( 0 ); >;
	float3 g_vSeaProbeSky < Attribute( "SeaProbeSky" ); Default3( 0, 0, 0 ); >;
	float3 g_vSeaSky < Attribute( "SeaSky" ); Default3( 0, 0, 0 ); >;
	float3 g_vSeaHorizon < Attribute( "SeaHorizon" ); Default3( 0, 0, 0 ); >;
	float3 g_vLitWaterColor < Default3( 0, 0, 0 ); >;
	float3 g_vDiffuseExtinction < Default3( 0, 0, 0 ); >;
	float3 g_vSeaSunLight < Attribute( "SeaSunLight" ); Default3( 0, 0, 0 ); >;
	float3 g_vSeaAmbientLight < Attribute( "SeaAmbientLight" ); Default3( 0, 0, 0 ); >;
	float g_flSeaOvercast < Attribute( "SeaOvercast" ); Default( 0 ); >;
	float g_flOvercastRoughness < Default( 0 ); >;
	float3 g_vReflectionTint < Attribute( "ReflectionTint" ); Default3( 1, 1, 1 ); >;

	// WaterExPars: volume scattering color & density, and per-channel RGB extinction per metre.
	float3 g_vScatterColor < UiType( Color ); Default3( 0.03015, 0.07155, 0.09045 ); UiGroup( "Water,20/10" ); >;
	float g_flScatterDensity < Default( 0.07 ); Range( 0, 1 ); UiGroup( "Water,20/20" ); >;
	float3 g_vExtinction < Default3( 0.1814, 0.0159, 0.0111 ); UiGroup( "Water,20/30" ); >;

	// WaterExPars refraction: min/max bend and depth (metres) at which max bend is reached.
	float2 g_vRefraction < Default2( 0.03, 0.14 ); UiGroup( "Refraction,30/10" ); >;
	float g_flRefractionMaxDist < Default( 5.1 ); UiGroup( "Refraction,30/20" ); >;

	// Sun specular roughness (from specularPowerOvercast0) and reflection strength (ssReflectionStrength).
	float g_flRoughness < Default( 0.226 ); Range( 0, 1 ); UiGroup( "Surface,40/10" ); >;
	float g_flReflectionRippleInfluence < Default( 1 ); Range( 0, 1 ); >;
	float2 g_vSeaReflectionFade < Default2( 0, 0 ); >;
	float g_flSunRippleInfluence < Default( 1 ); Range( 0, 1 ); >;
	float g_flSpecularNormalModify < Default( 0 ); >;
	float2 g_vSunSpecularPower < Default2( 750, 50 ); >;
	float g_flSunSpecularIntensity < Default( 100 ); >;
	float g_flReflectionStrength < Default( 0.85 ); Range( 0, 1 ); UiGroup( "Surface,40/20" ); >;

	// Underwater.waterColor: color reflected outside Snell's window when looking up from underwater.
	float3 g_vUnderwaterColor < UiType( Color ); Default3( 0.04, 0.16, 0.22 ); UiGroup( "Surface,40/30" ); >;

	float2 WaterNormalXY( float2 uv )
	{
		float4 texel = g_tDetailNormal.Sample( SeaSampler, uv );
		return (g_bPackedWaterNormals ? texel.ga : texel.rg) * 2.0 - 1.0;
	}

	// Arma 3's water vertex shader scrolls three aligned UV sets in island metres.
	float2 Arma3RippleSlope( float2 point, float2 fade, out float crestFoam )
	{
		// The packed ripple tiles and their normal channels have separate orientations.
		float2 metres = point * 0.0254;
		float2 coarseUV = metres / 500.0 + g_flWaveTime * 0.004;
		float2 middleUV = metres / 50.0 + g_flWaveTime * 0.003;
		float2 fineUV = metres / 15.0 + g_flWaveTime * 0.002;
		float2 broad = WaterNormalXY( coarseUV ) + WaterNormalXY( middleUV );
		crestFoam = 0;
		if ( g_bSeaFoam )
		{
			float flatness = rsqrt( 1.0 + 4.0 * dot( broad, broad ) );
			float flat = saturate( (flatness - 0.7) * 5.0 );
			float mask = g_tSeaFoam.Sample( SeaSampler, coarseUV * 50.1 ).r
				+ g_tSeaFoam.Sample( SeaSampler, middleUV * 10.2 ).r
				+ g_tSeaFoam.Sample( SeaSampler, fineUV * 0.11 ).r;
			crestFoam = saturate( mask - 2.4 ) * (1.0 - flat) * (1.5 - flat);
		}
		float2 middle = 0;
		float2 fine = 0;
		// Approximate the animated shader constants with a normalized four-phase blend.
		[unroll]
		for ( int i = 0; i < 4; ++i )
		{
			float offset = i * 0.25;
			float weight = 0.25 * (1.0 - cos( (g_flWaveTime * 0.25 + offset) * 6.2831853 ));
			middle += WaterNormalXY( middleUV + offset ) * weight;
			float2 fineSlope = g_bPackedWaterNormals
				? g_tFineNormal.Sample( SeaSampler, fineUV + offset ).ga * 2.0 - 1.0
				: WaterNormalXY( fineUV + offset );
			fine += fineSlope * weight;
		}
		float2 slope = broad * 1.8 + middle * (fade.x * 1.6) + fine * (fade.y * 1.2);
		return float2( -slope.y, slope.x ) * g_flDetailStrength;
	}

	// 3-octave opposing-scroll ripple normal slope with SampleGrad for shimmer-free distance filtering.
	float2 SampleRippleSlope( float2 point )
	{
		float strength = clamp( g_flDetailStrength, 0.0, 4.0 );
		if ( !(strength > 0.0) )
			return 0;

		static const float3 weights = float3( 0.60, 0.35, 0.15 );
		static const float2 dirs[3] =
		{
			float2( 1.0, 0.0 ),
			float2( -0.5, 0.8660254 ),
			float2( -0.5, -0.8660254 )
		};

		float2 dx = ddx( point );
		float2 dy = ddy( point );
		float scale = clamp( g_flDetailScale, 1.0, 8192.0 ) * 2.0;
		float2 slope = 0;

		[unroll]
		for ( int layer = 0; layer < 3; layer++ )
		{
			// Rotate the sample footprint with the tile, then rotate its normal back
			// into the common wave plane before adding the next frequency band.
			float2 u = dirs[layer];
			float2 v = float2( -u.y, u.x );
			float2 uv = float2( dot( point, u ), dot( point, v ) ) / scale;
			float2 du = float2( dot( dx, u ), dot( dx, v ) ) / scale;
			float2 dv = float2( dot( dy, u ), dot( dy, v ) ) / scale;
			uv += float2( g_flDetailTime / sqrt( scale ), layer * 0.37 );
			float2 xy = g_tDetailNormal.SampleGrad( SeaSampler, uv, du, dv ).rg * 2.0 - 1.0;
			float nz = sqrt( max( 1.0 - dot( xy, xy ), 0.0625 ) );
			slope -= (u * xy.x + v * xy.y) * (weights[layer] / nz);
			scale *= 0.4;
		}
		return slope * strength;
	}

	// Exact dielectric Fresnel for air -> water (eta = 1 / 1.333).
	float AirToWaterFresnel( float cosine )
	{
		// PSWater uses Schlick's fifth-power curve for the above-water view.
		if ( g_bArma3Ripples )
			return 0.02 + 0.98 * pow( 1.0 - cosine, 5.0 );

		float eta = 1.0 / 1.333;
		float sinT2 = eta * eta * (1.0 - cosine * cosine);
		float cosT = sqrt( max( 1.0 - sinT2, 0.0 ) );
		float rs = (eta * cosine - cosT) / max( eta * cosine + cosT, 0.0001 );
		float rp = (eta * cosT - cosine) / max( eta * cosT + cosine, 0.0001 );
		return saturate( (rs * rs + rp * rp) * 0.5 );
	}

	// Exact dielectric Fresnel for water -> air (Snell's window + total internal reflection).
	float WaterToAirFresnel( float cosine )
	{
		float eta = 1.333;
		float sinT2 = eta * eta * (1.0 - cosine * cosine);
		if ( sinT2 >= 1.0 )
			return 1.0;

		float cosT = sqrt( 1.0 - sinT2 );
		float rs = (eta * cosine - cosT) / max( eta * cosine + cosT, 0.0001 );
		float rp = (eta * cosT - cosine) / max( eta * cosT + cosine, 0.0001 );
		return saturate( (rs * rs + rp * rp) * 0.5 );
	}

	float3 WaterBodyRadiance()
	{
		float3 body = g_vLitWaterColor * g_vSeaSunLight + g_vScatterColor * g_vSeaAmbientLight;
		if ( g_bArma3Ripples )
		{
			// Broad daylight scattered near the surface also carries the brightness of the sky.
			const float3 luma = float3( 0.2126, 0.7152, 0.0722 );
			body += 0.18 * dot( g_vScatterColor, luma ) * dot( g_vSeaSky + g_vSeaHorizon, luma );
		}
		return body;
	}

	float3 SampleSeaEnvironment( Material m, float3 view, float3 normal, float roughness )
	{
		if ( g_bHasReflectionCube )
		{
			float3 ray = reflect( -view, normal );
			uint w, h, levels;
			g_tReflectionCube.GetDimensions( 0, w, h, levels );
			float mip = sqrt( saturate( roughness ) ) * max( levels - 1.0, 0.0 );
			// The landscape probe contains terrain around its horizon even out at sea.
			// Use its sky for an Arma 3 screen-space miss. Nearby land comes from SSR.
			float3 cubeRay = ray;
			if ( g_bArma3Ripples )
				cubeRay.z = max( abs( ray.z ), 0.4 );
			float3 probe = g_tReflectionCube.SampleLevel( g_sTrilinearClamp, cubeRay, mip ).rgb;
			if ( g_flSeaReflectionBlend > 0.0 )
				probe = lerp( probe, g_tWeatherReflectionCube.SampleLevel( g_sTrilinearClamp, cubeRay, mip ).rgb, g_flSeaReflectionBlend );
			float3 lighting = g_vReflectionTint;
			if ( max( g_vSeaProbeSky.r, max( g_vSeaProbeSky.g, g_vSeaProbeSky.b ) ) > 0.001 && any( g_vSeaHorizon > 0 ) )
			{
				float3 sky = lerp( g_vSeaSky, g_vSeaHorizon, pow( 1.0 - saturate( ray.z ), 3.2 ) );
				float skyWeight = g_bArma3Ripples ? 1.0 : smoothstep( -0.08, 0.04, ray.z );
				lighting = lerp( lighting, sky / max( g_vSeaProbeSky, 0.01 ), skyWeight );
			}
			float3 radiance = max( probe * lighting, 0.0 );
			if ( g_bArma3Ripples )
			{
				float width = max( roughness, 0.001 );
				// A downward reflection sees another sky-lit wave face. Approximate that
				// second bounce on a probe miss, using the current weather's sky.
				float skyFraction = lerp( 0.25, 1.0, smoothstep( -width, width, ray.z ) );
				radiance = lerp( WaterBodyRadiance(), radiance, skyFraction );
			}
			return radiance;
		}

		return EnvMap::From( m.WorldPosition, m.ScreenPosition, normal, float2( roughness, roughness ) );
	}

	// Metres of water along the view ray between the surface and the opaque scene behind it.
	float WaterPathMetres( float2 pixel, float surfaceDepth, float rayCosine )
	{
		float behind = Depth::GetLinear( pixel );
		return max( behind - surfaceDepth, 0.0 ) / rayCosine * 0.0254;
	}

	// Depth-buffer shoreline foam using edgefoam_dxt1.paa along shallow beaches, rocks, and piers.
	float SampleShoreFoam( float2 worldXY, float verticalDepth, float surfaceDepth )
	{
		if ( g_flShoreFoamStrength <= 0.0 || verticalDepth >= 1.80 )
			return 0.0;

		// Fade out past ~600m so distant coastlines stay clean without texture aliasing.
		float distFade = 1.0 - smoothstep( 12000.0, 24000.0, surfaceDepth );
		if ( distFade <= 0.0 )
			return 0.0;

		// Two gently pulsing wave-wash layers anchored in world space (~4m tile).
		float2 uv = worldXY * (1.0 / (4.0 * 39.37008));
		float surge = sin( g_flWaveTime * 1.15 + worldXY.x * 0.003 + worldXY.y * 0.002 ) * 0.14;
		float laceA = g_tShoreFoam.Sample( SeaSampler, uv + float2( g_flWaveTime * 0.015, g_flWaveTime * 0.010 ) ).r;
		float laceB = g_tShoreFoam.Sample( SeaSampler, uv * 1.37 - float2( g_flWaveTime * 0.012, -g_flWaveTime * 0.018 ) ).r;
		float lace = max( laceA, laceB * 0.85 );

		// Crisp contact line right at the waterline.
		float contact = (1.0 - smoothstep( 0.0, 0.18, verticalDepth )) * smoothstep( 0.0, 0.015, verticalDepth );
		// Rolling surf wash rings creeping up the shallow slope.
		float wavePhase = verticalDepth * 7.5 - g_flWaveTime * 2.0 + (laceA - 0.5) * 1.8;
		float washCrest = pow( saturate( sin( wavePhase ) * 0.5 + 0.5 ), 2.2 );
		float shallowFade = 1.0 - smoothstep( 0.15, 1.80, verticalDepth );
		float wash = washCrest * shallowFade * saturate( (lace - 0.25) * 2.2 );
		// Primary breaking surf band near the shore.
		float band = saturate( 1.0 - abs( verticalDepth - (0.22 + surge) ) / (0.28 + 0.52 * lace) ) * saturate( (lace - 0.30) * 2.3 );

		float foam = max( contact * 0.82, max( band, wash * 0.72 ) );
		return saturate( foam * g_flShoreFoamStrength * distFade );
	}

	float4 MainPs( PixelInput i, bool isFrontFace : SV_IsFrontFace ) : SV_Target0
	{
		Material m = Material::Init( i );
		bool underwater = !isFrontFace;

		// Nothing culls or depth-sorts the one mesh that draws both sides, so a far wave's underside
		// would show through a near crest. Keep only the side the eye is on, as culling would.
		if ( underwater != g_bCameraUnderwater )
			discard;
		float3 view = g_matViewToProjection[3].w != 0.0
			? -normalize( g_vCameraDirWs.xyz )
			: normalize( g_vCameraPositionWs - m.WorldPosition );

		// High-frequency wave normal + animated ripple normal map.
		float3 waveOffset;
		float2 gradient;
		RvEvaluateWaves( i.waterRest, length( fwidth( i.waterRest ) ), RV_WATER_PIXEL_FADE, waveOffset, gradient );
		float crestFoam = 0;
		float2 ripple;
		if ( g_bArma3Ripples )
			ripple = Arma3RippleSlope( i.waterRest, i.rippleFade, crestFoam );
		else
			ripple = SampleRippleSlope( i.waterPoint );
		float2 sunSlope = gradient + ripple * g_flSunRippleInfluence;
		float3 swell = float3( -gradient, 1.0 );
		float3 perturbation = float3( -ripple, 0.0 );
		if ( g_bArma3Ripples )
		{
			// PSWater orients the packed normal in the displaced mesh's local frame.
			swell = normalize( i.vNormalWs );
			float3 tangentY = normalize( float3( 0.0, swell.z, -swell.y ) );
			float3 tangentX = cross( tangentY, swell );
			perturbation = -ripple.x * tangentX - ripple.y * tangentY;
		}
		float3 normal = normalize( swell + perturbation );
		m.Normal = underwater ? -normal : normal;
		m.Roughness = max( 0.001, lerp( g_flRoughness, max( g_flRoughness, g_flOvercastRoughness ), saturate( g_flSeaOvercast ) ) );

		float2 pixel = i.vPositionSs.xy;
		float rayCosine = max( dot( -view, g_vCameraDirWs.xyz ), 0.05 );
		float surfaceDepth = dot( m.WorldPosition - g_vCameraPositionWs, g_vCameraDirWs.xyz );
		float path = WaterPathMetres( pixel, surfaceDepth, rayCosine );
		float verticalDepth = path * max( abs( view.z ), 0.05 );

		// Smoothly feather the first ~10cm of water so the shoreline never shows a hard seam.
		float shoreEdge = saturate( path / 0.10 );
		// PSWater retains a small fraction of the crest mask away from the shore.
		float foamAlpha = underwater ? 0.0 : max( 0.05 * crestFoam, SampleShoreFoam( i.waterPoint, verticalDepth, surfaceDepth ) );

		// Ripples refract what lies behind more strongly through deeper water.
		// Reject bent samples that would pick up geometry in front of the water surface.
		float bend = lerp( g_vRefraction.x, g_vRefraction.y, saturate( path / max( g_flRefractionMaxDist, 0.001 ) ) );
		if ( underwater )
			bend = g_vRefraction.x;
		float2 shift = Vector3WsToVs( normal - float3( 0, 0, 1 ) ).xy * float2( 1, -1 ) * bend * g_vViewportSize;
		float2 bent = clamp( pixel + shift, g_vViewportOffset, g_vViewportOffset + g_vViewportSize - 1.0 );
		if ( Depth::GetLinear( bent ) > surfaceDepth )
		{
			pixel = bent;
			path = WaterPathMetres( pixel, surfaceDepth, rayCosine );
		}
		float3 behind = SampleFrameBufferCopy( pixel );

		if ( underwater )
		{
			// Looking up from underwater: Snell's window transmits the refracted sky/world above;
			// grazing angles undergo total internal reflection into the deep water color.
			float cosine = saturate( dot( m.Normal, view ) );
			float tir = WaterToAirFresnel( cosine );
			float3 color = lerp( behind, g_vUnderwaterColor, tir );
			if ( g_bFogEnabled )
			{
				float3 scatter = Fog::Apply( m.WorldPosition, 0 );
				float3 transmission = Fog::Apply( m.WorldPosition, 1 ) - scatter;
				color = transmission * color + scatter;
			}
			return float4( color, 1.0 );
		}

		float cosine = saturate( dot( m.Normal, view ) );
		// In PSWater ssReflectionStrength weights the screen hit against its fallback.
		float strength = saturate( g_flReflectionStrength );
		float fresnel = AirToWaterFresnel( cosine ) * shoreEdge * (g_bArma3Ripples ? 1.0 : strength);
		float uncovered = (1.0 - fresnel) * (1.0 - foamAlpha);

		// Beer-Lambert RGB absorption and volume back-scatter from WaterExPars.
		// Over a visible shallow bottom the submerged ray bends toward the surface normal.
		// The opaque buffer supplies the bed height but only along the original sight line.
		float bedDepth = 0.0;
		if ( Depth::GetNormalized( pixel ) > 0.0 )
		{
			bedDepth = max( 0.0, (m.WorldPosition.z - Depth::GetWorldPosition( pixel ).z) * 0.0254 );
			if ( bedDepth > 0.0 )
			{
				float cosSubmerged = sqrt( 1.0 - (1.0 - cosine * cosine) / (1.333 * 1.333) );
				float shallow = 1.0 - smoothstep( g_flRefractionMaxDist, 2.0 * g_flRefractionMaxDist, bedDepth );
				path = lerp( path, min( path, bedDepth / cosSubmerged ), shallow );
			}
		}
		// The opaque pass lights the bed in air. Attenuate the incident diffuse light
		// over the bed's immersion depth and the returning light over the view path.
		float3 throughput = exp( -g_vExtinction * path - g_vDiffuseExtinction * bedDepth );
		float scattered = 1.0 - exp( -g_flScatterDensity * path );
		float3 transmitted = behind * throughput * (1.0 - scattered) * uncovered;
		float transmittedCoverage = dot( throughput, 1.0 / 3.0 ) * (1.0 - scattered) * uncovered;

		// Lit scattered water body + shoreline foam.
		m.Albedo = g_vScatterColor * scattered * uncovered + float3( 0.92, 0.95, 0.97 ) * foamAlpha;
		m.Metalness = 0.0;
		m.AmbientOcclusion = 1.0;

		if ( DepthNormals::WantsDepthNormals() )
			return DepthNormals::Output( m.Normal, m.Roughness, 1.0 );

		m.Normal = normalize( float3( -sunSlope, 1.0 ) );
		if ( g_bArma3Ripples )
		{
			// PSWater blends the full surface normal toward one with a fixed up component for sun glints.
			float3 glintNormal = normalize( float3( normal.xy, 0.6 ) );
			m.Normal = normalize( lerp( normal, glintNormal, g_flSpecularNormalModify ) );
		}
		CombinerInput input = ShadingModelStandard::MaterialToCombinerInput( m );
		input.vSpecularColor = float3( 0.02037, 0.02037, 0.02037 );

		LightingTerms_t lighting = InitLightingTerms();
		ComputeDirectLighting( lighting, input );
		CalculateIndirectLighting( lighting, input );

		float3 diffuse = (lighting.vDiffuse.rgb + lighting.vIndirectDiffuse.rgb) * input.vDiffuseColor.rgb;
		// Light scattered by the water column responds to light crossing the horizontal
		// surface. Individual ripple facets redirect specular light, not the whole column.
		if ( any( g_vLitWaterColor > 0 ) && any( g_vSeaSunLight + g_vSeaAmbientLight > 0 ) )
		{
			float3 foam = (lighting.vDiffuse.rgb + lighting.vIndirectDiffuse.rgb) * 0.92 * foamAlpha;
			diffuse = WaterBodyRadiance() * scattered * uncovered + foam;
		}
		float3 directSpecular = lighting.vSpecular.rgb;
		if ( g_bArma3Ripples && g_DirectionalLightEnabled && !LightmappedLight::UsesLightmaps() && !ProbeLight::UsesProbes() )
		{
			// Replace only the sun lobe; clustered lights still contribute their own highlights.
			float3 sunDiffuse = 0, sunSpecular = 0, sunTransmission = 0;
			ComputeDirectionalLight( input, input.vGeometricNormalWs, sunDiffuse, sunSpecular, sunTransmission );
			float3 reflectedSun = reflect( g_DirectionalLightDirection.xyz, m.Normal );
			float power = lerp( g_vSunSpecularPower.x, g_vSunSpecularPower.y, saturate( g_flSeaOvercast ) );
			float glint = pow( saturate( dot( reflectedSun, view ) ), max( 1.0, power ) );
			float3 sun = g_DirectionalLightColor.rgb;
			if ( LightModulators::Active() )
				sun *= LightModulators::EvaluateSun( input.vPositionWs.xyz, -g_DirectionalLightDirection.xyz );
			float shadow = g_DirectionalLightCascadeCount > 0
				? DirectionalLightShadow::GetVisibilityWithOffset( input.vPositionWithOffsetWs.xyz, input.vGeometricNormalWs, input.vPositionSs ) : 1.0;
			// Bound the fraction of incident sunlight reflected by a wave. Preserve the
			// sun's HDR radiance so that the camera can expose individual glints.
			float reflectedFraction = saturate( glint * AirToWaterFresnel( cosine ) * g_flSunSpecularIntensity );
			directSpecular = max( directSpecular - sunSpecular, 0.0 ) + shadow * sun * reflectedFraction;
		}
		directSpecular *= shoreEdge * (1.0 - foamAlpha);

		// Reflection receives exactly the fraction removed from the water column above.
		// Roughness already filters the cubemap and the direct specular lobe.
		float reflectionFactor = fresnel * (1.0 - foamAlpha);
		float3 reflectionNormal = normalize( g_bArma3Ripples
			? lerp( swell, normal, g_flReflectionRippleInfluence )
			: swell + perturbation * g_flReflectionRippleInfluence );
		float3 environment = SampleSeaEnvironment( m, view, g_bArma3Ripples ? normal : reflectionNormal, m.Roughness );
		// Water renders after opaque depth and normals. Start the trace at the displaced
		// wave surface; the renderer-wide SSR texture was traced from the surface behind it.
		float3 ray = reflect( -view, reflectionNormal );
		// Arma 3 fades rays traveling across the view, where screen depth has little coverage.
		float forwardWeight = g_bArma3Ripples ? strength * saturate( (dot( ray, g_vCameraDirWs.xyz ) - 0.2) * 5.0 ) : 1.0;
		if ( g_bSeaSSR && DynamicReflections::IsEnabled() && ray.z > 0 && fresnel > 0.001 && forwardWeight > 0.0 )
		{
			TraceResult hit = ScreenSpace::Trace( m.WorldPosition, ray, 64 );
			if ( hit.Confidence > 0 )
			{
				hit.Confidence *= forwardWeight;
				float2 hitPixel = g_vViewportOffset + hit.HitUv * g_vViewportSize;
				if ( g_vSeaReflectionFade.x > 0.0 )
				{
					float2 edge = abs( 2.0 * hit.HitUv - 1.0 );
					hit.Confidence *= 1.0 - pow( max( edge.x, edge.y ), g_vSeaReflectionFade.x );
				}
				if ( g_vSeaReflectionFade.y > 0.0 )
				{
					// The mount's 300 m SSR range fades to the weather probe from 100 m.
					float hitMetres = Depth::GetLinear( hitPixel ) * 0.0254;
					hit.Confidence *= pow( saturate( (300.0 - hitMetres) / 200.0 ), g_vSeaReflectionFade.y );
				}
				float3 reflected = SampleFrameBufferCopy( hitPixel );
				// Like refracted scene color, this radiance has already been fogged.
				transmitted += reflected * reflectionFactor * hit.Confidence;
				transmittedCoverage += reflectionFactor * hit.Confidence;
				environment *= 1.0 - hit.Confidence;
			}
		}
		float3 envReflection = environment * reflectionFactor;

		float4 color = float4( diffuse + directSpecular + envReflection + transmitted, 1.0 );
		if ( g_bWireframeMode )
			return g_vWireframeColor;
		if ( ToolsVis::WantsToolsVis() )
			return ShadingModelStandard::DoToolsVis( color, m, lighting );
		if ( !g_bFogEnabled )
			return color;

		// Apply analytic fog only to radiance not already fogged in the framebuffer copy.
		float3 scatter = Fog::Apply( m.WorldPosition, 0 );
		float3 transmission = Fog::Apply( m.WorldPosition, 1 ) - scatter;
		float3 fogged = transmission * (color.rgb - transmitted) + scatter * (1.0 - transmittedCoverage) + transmitted;

		// Apply volumetric fog similarly without double-fogging transmitted seabed.
		float3 volScatter = ApplyVolumetricFog( 0, m.WorldPosition, m.ScreenPosition.xy );
		float3 volLocal = ApplyVolumetricFog( fogged - transmitted, m.WorldPosition, m.ScreenPosition.xy );
		return float4( volLocal + transmitted - volScatter * transmittedCoverage, 1.0 );
	}
}
