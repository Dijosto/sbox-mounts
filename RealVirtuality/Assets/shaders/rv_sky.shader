//=========================================================================================================================
// Real Virtuality dynamic atmospheric skybox: zenith-to-horizon gradient, sun/moon discs, procedural stars, and FBM clouds
//=========================================================================================================================

HEADER
{
	DevShader = false;
	CompileTargets = ( IS_SM_50 && ( PC || VULKAN ) );
	Description = "Real Virtuality dynamic skybox with atmospheric gradient, sun, moon, stars, and animated clouds";
	Version = 1;
}

MODES
{
	Forward();
	ToolsShadingComplexity( S_MODE_TOOLS_SHADING_COMPLEXITY );
}

FEATURES
{
}

COMMON
{
	#include "system.fxc"
	#include "vr_common.fxc"
	#include "math_general.fxc"
	#include "sky.fxc"
}

struct VS_INPUT
{
	float4 vPositionOs : POSITION < Semantic( PosXyz ); >;
};

struct PS_INPUT
{
	float3 vSkyLookupInterpolant : TEXCOORD0;
	float3 vPositionWs : TEXCOORD1;

	#if ( PROGRAM == VFX_PROGRAM_VS )
		float4 vPositionPs : SV_Position;
	#endif
	#if ( PROGRAM == VFX_PROGRAM_PS )
		float4 vPositionSs : SV_Position;
	#endif
};

VS
{
	#define IS_SPRITECARD 1
	#include "vr_lighting.fxc"

	PS_INPUT MainVs( const VS_INPUT i )
	{
		PS_INPUT o;

		// Use world-space direction (+Z up) so zenith, sun/moon, and cloud dome align with world coordinates.
		o.vSkyLookupInterpolant.xyz = i.vPositionOs.xyz;

		float flSkyboxScale = g_flNearPlane + g_flFarPlane;
		float3 vPositionWs = g_vCameraPositionWs.xyz + i.vPositionOs.xyz * flSkyboxScale;

		o.vPositionPs.xyzw = Position3WsToPs( vPositionWs.xyz );
		o.vPositionWs.xyz = vPositionWs;

		return o;
	}
}

