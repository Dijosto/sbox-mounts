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
	float g_flDetailScale < Default( 787.4 ); Range( 1, 8192 ); UiGroup( "Detail,10/20" ); >;
	float g_flDetailStrength < Default( 1.2 ); Range( 0, 4 ); UiGroup( "Detail,10/30" ); >;
	float g_flDetailTime < Attribute( "DetailTime" ); Default( 0 ); >;

	// Shoreline foam texture (edgefoam_dxt1.paa on Arma 3).
	CreateInputTexture2D( ShoreFoam, Srgb, 8, "", "", "Foam,15/10", Default4( 0, 0, 0, 0 ) );
	Texture2D g_tShoreFoam < Channel( RGBA, Box( ShoreFoam ), Srgb ); OutputFormat( RGBA8888 ); SrgbRead( true ); >;
	float g_flShoreFoamStrength < Default( 0 ); Range( 0, 2 ); UiGroup( "Foam,15/20" ); >;

	// Optional island landscape reflection cubemap bound by RvSea.
	bool g_bHasReflectionCube < Attribute( "HasReflectionCube" ); Default( 0 ); >;

	// Whether the eye is below the waves over it, from RvSea's own wave evaluation.
	bool g_bCameraUnderwater < Attribute( "CameraUnderwater" ); Default( 0 ); >;
	TextureCube g_tReflectionCube < Attribute( "ReflectionCube" ); SrgbRead( false ); >;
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
	float g_flReflectionStrength < Default( 0.85 ); Range( 0, 1 ); UiGroup( "Surface,40/20" ); >;

	// Underwater.waterColor: color reflected outside Snell's window when looking up from underwater.
	float3 g_vUnderwaterColor < UiType( Color ); Default3( 0.04, 0.16, 0.22 ); UiGroup( "Surface,40/30" ); >;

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
		float scale = clamp( g_flDetailScale, 1.0, 8192.0 );
		float2 phaseOffset = 0;
		float2 slope = 0;

		[unroll]
		for ( int layer = 0; layer < 3; layer++ )
		{
			float w = weights[layer];
			float2 uv = (point + phaseOffset) / scale;
			float2 travel = dirs[layer] * g_flDetailTime / sqrt( scale );
			float2 first = g_tDetailNormal.SampleGrad( SeaSampler, uv + travel, dx / scale, dy / scale ).rg - 0.5;
			float2 warp = first * (0.035 * w);
			float2 second = g_tDetailNormal.SampleGrad( SeaSampler, uv - travel + float2( 0.37, 0.61 ) + warp, dx / scale, dy / scale ).rg - 0.5;
			slope += (first + second) * w;
			phaseOffset += warp * scale * w * 0.4;
			scale *= 0.4;
		}

		return slope * (strength * 0.3 / 1.1);
	}

	// Exact dielectric Fresnel for air -> water (eta = 1 / 1.333).
	float AirToWaterFresnel( float cosine )
	{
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

	float3 SampleSeaEnvironment( Material m, float3 view, float3 normal, float roughness )
	{
		if ( g_bHasReflectionCube )
		{
			float3 ray = reflect( -view, normal );
			uint w, h, levels;
			g_tReflectionCube.GetDimensions( 0, w, h, levels );
			float mip = sqrt( saturate( roughness ) ) * max( levels - 1.0, 0.0 );
			return max( g_tReflectionCube.SampleLevel( g_sTrilinearClamp, ray, mip ).rgb * g_vReflectionTint, 0.0 );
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
		gradient += SampleRippleSlope( i.waterPoint );
		float3 normal = normalize( float3( -gradient.x, -gradient.y, 1.0 ) );
		m.Normal = underwater ? -normal : normal;
		m.Roughness = max( 0.001, g_flRoughness );

		float2 pixel = i.vPositionSs.xy;
		float rayCosine = max( dot( -view, g_vCameraDirWs.xyz ), 0.05 );
		float surfaceDepth = dot( m.WorldPosition - g_vCameraPositionWs, g_vCameraDirWs.xyz );
		float path = WaterPathMetres( pixel, surfaceDepth, rayCosine );
		float verticalDepth = path * max( abs( view.z ), 0.05 );

		// Smoothly feather the first ~10cm of water so the shoreline never shows a hard seam.
		float shoreEdge = saturate( path / 0.10 );
		float foamAlpha = underwater ? 0.0 : SampleShoreFoam( i.waterPoint, verticalDepth, surfaceDepth );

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
			float3 color = lerp( behind, g_vUnderwaterColor * 0.25, tir );
			if ( g_bFogEnabled )
			{
				float3 scatter = Fog::Apply( m.WorldPosition, 0 );
				float3 transmission = Fog::Apply( m.WorldPosition, 1 ) - scatter;
				color = transmission * color + scatter;
			}
			return float4( color, 1.0 );
		}

		float cosine = saturate( dot( m.Normal, view ) );
		float fresnel = AirToWaterFresnel( cosine ) * saturate( g_flReflectionStrength ) * shoreEdge;
		float uncovered = (1.0 - fresnel) * (1.0 - foamAlpha);

		// Beer-Lambert RGB absorption and volume back-scatter from WaterExPars.
		float3 throughput = exp( -g_vExtinction * path );
		float scattered = 1.0 - exp( -g_flScatterDensity * path );
		float3 transmitted = behind * throughput * (1.0 - scattered) * uncovered;
		float transmittedCoverage = dot( throughput, 1.0 / 3.0 ) * (1.0 - scattered) * uncovered;

		// Lit scattered water body + shoreline foam.
		m.Albedo = g_vScatterColor * scattered * uncovered + float3( 0.92, 0.95, 0.97 ) * foamAlpha;
		m.Metalness = 0.0;
		m.AmbientOcclusion = 1.0;

		if ( DepthNormals::WantsDepthNormals() )
			return DepthNormals::Output( m.Normal, m.Roughness, 1.0 );

		CombinerInput input = ShadingModelStandard::MaterialToCombinerInput( m );
		input.vSpecularColor = float3( 0.02037, 0.02037, 0.02037 );

		LightingTerms_t lighting = InitLightingTerms();
		ComputeDirectLighting( lighting, input );
		CalculateIndirectLighting( lighting, input );

		float3 diffuse = (lighting.vDiffuse.rgb + lighting.vIndirectDiffuse.rgb) * input.vDiffuseColor.rgb;
		float3 directSpecular = lighting.vSpecular.rgb * shoreEdge * (1.0 - foamAlpha);

		// Dielectric Fresnel reflection with roughness-dependent GGX BRDF factor.
		float grazing = pow( 1.0 - cosine, 5.0 );
		float waterSchlick = 0.02037 + (1.0 - 0.02037) * grazing;
		float fresnelCorrection = fresnel / max( waterSchlick, 0.0001 );
		uint brdfW, brdfH;
		BRDFLookup.GetDimensions( brdfW, brdfH );
		float lookupCosine = max( cosine, 1.5 / max( (float)brdfW, 1.0 ) );
		float3 reflectionFactor = CalcBRDFReflectionFactor( lookupCosine, IsotropicRoughnessFromAnisotropicRoughness( input.vRoughness ), input.vSpecularColor ) * fresnelCorrection;
		float3 envReflection = SampleSeaEnvironment( m, view, m.Normal, m.Roughness ) * reflectionFactor * (1.0 - foamAlpha);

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
