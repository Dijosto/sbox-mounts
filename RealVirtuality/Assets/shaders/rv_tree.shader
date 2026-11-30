HEADER
{
	Description = "Real Virtuality tree colour and cutout";
}
FEATURES
{
	#include "common/features.hlsl"
	Feature( F_LEAVES, 0..1, "Foliage" );
	Feature( F_TREE_LIGHTMAP, 0..1, "Classic tree lightmap" );
	Feature( F_TREE_NORMAL, 0..1, "Tree normal map" );
	Feature( F_THROUGH_TREE, 0..1, "Procedural tree crown" );
	Feature( F_TRANSLUCENT, 0..1, "Graded foliage opacity" );
	Feature( F_SOFT_LEAVES, 0..1, "Foliage edges resolved through alpha to coverage" );
	FeatureRule( Requires1( F_TRANSLUCENT, F_THROUGH_TREE ), "Legacy crown opacity" );
}
MODES
{
	Forward();
	Depth( S_MODE_DEPTH );
}
COMMON
{
	#define S_UV2 1
	#define CUSTOM_MATERIAL_INPUTS
	#include "common/shared.hlsl"
	StaticCombo( S_THROUGH_TREE, F_THROUGH_TREE, Sys( ALL ) );
}
struct VertexInput
{
	#include "common/vertexinput.hlsl"
	#if S_THROUGH_TREE
		float4 vCrown : COLOR0 < Semantic( Color ); >;
	#endif
};
struct PixelInput
{
	#include "common/pixelinput.hlsl"
	nointerpolation float2 vLodInterval : TEXCOORD15;
	float4 vCrownNormalWs : TEXCOORD13;
	#if S_THROUGH_TREE
		float3 vCrownWs : TEXCOORD14;
	#endif
};
VS
{
	#include "common/vertex.hlsl"
	#include "rv_lod_vertex.hlsl"
	float2 g_vGrassWind < Attribute( "RvGrassWind" ); Default2( 0, 0 ); >;
	PixelInput MainVs( VertexInput v )
	{
		PixelInput o = ProcessVertex( v );
		float3x4 transform = GetTransformMatrix( v.nInstanceTransformID );
		float3 crownOs = float3( v.vPositionOs.xy, max( 0.0, v.vPositionOs.z - 90.0 ) + length( v.vPositionOs.xy ) * 0.35 );
		float3 crownWs = mul( transform, float4( crownOs, 0.0 ) );
		float crownLen = length( crownWs );
		crownWs = crownLen > 0.0001 ? (crownWs / crownLen) : float3( 0.0, 0.0, 1.0 );
		float crownAo = saturate( v.vPositionOs.z / 260.0 );
		o.vCrownNormalWs = float4( crownWs, crownAo );
		#if S_THROUGH_TREE
			float3 p = v.vCrown.xyz * 2 - 1;
			float3 rotated = mul( transform, float4( p, 0 ) );
			o.vCrownWs = rotated * (length( p ) / max( length( rotated ), 0.00001 ));
		#endif
		// Some ground-cover models (including Altis thorn thistles) use tree materials.
		// Positive range denotes ground cover; placed trees use horizontal (negative) range.
		if ( g_vRvRangeEye.w > 0 )
		{
			float remaining;
			o.vLodInterval = RvLodInterval( v.nInstanceTransformID, 1.0 / 3.0, remaining );
			float3 up = mul( transform, float4( 0, 0, 1, 0 ) );
			float height = max( 0, v.vPositionOs.z + g_vGrassWind.y );
			o.vPositionWs -= up * height * (1 - remaining);
			if ( g_vGrassWind.x > 0 )
			{
				float2 root = mul( transform, float4( 0, 0, 0, 1 ) ).xy;
				float phase = dot( root, g_vWindDirection.xy ) * g_vWindStrengthFreqMulHighStrength.y;
				float gust = 0.55 + 0.35 * sin( phase - 2 * g_flTime ) + 0.1 * sin( phase * 1.7 - 3 * g_flTime );
				o.vPositionWs.xy += g_vWindDirection.xy * saturate( g_vWindStrengthFreqMulHighStrength.x ) * gust * (height * length( up )) * g_vGrassWind.x * remaining;
			}
			o.vPositionPs = Position3WsToPs( o.vPositionWs );
		}
		else
		{
			o.vLodInterval = RvLodInterval( v.nInstanceTransformID );

			// Two-stage wind sway for placed trees and bushes:
			// 1) Low-frequency trunk/canopy bend anchored at z <= 0 and phased per tree (fades out by 450m).
			// 2) Higher-frequency branch/leaf flutter weighted toward outer canopy (fades out by 130m).
			float2 root = mul( transform, float4( 0, 0, 0, 1 ) ).xy;
			float2 toCam = root - g_vCameraPositionWs.xy;
			float distSq = dot( toCam, toCam );
			// 450m = 17716.5 in; skip all sway math on distant trees where displacement is sub-pixel.
			if ( v.vPositionOs.z > 0.0 && distSq < 313875000.0 )
			{
				float distM = sqrt( distSq ) * 0.0254;
				float swayFade = 1.0 - smoothstep( 350.0, 450.0, distM );
				float instScale = max( length( mul( transform, float4( 0, 0, 1, 0 ) ) ), 0.0001 );
				float heightM = v.vPositionOs.z * (instScale / 39.3701);

				float2 windDir = g_vWindDirection.xy;
				float windDirLenSq = dot( windDir, windDir );
				windDir = windDirLenSq > 0.000001 ? windDir * rsqrt( windDirLenSq ) : float2( 0.866, 0.5 );
				float2 windPerp = float2( -windDir.y, windDir.x );

				float windStrength = max( saturate( g_vWindStrengthFreqMulHighStrength.x ), 0.15 ) * swayFade;
				float windFreq = g_vWindStrengthFreqMulHighStrength.y > 0.0001 ? g_vWindStrengthFreqMulHighStrength.y : 0.004;

				float bendWeight = pow( min( heightM, 18.0 ), 1.5 );
				float gustPhase = dot( root, windDir ) * windFreq;
				float treePhase = dot( root, float2( 0.0137, 0.0193 ) );

				float primaryWave = 0.35
					+ 0.45 * sin( g_flTime * 1.15 - gustPhase + treePhase * 0.35 )
					+ 0.20 * sin( g_flTime * 2.05 - gustPhase * 1.4 - treePhase * 0.7 );
				float crossWave = 0.22 * sin( g_flTime * 0.85 + treePhase * 1.1 - gustPhase * 0.6 );

				float primaryAmp = 0.55 * windStrength * bendWeight;
				float2 offsetXY = (windDir * primaryWave + windPerp * crossWave) * primaryAmp;
				float offsetZ = 0.0;

				// High-frequency branch/leaf flutter only within 130m where leaf motion is visible.
				if ( distM < 130.0 )
				{
					float flutterFade = 1.0 - smoothstep( 90.0, 130.0, distM );
					float radialM = length( v.vPositionOs.xy ) * (instScale / 39.3701);
					float flutterPhase = dot( o.vPositionWs * 0.045, float3( 1.0, 1.37, 0.83 ) ) + treePhase;
					float flutterWeight = saturate( heightM ) * saturate( radialM * 0.45 ) * flutterFade;
					float flutterAmp = 1.1 * windStrength * flutterWeight;
					float flutterLat = sin( g_flTime * 3.7 + flutterPhase ) * 0.65
						+ sin( g_flTime * 6.3 - flutterPhase * 1.3 ) * 0.35;
					float flutterUp = sin( g_flTime * 4.5 + flutterPhase * 1.15 ) * 0.45;

					offsetXY += (windPerp * flutterLat + windDir * (flutterLat * 0.35)) * flutterAmp;
					offsetZ = flutterUp * flutterAmp;
				}

				o.vPositionWs.xy += offsetXY;
				o.vPositionWs.z += offsetZ;
				o.vPositionPs = Position3WsToPs( o.vPositionWs );
			}
		}
		return FinalizeVertex( o );
	}
}
PS
{
	StaticCombo( S_TRANSLUCENT, F_TRANSLUCENT, Sys( ALL ) );
	#if S_TRANSLUCENT
		RenderState( DepthWriteEnable, false );
	#endif
	#include "common/pixel.hlsl"
	#include "rv_lod_pixel.hlsl"
	#include "rv_lighting.hlsl"
	#include "rv_normal.hlsl"
	SamplerState SurfaceSampler < Filter( ANISO ); AddressU( WRAP ); AddressV( WRAP ); >;
	RenderState( CullMode, F_LEAVES ? NONE : DEFAULT );
	// The prepass owns depth. Testing early without this would let a cut-away card write over what is behind it.
	#if !S_MODE_DEPTH && !S_TRANSLUCENT
		RenderState( DepthFunc, EQUAL );
		RenderState( DepthWriteEnable, false );
	#endif
	RenderState( AlphaToCoverageEnable, (F_THROUGH_TREE || F_SOFT_LEAVES) && F_LEAVES && !F_TRANSLUCENT );
	#include "rv_cutout.hlsl"
	CreateInputTexture2D( Base, Srgb, 8, "", "", "Tree", Default4( 1, 1, 1, 1 ) );
	Texture2D g_tBarkOrLeaf < Channel( RGBA, Box( Base ), Srgb ); OutputFormat( RGBA8888 ); SrgbRead( true ); >;
	CreateInputTexture2D( Macro, Srgb, 8, "", "", "Tree", Default4( 1, 1, 1, 1 ) );
	Texture2D g_tMacro < Channel( RGBA, Box( Macro ), Srgb ); OutputFormat( RGBA8888 ); SrgbRead( true ); >;
	float4 g_vMacroU < Default4( 1, 0, 0, 1 ); >;
	float3 g_vMacroV < Default3( 0, 1, 0 ); >;
	float3 g_vDiffuse < Default3( 1, 1, 1 ); >;
	float3 g_vAmbient < Default3( 1, 1, 1 ); >;
	float3 g_vCrownTransmission < Default3( 0, 0, 0 ); >;
	float2 g_vCrownDensity < Default2( 1, 1 ); >;
	float3 g_vForcedDiffuse < Default3( 0, 0, 0 ); >;
	float g_flTreeRoughness < Default( 0.95 ); >;
	StaticCombo( S_LEAVES, F_LEAVES, Sys( ALL ) );
	StaticCombo( S_SOFT_LEAVES, F_SOFT_LEAVES, Sys( ALL ) );
	StaticCombo( S_TREE_LIGHTMAP, F_TREE_LIGHTMAP, Sys( ALL ) );
	StaticCombo( S_TREE_NORMAL, F_TREE_NORMAL, Sys( ALL ) );
	CreateInputTexture2D( TreeNormal, Linear, 8, "", "", "Tree", Default4( 0.5, 0.5, 1, 1 ) );
	Texture2D g_tTreeNormal < Channel( RGBA, Box( TreeNormal ), Linear ); OutputFormat( RGBA8888 ); SrgbRead( false ); >;
	float4 g_vNormalU < Default4( 1, 0, 0, 0 ); >;
	float3 g_vNormalV < Default3( 0, 1, 0 ); >;
	float g_flPackedNormal < Default( 0 ); >;
	float3 g_vEmissive < Default3( 0, 0, 0 ); >;
	float g_flTwoSided < Default( 0 ); >;
	// The prepass has already resolved the cutout, so the colour pass only shades the leaf that won each sample.
	#if !S_MODE_DEPTH && !S_TRANSLUCENT
		[earlydepthstencil]
	#endif
	float4 MainPs( PixelInput i ) : SV_Target0
	{
		float4 baseColor = g_tBarkOrLeaf.Sample( SurfaceSampler, i.vTextureCoords.xy );
		float coverage = 1;
	#if S_TRANSLUCENT
		coverage = baseColor.a;
		clip( coverage - 0.5 / 255.0 );
	#elif S_LEAVES && S_THROUGH_TREE
		coverage = RvEdgeCoverage( baseColor.a, 0.16 );
	#elif S_LEAVES && S_SOFT_LEAVES
		coverage = RvEdgeCoverage( baseColor.a, 0.4 );
	#elif S_LEAVES
		clip( baseColor.a - 0.4 );
	#endif
		Material m = Material::Init( i.vPositionWithOffsetWs, i.vPositionSs );
		m.Opacity = coverage;
		m.GeometricNormal = i.vNormalWs;
		m.Normal = normalize( i.vNormalWs );
	#if S_TREE_NORMAL
		float3 st = float3( lerp( i.vTextureCoords.xy, i.vTextureCoords.zw, g_vNormalU.w ), 1 );
		float2 normalUV = float2( dot( st, g_vNormalU.xyz ), dot( st, g_vNormalV ) );
		m.Normal = RvWorldNormal( i.vNormalWs, i.vPositionWithOffsetWs, normalUV, g_tTreeNormal.Sample( SurfaceSampler, normalUV ), g_flPackedNormal );
	#endif
	#if !S_MODE_DEPTH && !S_THROUGH_TREE
		float3 uv = float3( lerp( i.vTextureCoords.xy, i.vTextureCoords.zw, g_vMacroU.w ), 1 );
		float4 macro = g_tMacro.Sample( SurfaceSampler, float2( dot( uv, g_vMacroU.xyz ), dot( uv, g_vMacroV ) ) );
	#endif
		// The LOD dither discards single pixels, so it waits until every derivative is taken.
		RvClipLod( i.vPositionSs.xy, i.vLodInterval );
	#if S_LEAVES
		// A card seen from behind is lit as if it faced the viewer.
		if ( g_flTwoSided > 0 && dot( i.vNormalWs, g_vCameraPositionWs - m.WorldPosition ) < 0 )
		{
			m.Normal = -m.Normal;
			m.GeometricNormal = -m.GeometricNormal;
		}
		#if !S_THROUGH_TREE
			m.Normal = normalize( lerp( m.Normal, normalize( i.vCrownNormalWs.xyz ), 0.40 ) );
		#endif
	#endif
		m.Roughness = g_flTreeRoughness;
	#if S_MODE_DEPTH
		float4 depthNormals = DepthNormals::Output( m.Normal, m.Roughness, coverage );
	#if (S_THROUGH_TREE || S_SOFT_LEAVES) && S_LEAVES && !S_TRANSLUCENT
		// Custom alpha-to-coverage reads sample coverage from target alpha in both passes.
		depthNormals.a = coverage;
	#endif
		return depthNormals;
	#elif S_THROUGH_TREE
		float3 p = i.vCrownWs;
		float along = dot( p, -g_DirectionalLightDirection.xyz );
		float ray = sqrt( saturate( 1 - dot( p, p ) ) + along * along ) - along;
		float direct = pow( g_vCrownDensity.x, max( 0, ray * 0.5 ) );
		float ambient = pow( g_vCrownDensity.y, saturate( 1 - length( p ) ) );
		m.Albedo = baseColor.rgb;
		m.Emission = m.Albedo * (g_vEmissive + (g_DirectionalLightEnabled ? g_vForcedDiffuse * direct * g_DirectionalLightColor.rgb : 0));
		return ShadeRvSurface( m, g_vDiffuse * direct, g_vAmbient * ambient, 1, false );
	#else
		float crownAmbient = S_LEAVES ? lerp( 0.72, 1.0, i.vCrownNormalWs.w ) : 1.0;
		float treeDistM = length( g_vCameraPositionWs - m.WorldPosition ) * 0.0254;
		float farBlend = smoothstep( 220.0, 750.0, treeDistM );
		crownAmbient = lerp( crownAmbient, 1.0, farBlend * 0.45 );
		m.Albedo = baseColor.rgb * macro.rgb;
		m.Emission = m.Albedo * g_vEmissive;
	#if S_TREE_LIGHTMAP
		float treeLuma = dot( m.Albedo, float3( 0.2126, 0.7152, 0.0722 ) );
		m.Albedo = lerp( m.Albedo, treeLuma.xxx, farBlend * 0.18 );
		return ShadeRvSurface( m, g_vDiffuse * macro.a, g_vAmbient * (macro.a * crownAmbient), 1, !S_LEAVES );
	#else
		// The advanced tree's neutral macro colour is sRGB middle grey.
		m.Albedo /= 0.214041;
		float treeLuma = dot( m.Albedo, float3( 0.2126, 0.7152, 0.0722 ) );
		m.Albedo = lerp( m.Albedo, treeLuma.xxx, farBlend * 0.18 );
		if ( g_DirectionalLightEnabled && g_vCrownTransmission.z > 0 )
		{
			float backLight = saturate( dot( m.Normal, g_DirectionalLightDirection.xyz ) );
			float transmission = saturate( backLight * g_vCrownTransmission.x + g_vCrownTransmission.y );
			float visibility = g_DirectionalLightCascadeCount > 0
				? DirectionalLightShadow::GetVisibilityWithOffset( m.WorldPositionWithOffset, m.GeometricNormal, m.ScreenPosition ) : 1;
			m.Emission += m.Albedo * g_vAmbient * g_DirectionalLightColor.rgb * (transmission * visibility * g_vCrownTransmission.z);
		}
		return ShadeRvSurface( m, g_vDiffuse, g_vAmbient * (macro.a * crownAmbient), 1, !S_LEAVES );
	#endif
	#endif
	}
}
