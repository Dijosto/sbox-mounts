#ifndef CYBERPUNK2077_SUN_HLSL
#define CYBERPUNK2077_SUN_HLSL

#include "common/classes/Depth.hlsl"

//
// Sun shadows past the shadow maps. The cascades end a few hundred metres out, and everything further (the skyline,
// the hills, the Badlands) would be lit as if nothing stood between it and the sun. Out there a ray towards the sun is
// traced through the screen's depth pyramid instead: a few dozen steps cross the whole screen, and anything on screen
// in front of the ray shades the pixel. What's off screen or hidden behind something nearer casts nothing.
//
#define DISTANT_SUN_MAX_STEPS 48

struct DistantSunShadow
{
	// How much of the pixel's sunlight is left to the trace: none inside the shadow maps, all of it past their edge,
	// fading in over the band where the engine fades the last cascade out
	static float Coverage( float3 positionWithOffsetWs )
	{
		if ( !g_DirectionalLightEnabled )
			return 0;

		if ( g_DirectionalLightCascadeCount == 0 )
			return 1;

		return 1 - CascadeBlendWeight( (int)g_DirectionalLightCascadeCount - 1, positionWithOffsetWs );
	}

	static float CellExit( float2 position, float2 direction, float cellSize )
	{
		float2 edge = ( floor( position / cellSize ) + ( direction > 0 ) ) * cellSize;
		float2 distance = ( edge - position ) * sign( direction ) / max( abs( direction ), 1e-20 );
		return min( direction.x == 0 ? 1e30 : distance.x, direction.y == 0 ? 1e30 : distance.y );
	}

	// 1 lit, 0 shadowed. Follows ScreenSpace::Trace, the engine's reflection trace, with a hit test for shadows: what
	// a reflection takes as a miss more than an inch or so behind a surface is a whole building to the sun
	static float Trace( float3 positionWs, float3 toSunWs )
	{
		uint width, height, levels;
		g_tDepthChain.GetDimensions( 0, width, height, levels );
		float2 screenSize = float2( width, height );

		// Lifted off its own surface by a sliver of its distance, which the coarse depth and its precision need
		float distance = length( positionWs - g_vCameraPositionWs );
		float4 clip = Position4WsToPs( float4( positionWs + toSunWs * distance * 0.003, 1 ) );
		if ( clip.w <= 0 || clip.z <= 0 || clip.z >= clip.w )
			return 1;

		float3 ndc = clip.xyz / clip.w;
		float4 clipDirection = Position4WsToPs( float4( toSunWs, 0 ) );
		float3 direction = clipDirection.xyz - ndc * clipDirection.w;
		direction.xy *= float2( 0.5, -0.5 ) * screenSize;
		float pixelSpeed = max( abs( direction.x ), abs( direction.y ) );
		if ( pixelSpeed < 1e-6 || !all( isfinite( direction ) ) )
			return 1;
		direction /= pixelSpeed;

		float3 origin = float3( ( ndc.xy * float2( 0.5, -0.5 ) + 0.5 ) * screenSize, ndc.z );
		float limit = direction.z == 0 ? 1e30 : ( ( direction.z > 0 ? 1 : 0 ) - origin.z ) / direction.z;
		float t = CellExit( origin.xy, direction.xy, 1 ) + 0.001;
		int mip = 0;

		[loop]
		for ( uint i = 0; i < DISTANT_SUN_MAX_STEPS; i++ )
		{
			float3 pos = origin + direction * t;
			if ( !all( pos.xy >= 0 ) || !all( pos.xy < screenSize ) || t >= limit )
				return 1;

			float cellSize = float( 1u << mip );
			int2 cell = int2( pos.xy / cellSize );
			if ( any( cell >= int2( uint2( width, height ) >> mip ) ) )
			{
				mip--;
				continue;
			}

			float exit = t + CellExit( pos.xy, direction.xy, cellSize );
			float end = min( exit, limit );
			float surfaceZ = Depth::Normalize( g_tDepthChain.Load( int3( cell, mip ) ).y );

			// Reverse Z: skip the cell when the whole segment passes in front of its nearest depth
			if ( surfaceZ > 0 && min( pos.z, origin.z + direction.z * end ) <= surfaceZ )
			{
				if ( mip > 0 )
				{
					mip--;
					continue;
				}

				float hitT = pos.z <= surfaceZ ? t : ( surfaceZ - origin.z ) / direction.z;
				float3 hit = origin + direction * hitT;
				float surfaceDepth = Depth::Linearize( surfaceZ, hit.xy );
				float behind = max( 0, Depth::Linearize( hit.z, hit.xy ) - surfaceDepth );

				// Depth is one layer: assume what's drawn is solid a little way back (a building's width far off), so a
				// ray passing well behind it isn't taken for blocked
				float thickness = clamp( surfaceDepth * 0.03, 200, 4000 );
				if ( hitT < exit && hitT < limit && behind < thickness )
				{
					float2 uv = hit.xy / screenSize;
					float2 border = smoothstep( 0, 0.05, min( uv, 1 - uv ) );
					return 1 - border.x * border.y;
				}
			}

			t = exit + 0.001;
			mip = min( mip + 1, int( levels ) - 1 );
		}

		return 1;
	}