PS
{
	#include "vr_lighting.fxc"
	#include "volumetric_fog.fxc"
	#include "common/classes/Fog.hlsl"

	StaticCombo( S_MODE_TOOLS_SHADING_COMPLEXITY, 0..1, Sys( ALL ) );

	BoolAttribute( sky, true );

	#if ( S_MODE_TOOLS_SHADING_COMPLEXITY )
		RenderState( ColorWriteEnable0, RGBA );
		RenderState( BlendEnable, true );
		RenderState( SrcBlend, SRC_ALPHA );
		RenderState( DstBlend, ONE );
	#endif

	RenderState( CullMode, NONE );
	RenderState( DepthWriteEnable, false );
	RenderState( DepthEnable, true );
	RenderState( DepthFunc, GREATER_EQUAL );

	// SkyBox2D tint attribute
	float3 g_vTint < Attribute( "SkyTint" ); Default3( 1.0, 1.0, 1.0 ); >;
	float4 g_vShadingComplexity < Source( ShadingComplexity ); >;

	// Atmospheric palette driven by RvEnvironment
	float3 g_vSkyColor < UiType( Color ); Default3( 0.22, 0.44, 0.82 ); >;
	float3 g_vHorizonColor < UiType( Color ); Default3( 0.62, 0.76, 0.90 ); >;
	float3 g_vSunAroundColor < UiType( Color ); Default3( 1.0, 0.85, 0.62 ); >;
	float3 g_vGroundColor < UiType( Color ); Default3( 0.14, 0.16, 0.18 ); >;

	// Celestial bodies
	float3 g_vSunDir < Default3( 0.5, -0.5, 0.707 ); >;
	float3 g_vSunColor < UiType( Color ); Default3( 1.0, 0.95, 0.85 ); >;
	float g_flSunIntensity < Default( 1.0 ); >;
	float3 g_vMoonDir < Default3( -0.5, 0.5, -0.707 ); >;
	float g_flStarVisibility < Default( 0.0 ); >;

	// Animated cloud dome
	float g_flCloudCoverage < Default( 0.25 ); >;
	float g_flCloudBase < Default( 1.5 ); >;
	float g_flCloudThickness < Default( 1.0 ); >;
	float g_flCloudTime < Default( 0.0 ); >;
	float2 g_vWindDir < Default2( 0.707, 0.707 ); >;

	CreateInputTexture2D( CloudNoise, Linear, 8, "", "", "Sky", Default4( 0.5, 0.5, 0.5, 1 ) );
	Texture2D g_tCloudNoise < Channel( RGBA, Box( CloudNoise ), Linear ); OutputFormat( RGBA8888 ); SrgbRead( false ); >;
	SamplerState g_sCloudNoise < Filter( BILINEAR ); AddressU( WRAP ); AddressV( WRAP ); >;

	// -----------------------------------------------------------------------------------------------------------------
	// Procedural noise helpers
	// -----------------------------------------------------------------------------------------------------------------

	float Hash21( float2 p )
	{
		p = frac( p * float2( 123.34, 456.21 ) );
		p += dot( p, p + 45.32 );
		return frac( p.x * p.y );
	}

	float3 Hash33( float3 p3 )
	{
		p3 = frac( p3 * float3( 0.1031, 0.1030, 0.0973 ) );
		p3 += dot( p3, p3.yxz + 33.33 );
		return frac( (p3.xxy + p3.yxx) * p3.zyx );
	}

	// High-quality integer hash (no sin() precision banding on any GPU).
	float2 Grad2( int2 cell )
	{
		uint2 q = uint2( cell );
		uint h = q.x * 1597334677u ^ q.y * 3812015801u;
		h = (h ^ (h >> 16)) * 2246822519u;
		h = (h ^ (h >> 13)) * 3266489917u;
		h ^= (h >> 16);
		float angle = (float)(h & 0xFFFFu) * (6.2831853 / 65536.0);
		return float2( cos( angle ), sin( angle ) );
	}

	// Smooth C2 quintic 2D gradient (Perlin) noise in [0..1].
	float GradientNoise2D( float2 p )
	{
		float2 i = floor( p );
		int2 cell = int2( i );
		float2 f = p - i;
		float2 u = f * f * f * (f * (f * 6.0 - 15.0) + 10.0);

		float n00 = dot( Grad2( cell + int2( 0, 0 ) ), f - float2( 0.0, 0.0 ) );
		float n10 = dot( Grad2( cell + int2( 1, 0 ) ), f - float2( 1.0, 0.0 ) );
		float n01 = dot( Grad2( cell + int2( 0, 1 ) ), f - float2( 0.0, 1.0 ) );
		float n11 = dot( Grad2( cell + int2( 1, 1 ) ), f - float2( 1.0, 1.0 ) );

		return lerp( lerp( n00, n10, u.x ), lerp( n01, n11, u.x ), u.y ) * 0.5 + 0.5;
	}

	// Fast multi-octave cloud FBM backed by a precomputed seamless periodic Perlin texture (R = octaves 0-1, G = octaves 2-4).
	// Two rotated UV lookups prevent visible tiling while replacing 20 per-pixel trig hashes with 2 cached texture fetches.
	float CloudFbm( float2 p, float detailFade )
	{
		float2 uv0 = p * 0.25;
		float2 uv1 = float2( 0.80 * p.x - 0.60 * p.y, 0.60 * p.x + 0.80 * p.y ) * 0.145 + float2( 0.37, 0.61 );
		float4 s0 = g_tCloudNoise.Sample( g_sCloudNoise, uv0 );
		float4 s1 = g_tCloudNoise.Sample( g_sCloudNoise, uv1 );
		float base = s0.x * 0.62 + s1.x * 0.38;
		float detail = s0.y * 0.55 + s1.y * 0.45;
		float detailWeight = 0.28 * detailFade;
		return (base + detail * detailWeight) / (1.0 + detailWeight);
	}

	float SampleCloudDensity( float2 p, float coverage, float detailFade )
	{
		float n = CloudFbm( p, detailFade );
		n = saturate( (n - 0.28) / 0.44 );

		// 0.0 = clear, 0.25 = scattered cumulus, 0.6 = broken deck, 1.0 = full overcast.
		float c = saturate( coverage );
		float threshold = lerp( 0.76, 0.16, c );
		float softness = lerp( 0.26, 0.42, c );
		return smoothstep( threshold, threshold + softness, n );
	}

	// -----------------------------------------------------------------------------------------------------------------
	// Procedural night starfield
	// -----------------------------------------------------------------------------------------------------------------

	float3 StarLayer( float3 vDir, float flScale, float flDensity )
	{
		float3 p = vDir * flScale;
		float3 cell = floor( p );
		float3 local = frac( p ) - 0.5;

		float3 rnd = Hash33( cell );
		if ( rnd.x < flDensity )
			return 0.0;

		float3 offset = (rnd - 0.5) * 0.68;
		float d = length( local - offset );
		float radius = lerp( 0.035, 0.095, rnd.y );
		float star = smoothstep( radius, 0.0, d );
		star = star * star;

		// Subtle scintillation
		float twinkle = 0.80 + 0.20 * sin( g_flCloudTime * (1.8 + rnd.z * 3.5) + rnd.x * 62.8318 );

		// Realistic star color temperature: blue-white, neutral white, warm amber
		float3 tint = lerp( float3( 0.75, 0.86, 1.0 ), float3( 1.0, 0.88, 0.72 ), rnd.z );
		float magnitude = lerp( 0.35, 1.4, pow( rnd.y, 3.0 ) );

		return tint * (star * twinkle * magnitude);
	}

	// -----------------------------------------------------------------------------------------------------------------
	// Main pixel shader
	// -----------------------------------------------------------------------------------------------------------------

	struct PS_OUTPUT
	{
		float4 vColor : SV_Target0;
	};

	PS_OUTPUT MainPs( PS_INPUT i )
	{
		PS_OUTPUT o;

		#if ( S_MODE_TOOLS_SHADING_COMPLEXITY )
		{
			o.vColor.rgba = g_vShadingComplexity.rgba;
			return o;
		}
		#else
		{
			float3 vDir = normalize( i.vSkyLookupInterpolant.xyz );
			float3 vSunDir = normalize( g_vSunDir );
			float3 vMoonDir = normalize( g_vMoonDir );

			float flUp = vDir.z;
			float flUpSat = saturate( flUp );
			float flSunDot = dot( vDir, vSunDir );
			float flMoonDot = dot( vDir, vMoonDir );

			// 1. Zenith-to-horizon atmospheric gradient
			float flHorizonCurve = pow( 1.0 - flUpSat, 3.2 );
			float3 vSky = lerp( g_vSkyColor, g_vHorizonColor, flHorizonCurve );

			// Low-altitude coastal / aerial airlight band
			float flAirlight = exp( -flUpSat * 11.0 ) * 0.35;
			vSky = lerp( vSky, g_vHorizonColor, flAirlight );

			// Solar scatter glow concentrated around the sun and toward the horizon
			float flSunHorizonVis = smoothstep( -0.18, 0.12, vSunDir.z );
			float flSunScatter = pow( saturate( flSunDot ), 4.0 ) * (0.28 + 0.55 * flHorizonCurve);
			flSunScatter *= flSunHorizonVis * (1.0 - saturate( g_flCloudCoverage ) * 0.7);
			vSky += g_vSunAroundColor * flSunScatter * 0.45;

			// Below-horizon ground hemisphere blend
			float flBelow = smoothstep( 0.0, -0.22, flUp );
			vSky = lerp( vSky, g_vGroundColor, flBelow );

			// 2. Crisp HDR sun disc + warm Mie solar aureole (bright enough to bloom naturally)
			float flSunAbove = smoothstep( -0.02, 0.03, vSunDir.z ) * smoothstep( -0.01, 0.015, flUp );
			float flLowSun = 1.0 - smoothstep( 0.02, 0.25, vSunDir.z );
			float3 vWarmSun = lerp( g_vSunColor, g_vSunColor * float3( 1.0, 0.62, 0.30 ), flLowSun * 0.75 );
			float flMieBroad = pow( saturate( flSunDot ), 10.0 ) * 0.45;
			float flMieTight = pow( saturate( flSunDot ), 180.0 ) * 2.6;
			float flSunDisc = smoothstep( 0.99978, 0.99993, flSunDot ) * 42.0;
			float3 vSunContrib = vWarmSun * (flMieBroad + flMieTight + flSunDisc) * max( g_flSunIntensity, 0.0 ) * flSunAbove;

			// 3. Real 3D phase-shaded moon disc (lit by g_vSunDir) with lunar maria, earthshine, and crisp aureole
			float flMoonAbove = smoothstep( -0.04, 0.06, vMoonDir.z ) * smoothstep( -0.02, 0.02, flUp );
			float flDayWash = lerp( 1.0, 0.08, smoothstep( -2.0, 10.0, vSunDir.z * 57.2958 ) );

			// Project ray onto moon tangent plane (angular radius ~0.017 rad for realistic visual presence).
			float3 vMoonUpRef = abs( vMoonDir.z ) < 0.99 ? float3( 0, 0, 1 ) : float3( 1, 0, 0 );
			float3 vMoonRight = normalize( cross( vMoonUpRef, vMoonDir ) );
			float3 vMoonUp = cross( vMoonDir, vMoonRight );
			float2 vMoonLocal = float2( dot( vDir, vMoonRight ), dot( vDir, vMoonUp ) ) / 0.017;
			float flMoonR2 = dot( vMoonLocal, vMoonLocal );
			float flMoonMask = flMoonDot > 0.99 ? smoothstep( 1.0, 0.92, flMoonR2 ) : 0.0;

			// Phase illumination for subtle sky aureole around the moon.
			float flMoonPhase = saturate( 0.5 - 0.5 * dot( vMoonDir, vSunDir ) );
			float flMoonHalo = (pow( saturate( flMoonDot ), 600.0 ) * 0.028 + pow( saturate( flMoonDot ), 110.0 ) * 0.0035) * flMoonPhase;
			float3 vMoonContrib = float3( 0.72, 0.82, 0.98 ) * flMoonHalo * flMoonAbove * flDayWash;

			if ( flMoonMask > 0.001 )
			{
				// Reconstruct 3D sphere normal on the lunar surface and light it directly from the sun.
				float flZ = sqrt( max( 1.0 - flMoonR2, 0.0 ) );
				float3 vMoonNormal = normalize( -vMoonDir * flZ + vMoonRight * vMoonLocal.x + vMoonUp * vMoonLocal.y );
				float flSunLit = smoothstep( -0.06, 0.22, dot( vMoonNormal, vSunDir ) );

				// Multi-scale lunar maria (dark basalt basins) + bright highland craters.
				float2 vLunarUv = vMoonLocal * 1.9 + float2( 2.3, -1.7 );
				float flMariaLarge = GradientNoise2D( vLunarUv * 1.15 );
				float flMariaMed = GradientNoise2D( vLunarUv * 2.6 + float2( 5.4, 3.1 ) );
				float flCraters = GradientNoise2D( vLunarUv * 7.5 + float2( 11.2, 8.7 ) );
				float flAlbedo = lerp( 0.34, 1.0, smoothstep( 0.32, 0.68, flMariaLarge * 0.65 + flMariaMed * 0.35 ) );
				flAlbedo *= lerp( 0.84, 1.08, flCraters );

				// Subtle limb darkening + faint earthshine on the unlit hemisphere.
				float flLimb = lerp( 0.72, 1.0, pow( flZ, 0.45 ) );
				float flLit = max( flSunLit * flLimb, 0.025 );
				float3 vMoonSurface = float3( 0.88, 0.91, 0.96 ) * (flAlbedo * flLit * 0.42);

				// Occlude stars behind the solid lunar disc.
				vMoonContrib += vMoonSurface * flMoonMask * flMoonAbove * flDayWash;
			}

			// 4. Procedural night starfield (occluded behind the solid lunar disc)
			float3 vStars = 0.0;
			if ( g_flStarVisibility > 0.001 && flUp > 0.0 && flMoonMask < 0.5 )
			{
				float flAtmosExtinction = smoothstep( 0.0, 0.20, flUp );
				vStars += StarLayer( vDir, 130.0, 0.82 );
				vStars += StarLayer( vDir, 240.0, 0.87 ) * 0.65;
				vStars *= g_flStarVisibility * flAtmosExtinction * 0.45;
			}

			// 5. Animated multi-octave FBM cloud layer projected onto a curved planetary dome
			float flCloudAlpha = 0.0;
			float3 vCloudColor = 0.0;

			if ( flUp > 0.004 && g_flCloudCoverage > 0.004 )
			{
				// Cancellation-free, horizon-safe dome projection (never blows up or stretches near flUp = 0).
				float flDetailFade = smoothstep( 0.02, 0.35, flUp );
				float2 vWind = length( g_vWindDir ) > 0.001 ? normalize( g_vWindDir ) : float2( 0.707, 0.707 );
				float2 vCloudPos = (vDir.xy / (flUp + 0.18)) * 1.45 + vWind * (g_flCloudTime * 0.012);

				float flDensity = SampleCloudDensity( vCloudPos, g_flCloudCoverage, flDetailFade );

				if ( flDensity > 0.001 )
				{
					// Directional optical-depth probe toward the sun for cloud self-shadowing
					float flThickness = clamp( g_flCloudThickness, 0.2, 4.0 );
					float2 vSunStep = vSunDir.xy * (0.16 * flThickness);
					float flShadowDensity = SampleCloudDensity( vCloudPos + vSunStep, g_flCloudCoverage, flDetailFade );
					float flSelfShadow = exp( -flShadowDensity * (1.35 + g_flCloudCoverage * 0.7) );

					// Henyey-Greenstein forward scattering (bright silver lining around the sun)
					float g = 0.72;
					float g2 = g * g;
					float flHg = (1.0 - g2) / (4.0 * 3.14159265 * pow( max( 1.0 + g2 - 2.0 * g * flSunDot, 0.04 ), 1.5 ));
					float flForwardScatter = clamp( flHg * 0.75, 0.0, 2.5 ) * flSunAbove;

					// Crisp contrast between cool shaded cloud bottoms and bright sunlit tops.
					float3 vCloudShadow = lerp( g_vSkyColor * 0.55, g_vHorizonColor * 0.75, 0.5 ) * lerp( 0.85, 0.45, g_flCloudCoverage );
					float3 vCloudLit = g_vSunColor * max( g_flSunIntensity, 0.0 ) * flSunAbove * (0.85 * flSelfShadow + 0.45 * flForwardScatter * exp( -flDensity * 1.4 ));
					vCloudColor = vCloudShadow * lerp( 0.55, 1.0, flSelfShadow ) + vCloudLit;

					// Aerial perspective fade toward horizon so clouds melt seamlessly into distance haze
					float flHorizonFade = smoothstep( 0.008, 0.18, flUp );
					flCloudAlpha = saturate( flDensity * lerp( 0.88, 0.98, g_flCloudCoverage ) * flHorizonFade );
					vCloudColor = lerp( g_vHorizonColor, vCloudColor, smoothstep( 0.01, 0.24, flUp ) );
				}
			}

			// Composite moon & stars behind clouds, fog the sky/clouds, then add HDR sun penetration on top
			// so the sun doesn't wash out into a flat grey circle under horizon fog.
			float flCloudTransmittance = 1.0 - flCloudAlpha;
			float3 vColor = vSky + (vMoonContrib + vStars) * flCloudTransmittance;
			vColor = lerp( vColor, vCloudColor, flCloudAlpha );
			vColor = max( vColor * g_vTint.rgb, float3( 0.0, 0.0, 0.0 ) );

			float3 vFoggedSky = Fog::ApplySky( i.vPositionWs, i.vPositionSs.xy, vColor, vColor );
			o.vColor.rgb = vFoggedSky + vSunContrib * flCloudTransmittance * g_vTint.rgb;
			o.vColor.a = 1.0;

			return o;
		}
		#endif
	}
}