	static float Visibility( Material m )
	{
		#if ( S_TRANSLUCENT == 1 )
			return 1;
		#endif

		float coverage = Coverage( m.WorldPositionWithOffset );
		float3 toSunWs = -normalize( g_DirectionalLightDirection.xyz );
		if ( coverage <= 0 || dot( m.Normal, toSunWs ) <= 0 )
			return 1;

		return lerp( 1, Trace( m.WorldPosition, toSunWs ), coverage );
	}
};

//
// ShadingModelStandard::Shade, with the direct light dimmed by the distant sun shadow before the indirect light and
// fog go on. Direct light out there is all but the sun's, so the whole term is scaled rather than the sun's alone.
// Keep in step with the engine's (common/shadingmodel.hlsl).
//
float4 ShadeWithDistantSun( PixelInput i, Material m, bool fog = true )
{
	m.WorldPositionWithOffset = i.vPositionWithOffsetWs;
	m.WorldPosition = i.vPositionWithOffsetWs + g_vHighPrecisionLightingOffsetWs.xyz;
	m.ScreenPosition = i.vPositionSs;
	m.GeometricNormal = i.vNormalWs.xyz;
#if ( S_RENDER_BACKFACES )
	m.GeometricNormal *= i.face ? 1.0f : -1.0f;
#endif

	Decals::Apply( m.WorldPosition, m );
	AdjustAlphaToCoverage( m );

	if ( DepthNormals::WantsDepthNormals() )
		return DepthNormals::Output( m.Normal, m.Roughness, m.Opacity );

	LightingTerms_t lightingTerms = InitLightingTerms();
	CombinerInput combinerInput = ShadingModelStandard::MaterialToCombinerInput( m );

	ComputeDirectLighting( lightingTerms, combinerInput );
	float sun = DistantSunShadow::Visibility( m );
	lightingTerms.vDiffuse.rgb *= sun;
	lightingTerms.vSpecular.rgb *= sun;
	CalculateIndirectLighting( lightingTerms, combinerInput );

	float4 color;
	{
		float3 vDiffuseAO = CalculateDiffuseAmbientOcclusion( combinerInput, lightingTerms );
		lightingTerms.vIndirectDiffuse.rgb *= vDiffuseAO.rgb;
		lightingTerms.vDiffuse.rgb *= lerp( float3( 1.0, 1.0, 1.0 ), vDiffuseAO.rgb, combinerInput.flAmbientOcclusionDirectDiffuse );

		float3 vSpecularAO = CalculateSpecularAmbientOcclusion( combinerInput, lightingTerms );
		lightingTerms.vIndirectSpecular.rgb *= vSpecularAO.rgb;
		lightingTerms.vSpecular.rgb *= lerp( float3( 1.0, 1.0, 1.0 ), vSpecularAO.rgb, combinerInput.flAmbientOcclusionDirectSpecular );

		float3 vDiffuse = ( ( lightingTerms.vDiffuse.rgb + lightingTerms.vIndirectDiffuse.rgb ) * combinerInput.vDiffuseColor.rgb ) + combinerInput.vEmissive.rgb;
		float3 vSpecular = lightingTerms.vSpecular.rgb + lightingTerms.vIndirectSpecular.rgb;

		color = float4( vDiffuse + vSpecular, m.Opacity );
	}

	if ( g_bWireframeMode )
		return g_vWireframeColor;

	if ( ToolsVis::WantsToolsVis() )
		return ShadingModelStandard::DoToolsVis( color, m, lightingTerms );

	if ( fog && g_bFogEnabled )
		color.rgb = Fog::Apply( m.WorldPosition, m.ScreenPosition.xy, color.rgb );

	return color;
}

#endif
