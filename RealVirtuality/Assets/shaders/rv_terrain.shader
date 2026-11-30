HEADER
{
 Description = "Real Virtuality terrain";
}
FEATURES
{
#include "vr_common_features.fxc"
}
MODES
{
 Forward();
 Depth( S_MODE_DEPTH );
}
COMMON
{
	#define CUSTOM_MATERIAL_INPUTS
	#include "common/shared.hlsl"
	#include "terrain/TerrainCommon.hlsl"
}
struct VertexInput
{
	float3 PositionAndLod : POSITION < Semantic( PosXyz ); >;
	uint InstanceID : SV_InstanceID < Semantic( InstanceTransformUv ); >;
};
struct PixelInput
{
	float3 LocalPosition : TEXCOORD0;
	float3 WorldPosition : TEXCOORD1;
	#if PROGRAM == VFX_PROGRAM_VS
		float4 PixelPosition : SV_Position;
		float ClipDistance : SV_ClipDistance0;
	#else
		float4 ScreenPosition : SV_Position;
	#endif
};
VS
{
	#include "terrain/TerrainClipmap.hlsl"
	PixelInput MainVs( VertexInput i )
	{
		PixelInput o;
		TerrainMeshlet block = g_TerrainMeshlets[i.InstanceID];
		float pitch = Terrain::Get().UnitsPerTexel;
		float step = exp2( (float)block.Level );
		float2 center = round( g_vClipCameraLocal / (2 * pitch * step) ) * (2 * step);
		// s&box terrain blocks span four cells. A quarter turn preserves the block bounds
		// and winding while splitting each quad along the heightfield collider's diagonal.
		float2 vertex = float2( 4 - i.PositionAndLod.y, i.PositionAndLod.x );
		float2 grid = center + (block.BlockOffset + vertex) * step;
		float width = TextureDimensions2D( Terrain::GetHeightMap(), 0 ).x;
		float2 xy = (grid + 0.5) * pitch;
		float2 heightUV = (grid + 0.5) / width;
		float height = Terrain::GetHeightMap().SampleLevel( g_sBilinearClamp, heightUV, 0 ).r;
		float2 delta = abs( xy - g_vClipCameraLocal ) / (pitch * step);
		float morph = smoothstep( g_flClipMorphStartCells, g_flClipMorphEndCells, max( delta.x, delta.y ) );
		if ( morph > 0 )
		{
			// The snapped centre is even in level cells. Odd vertices bisect
			// a coarse edge, including the collider's falling diagonal.
			int2 odd = (int2)(block.BlockOffset + vertex) & 1;
			if ( any( odd ) )
			{
				float2 offset = float2( odd ) * float2( step, -step ) / width;
				float a = Terrain::GetHeightMap().SampleLevel( g_sBilinearClamp, heightUV - offset, 0 ).r;
				float b = Terrain::GetHeightMap().SampleLevel( g_sBilinearClamp, heightUV + offset, 0 ).r;
				height = lerp( height, (a + b) * 0.5, morph );
			}
		}
		o.LocalPosition = float3( xy, height * Terrain::Get().HeightScale );
		float2 uv = Terrain::LocalToUV( o.LocalPosition.xy );
		o.ClipDistance = min( min( uv.x, uv.y ), min( 1 - uv.x, 1 - uv.y ) ) - 0.5 / width;
		o.WorldPosition = mul( Terrain::Get().Transform, float4( o.LocalPosition, 1 ) ).xyz;
		o.PixelPosition = Position3WsToPs( o.WorldPosition );
		return o;
	}
}
PS
{
	#include "common/pixel.hlsl"
	#include "common/material.hlsl"
	#include "common/shadingmodel.hlsl"
	#include "rv_lighting.hlsl"

	CreateInputTexture2D( Satellite, Srgb, 8, "", "", "Terrain", Default4( 1, 1, 1, 1 ) );
	CreateInputTexture2D( Ground, Srgb, 8, "", "", "Terrain", Default4( 1, 1, 1, 1 ) );
	CreateInputTexture2D( Mask, Linear, 8, "", "", "Terrain", Default4( 0, 0, 0, 1 ) );
	CreateInputTexture2D( Palette, Linear, 8, "", "", "Terrain", Default4( 0, 0, 0, 1 ) );
	Texture2DArray g_tSatellite < Channel( RGBA, Box( Satellite ), Srgb ); SrgbRead( true ); OutputFormat( DXT1 ); >;
	CreateInputTexture2D( SatelliteNormal, Linear, 8, "", "", "Terrain", Default4( 0.5, 0.5, 1, 1 ) );
	Texture2DArray g_tSatelliteNormal < Channel( RGBA, Box( SatelliteNormal ), Linear ); SrgbRead( false ); OutputFormat( DXT5 ); >;
	Texture2DArray g_tGround < Channel( RGBA, Box( Ground ), Srgb ); SrgbRead( true ); OutputFormat( DXT1 ); >;
	CreateInputTexture2D( GroundNormal, Linear, 8, "", "", "Terrain", Default4( 0.5, 0.5, 1, 1 ) );
	Texture2DArray g_tGroundNormal0 < Channel( RGBA, Box( GroundNormal ), Linear ); SrgbRead( false ); OutputFormat( DXT5 ); >;
	Texture2DArray g_tGroundNormal1 < Channel( RGBA, Box( GroundNormal ), Linear ); SrgbRead( false ); OutputFormat( DXT5 ); >;
	Texture2DArray g_tGroundNormal2 < Channel( RGBA, Box( GroundNormal ), Linear ); SrgbRead( false ); OutputFormat( DXT5 ); >;
	Texture2DArray g_tGroundLarge < Channel( RGBA, Box( Ground ), Srgb ); SrgbRead( true ); OutputFormat( DXT1 ); >;
	Texture2D g_tMask < Channel( RGBA, Box( Mask ), Linear ); SrgbRead( false ); OutputFormat( DXT5 ); >;
	CreateInputTexture2D( MaskPage, Linear, 8, "", "", "Terrain", Default4( 0, 0, 0, 0 ) );
	Texture2D g_tMaskPage < Channel( RGBA, Box( MaskPage ), Linear ); OutputFormat( RGBA8888 ); SrgbRead( false ); >;
	float g_flMaskStride < Default( 0 ); >;
	Texture2D g_tPalette < Channel( RGBA, Box( Palette ), Linear ); SrgbRead( false ); OutputFormat( RGBA8888 ); >;
	CreateInputTexture2D( Cells, Linear, 8, "", "", "Terrain", Default4( 0, 0, 0, 1 ) );
	Texture2D g_tCells < Channel( RGBA, Box( Cells ), Linear ); SrgbRead( false ); OutputFormat( RGBA8888 ); >;
	CreateInputTexture2D( Projection, Linear, 32, "", "", "Terrain", Default4( 1, 1, 0, 0 ) );
	Texture2D g_tProjection < Channel( RGBA, Box( Projection ), Linear ); SrgbRead( false ); OutputFormat( RGBA32323232F ); >;
	CreateInputTexture2D( RoadCells, Linear, 32, "", "", "Terrain", Default4( 0, 0, 0, 0 ) );
	Texture2D g_tRoadCells < Channel( RG, Box( RoadCells ), Linear ); OutputFormat( RG3232F ); SrgbRead( false ); >;
	CreateInputTexture2D( RoadTriangles, Linear, 32, "", "", "Terrain", Default4( 0, 0, 0, 0 ) );
	Texture2D g_tRoadTriangles < Channel( RGBA, Box( RoadTriangles ), Linear ); OutputFormat( RGBA32323232F ); SrgbRead( false ); >;
	CreateInputTexture2D( RoadColor, Srgb, 8, "", "", "Terrain", Default4( 0, 0, 0, 0 ) );
	Texture2DArray g_tRoadColor < Channel( RGBA, Box( RoadColor ), Srgb ); OutputFormat( RGBA8888 ); SrgbRead( true ); >;

	CreateInputTexture2D( RoadBC3, Srgb, 8, "", "", "Terrain", Default4( 0, 0, 0, 0 ) );
	Texture2DArray g_tRoadBC3 < Channel( RGBA, Box( RoadBC3 ), Srgb ); OutputFormat( DXT5 ); SrgbRead( true ); >;
	// Per road texture: green scales its material's specular strength, blue its specular power.
	CreateInputTexture2D( RoadSpecular, Linear, 8, "", "", "Terrain", Default4( 1, 1, 1, 1 ) );
	Texture2DArray g_tRoadSpecular < Channel( RGBA, Box( RoadSpecular ), Linear ); OutputFormat( DXT1 ); SrgbRead( false ); >;

	float g_flRoadBlockSide < Default( 0 ); >;
	// Road lookup cells per terrain cell, along each side.
	float g_flRoadGridScale < Default( 1 ); >;
	float2 RoadCell( uint2 cell )
	{
		if ( g_flRoadBlockSide <= 0 ) return g_tRoadCells.Load( int3( cell, 0 ) ).rg;
		uint header = (cell.y >> 2) * (uint)g_flRoadBlockSide + (cell.x >> 2);
		uint offset = (uint)g_tRoadCells.Load( int3( header % 1024, header / 1024, 0 ) ).r;
		[branch] if ( offset == 0 ) return float2( 0, 0 );
		uint addr = offset + (cell.y & 3) * 4 + (cell.x & 3);
		return g_tRoadCells.Load( int3( addr % 1024, addr / 1024, 0 ) ).rg;
	}

	float3 g_vWorldGrid < Default3( 1, 1, 1 ); >;
	SamplerState g_sGround < Filter( ANISO ); AddressU( WRAP ); AddressV( WRAP ); >;
	CreateInputTexture2D( MidDetail, Linear, 8, "", "", "Terrain", Default4( 0.5, 0.5, 0.5, 1 ) );
	Texture2D g_tMidDetail < Channel( RGB, Box( MidDetail ), Linear ); OutputFormat( DXT1 ); SrgbRead( false ); >;
	SamplerState g_sTile < Filter( ANISO ); AddressU( CLAMP ); AddressV( CLAMP ); >;

	CreateInputTexture2D( GroundSlice, Linear, 32, "", "", "Terrain", Default4( 0, 0, 0, 0 ) );
	Texture2D g_tGroundSlice < Channel( RGBA, Box( GroundSlice ), Linear ); SrgbRead( false ); OutputFormat( RGBA32323232F ); >;

	// Alpha selects which of the last three layers receives the blue weight.
	// Decode before filtering to avoid creating a third class between two texels.
	void AddMask( int2 pixel, uint2 size, int2 origin, float weight, inout float4 base, inout float2 extra )
	{
		float4 code = g_tMask.Load( int3( origin + clamp( pixel, 0, (int2)size - 1 ), 0 ) );
		float4 mix = float4( saturate( 1 - dot( code.rgb, 1.0.xxx ) ), code.rgb );
		mix *= weight / max( dot( mix, 1.0.xxxx ), 0.001 );
		base.xyz += mix.xyz;
		if ( code.a < 0.25 ) extra.y += mix.w;
		else if ( code.a < 0.75 ) extra.x += mix.w;
		else base.w += mix.w;
	}

	float4 SampleGroundNormal( uint index, float3 uv, float2 dx, float2 dy )
	{
		if ( index < 2048 ) return g_tGroundNormal0.SampleGrad( g_sGround, uv, dx, dy );
		if ( index < 4096 ) return g_tGroundNormal1.SampleGrad( g_sGround, uv, dx, dy );
		return g_tGroundNormal2.SampleGrad( g_sGround, uv, dx, dy );
	}

	void AddGround( uint layer, float weight, int palette, int slot, float2 parallax, float2 uv, float2 dx, float2 dy, inout float3 detail, inout float3 meanDetail, inout float2 normalXY )
	{
		[branch] if ( weight <= 0.001 ) return;
		float page = g_tProjection.Load( int3( palette, 13 + slot / 4, 0 ) )[slot % 4];
		[branch] if ( page != 0 )
		{
			float4 basis = g_tProjection.Load( int3( palette, 7 + slot, 0 ) );
			uint index = (uint)abs( page ) - 1;
			float3 normalUV = float3( uv * basis.xy + basis.zw, index % 2048 );
			float2 nx = dx * basis.xy, ny = dy * basis.xy;
			float4 packed = SampleGroundNormal( index, normalUV, nx, ny );
			// Altis NOPX stores authoring alpha (height) in BC3 red.
			[branch] if ( page < 0 && any( parallax != 0 ) )
			{
				float2 offset = parallax * (packed.r - 0.5) / max( abs( basis.x ), 0.0001 );
				uv += offset;
				normalUV.xy += offset * basis.xy;
				packed = SampleGroundNormal( index, normalUV, nx, ny );
			}
			float2 xy = float2( page < 0 ? 1 - packed.a : packed.r, packed.g ) * 2 - 1;
			normalXY += weight * xy * sign( basis.xy );
		}
	#if !S_MODE_DEPTH
		float4 transform = g_tProjection.Load( int3( palette, 1 + slot, 0 ) );
		uv = uv * transform.xy + transform.zw;
		dx *= transform.xy;
		dy *= transform.xy;
		float4 pageInfo = g_tGroundSlice.Load( int3( layer, 0, 0 ) );
		float slice = pageInfo.x;
		meanDetail += weight * pageInfo.yzw;
		float3 color;
		if ( slice < 0 )
			color = g_tGroundLarge.SampleGrad( g_sGround, float3( uv, -1 - slice ), dx, dy ).rgb;
		else
			color = g_tGround.SampleGrad( g_sGround, float3( uv, slice ), dx, dy ).rgb;
		detail += weight * color;
	#endif
	}
	float2 g_vGroundBlendLimits < Default2( 0, 0 ); >;
	float g_flParallaxScale < Default( 0 ); >;
	float g_flMidNeutral < Default( 0.5 ); >;
	float g_flSatelliteTint < Default( 0 ); >;
	// The distances in metres over which the ground textures give way to the satellite image.
	float2 g_vDetailRange < Default2( 40, 160 ); >;
	float g_flHasSatelliteNormal < Default( 0 ); >;
	float2 g_vSatNormalBlend < Default2( 10, 100 ); >;
	float g_flSatNormalInvertedRed < Default( 0 ); >;
	// How strongly bare ground reflects. Below one, roads carry their own strength beside their roughness.
	float g_flGroundSpecular < Default( 1 ); >;
	// The depth prepass owns terrain depth; reject occluded terrain before sampling layers.
	#if !S_MODE_DEPTH
		RenderState( DepthFunc, EQUAL );
		RenderState( DepthWriteEnable, false );
		[earlydepthstencil]
	#endif
	float4 MainPs( PixelInput i ) : SV_Target0
	{
		float2 uv = Terrain::LocalToUV( i.LocalPosition.xy );
		Material p = Material::Init();
		p.Roughness = 0.95;
		float specular = g_flGroundSpecular;
		Terrain::ApplyGeometricNormals( p, uv );
		p.WorldPosition = i.WorldPosition;
		p.WorldPositionWithOffset = i.WorldPosition - g_vHighPrecisionLightingOffsetWs.xyz;
		p.ScreenPosition = i.ScreenPosition;
		float3 geometricNormal = p.Normal;
		// WRP coordinates are east/north, in metres, with samples at cell origins.
		float2 metres = float2( 1 - uv.y, uv.x ) * g_vWorldGrid.x - g_vWorldGrid.y * 0.5;
		float2 gridUV = metres * g_vWorldGrid.z / g_vWorldGrid.x;
		int2 cell = clamp( (int2)floor( gridUV ), 0, (int)g_vWorldGrid.z - 1 );
		uint4 id = round( g_tCells.Load( int3( cell, 0 ) ) * 255 );
		uint2 sub = (uint2)(frac( gridUV ) * 4);
		uint quadrant = (sub.y >> 1) * 2 + (sub.x >> 1);
		bool hasRoad = (id.w & (16u << quadrant)) == 0;
		float2 dx = ddx( metres ), dy = ddy( metres );
		float3 toEye = g_vCameraPositionWs - i.WorldPosition;
	#if S_MODE_DEPTH
		// Beyond the detail blend the only remaining normal/roughness override is a road or satellite normal.
		if ( !hasRoad && g_flHasSatelliteNormal <= 0 && dot( toEye, toEye ) >= (g_vDetailRange.y / 0.0254) * (g_vDetailRange.y / 0.0254) )
			return DepthNormals::Output( geometricNormal, p.Roughness, p.Opacity );
	#endif
		int palette = id.x + 256 * id.y;
		float4 projection = g_tProjection.Load( int3( palette, 0, 0 ) );
		float2 tileUV = metres * projection.xy + projection.zw;
		float distanceMetres = length( toEye ) * 0.0254;
		float nearWeight = 1 - smoothstep( g_vDetailRange.x, g_vDetailRange.y, distanceMetres );
		float satNormalWeight = g_flHasSatelliteNormal > 0.5 ? smoothstep( g_vSatNormalBlend.x, g_vSatNormalBlend.y, distanceMetres ) : 0;
		int slice = (int)(id.z + 256 * (id.w & 15)) - 1;
		int maskSlice = -1;
		bool needPalette = nearWeight > 0;
	#if !S_MODE_DEPTH
		needPalette = needPalette || slice < 0;
	#else
		needPalette = needPalette || (satNormalWeight > 0 && slice < 0);
	#endif
		[branch] if ( needPalette )
		{
			uint4 pages = round( g_tPalette.Load( int3( palette, 2, 0 ) ) * 255 );
			slice = pages.x + pages.y * 256;
			maskSlice = pages.z + pages.w * 256 - 1;
		}
		float2 midScale = float2( 1, -1 ) * g_vWorldGrid.z / g_vWorldGrid.x;
		float midLuma = 0.5;
	#if !S_MODE_DEPTH
		p.Albedo = g_tSatellite.SampleGrad( g_sTile, float3( tileUV, slice ), dx * projection.xy, dy * projection.xy ).rgb;

		// Keep the satellite colour at long range while restoring the authored mid-range variation.
		float3 mid = g_tMidDetail.SampleGrad( g_sGround, metres * midScale, dx * midScale, dy * midScale ).rgb;
		midLuma = dot( mid, float3( 0.2126, 0.7152, 0.0722 ) );
		// The MCO modulates colour around half intensity in RV texture space.
		// Its authored olive tint is part of the landscape, including at small mips.
		p.Albedo *= pow( mid / g_flMidNeutral, 2.2 );
	#endif
		uint3 maskPage = 0;
		if ( nearWeight > 0 && maskSlice >= 0 )
		{
			maskPage = round( 255 * g_tMaskPage.Load( int3( maskSlice, 0, 0 ) ).rgb );
			if ( maskPage.z == 0 ) nearWeight = 0; // Satellite until this page arrives.
		}
		// U runs east (-Y) and V runs south (-X) over the heightfield.
		float3 tangent = normalize( cross( float3( 1, 0, 0 ), geometricNormal ) );
		float3 bitangent = cross( tangent, geometricNormal );
		[branch] if ( nearWeight > 0 )
		{
			uint4 first = round( g_tPalette.Load( int3( palette, 0, 0 ) ) * 255 );
			uint4 extra = round( g_tPalette.Load( int3( palette, 1, 0 ) ) * 255 );
			float4 weights = float4( 1, 0, 0, 0 );
			float2 additional = 0;
			[branch] if ( maskSlice >= 0 )
			{
				uint2 size = 1u << maskPage.z;
				int2 origin = (int2)maskPage.xy * (int)g_flMaskStride;
				float2 texel = tileUV * size - 0.5;
				int2 p0 = (int2)floor( texel );
				float2 f = frac( texel );
				weights = 0;
				AddMask( p0, size, origin, (1-f.x)*(1-f.y), weights, additional );
				AddMask( p0 + int2( 1, 0 ), size, origin, f.x*(1-f.y), weights, additional );
				AddMask( p0 + int2( 0, 1 ), size, origin, (1-f.x)*f.y, weights, additional );
				AddMask( p0 + 1, size, origin, f.x*f.y, weights, additional );
			}
			float2 tiling = midScale;
			float3 detail = 0, meanDetail = 0;
			float2 normalXY = 0;
			float2 parallax = 0;
			if ( g_flParallaxScale > 0 && distanceMetres < 16 )
			{
				float2 view = float2( dot( toEye, tangent ), dot( toEye, bitangent ) );
				float incidence = max( dot( toEye, geometricNormal ), max( length( toEye ) * 0.25, 0.001 ) );
				parallax = view / incidence * (g_flParallaxScale * (1 - smoothstep( 8, 16, distanceMetres )));
			}
			AddGround( first.x, weights.x, palette, 0, parallax, metres*tiling, dx*tiling, dy*tiling, detail, meanDetail, normalXY );
			AddGround( first.y, weights.y, palette, 1, parallax, metres*tiling, dx*tiling, dy*tiling, detail, meanDetail, normalXY );
			AddGround( first.z, weights.z, palette, 2, parallax, metres*tiling, dx*tiling, dy*tiling, detail, meanDetail, normalXY );
			AddGround( first.w, weights.w, palette, 3, parallax, metres*tiling, dx*tiling, dy*tiling, detail, meanDetail, normalXY );
			AddGround( extra.x, additional.x, palette, 4, parallax, metres*tiling, dx*tiling, dy*tiling, detail, meanDetail, normalXY );
			AddGround( extra.y, additional.y, palette, 5, parallax, metres*tiling, dx*tiling, dy*tiling, detail, meanDetail, normalXY );
			normalXY *= nearWeight;
			p.Normal = normalize( tangent * normalXY.x + bitangent * normalXY.y +
				geometricNormal * sqrt( saturate( 1 - dot( normalXY, normalXY ) ) ) );
		#if !S_MODE_DEPTH
			// Carry the local field hue into the close-up soil while preserving detail contrast.
			float3 luma = float3( 0.2126, 0.7152, 0.0722 );
			float3 groundTint = p.Albedo * (dot( detail, luma ) / max( dot( p.Albedo, luma ), 0.001 ));
			if ( g_vGroundBlendLimits.x > 0 )
			{
				// Correct the average layer colour while retaining each texel variation.
				float meanLuma = max( dot( meanDetail, luma ), 0.001 );
				float satLuma = max( dot( p.Albedo, luma ), 0.001 );
				float brightness = clamp( satLuma / meanLuma, g_vGroundBlendLimits.x, 1 + g_vGroundBlendLimits.y );
				float3 fieldMean = p.Albedo * (meanLuma * brightness / satLuma);
				detail *= fieldMean / max( meanDetail, 0.001.xxx );
			}
			else detail = lerp( detail, groundTint, g_flSatelliteTint );
		#endif
			p.Albedo = lerp( p.Albedo, detail, nearWeight );
		}
		[branch] if ( satNormalWeight > 0 )
		{
			float4 satPacked = g_tSatelliteNormal.SampleGrad( g_sTile, float3( tileUV, slice ), dx * projection.xy, dy * projection.xy );
			float2 satXY = float2( g_flSatNormalInvertedRed > 0.5 ? 1 - satPacked.a : satPacked.r, satPacked.g ) * 2 - 1;
			satXY *= float2( sign( projection.x ), -sign( projection.y ) );
			float3 satNormal = normalize( tangent * satXY.x + bitangent * satXY.y +
				geometricNormal * sqrt( saturate( 1 - dot( satXY, satXY ) ) ) );
			p.Normal = normalize( lerp( p.Normal, satNormal, satNormalWeight ) );
		}
	#if !S_MODE_DEPTH
		if ( nearWeight < 0.99 )
		{
			float midBlend = (1.0 - nearWeight) * (1.0 - smoothstep( 120.0, 420.0, distanceMetres )) * 0.22;
			if ( midBlend > 0.001 )
			{
				float2 midSlope = float2( clamp( ddx( midLuma ), -0.25, 0.25 ), clamp( ddy( midLuma ), -0.25, 0.25 ) ) * midBlend;
				p.Normal = normalize( p.Normal + tangent * midSlope.x + bitangent * midSlope.y );
			}
		}
	#endif

		[branch] if ( hasRoad )
		{
			// The lookup grid can be finer than the terrain's cells, with its own quarters.
			float2 roadGrid = gridUV * g_flRoadGridScale;
			int2 roadCell = clamp( (int2)floor( roadGrid ), 0, (int)(g_vWorldGrid.z * g_flRoadGridScale) - 1 );
			uint2 roadSub = (uint2)(frac( roadGrid ) * 4);
			float2 record = RoadCell( (uint2)roadCell );
			uint2 range = (uint2)abs( record );
			if ( record.y < 0 )
			{
				uint bit = 1u << (roadSub.y * 4 + roadSub.x);
				range.y = (range.y & bit) != 0 ? range.y >> 16 : 0;
			}
		#if S_MODE_DEPTH
			// With no blended detail or satellite normal, these roads change only the forward-pass colour.
			if ( record.x < 0 && nearWeight == 0 && satNormalWeight <= 0 ) range.y = 0;
		#endif
			// A record read before its texture has arrived must not turn into an endless loop.
			uint tableWidth, tableHeight;
			g_tRoadTriangles.GetDimensions( tableWidth, tableHeight );
			if ( range.y > 2048 || range.x + 4 * range.y > tableWidth * tableHeight ) range.y = 0;
			for ( uint k = 0; k < range.y; k++ )
			{
				uint addr = range.x + 4 * k;
				int3 pos = int3( addr % 1024, addr / 1024, 0 );
				float4 a = g_tRoadTriangles.Load( pos );
				float4 inv = g_tRoadTriangles.Load( pos + int3( 1, 0, 0 ) );
				float2 diff = metres - a.xy;
				float2 bary = float2( dot( diff, inv.xy ), dot( diff, inv.zw ) );
				if ( min( bary.x, bary.y ) < 0 || bary.x + bary.y > 1 ) continue;
				float4 basis = g_tRoadTriangles.Load( pos + int3( 2, 0, 0 ) );
				float2 roadUV = a.zw + bary.x * basis.xy + bary.y * basis.zw;
				float4 roadSurface = g_tRoadTriangles.Load( pos + int3( 3, 0, 0 ) );
				float sliceId = roadSurface.x;
				float2 roadDx = dot( dx, inv.xy ) * basis.xy + dot( dx, inv.zw ) * basis.zw;
				float2 roadDy = dot( dy, inv.xy ) * basis.xy + dot( dy, inv.zw ) * basis.zw;
				float4 paint = sliceId < 0
					? g_tRoadBC3.SampleGrad( g_sGround, float3( roadUV, -1 - sliceId ), roadDx, roadDy )
					: g_tRoadColor.SampleGrad( g_sGround, float3( roadUV, sliceId ), roadDx, roadDy );
				float roadAlpha = smoothstep( 0.04, 0.92, paint.a );
				p.Albedo = lerp( p.Albedo, paint.rgb, roadAlpha );
				p.Normal = normalize( lerp( p.Normal, geometricNormal, roadAlpha ) );
				[branch] if ( roadSurface.w > 0 )
				{
					// The material's power and strength, each scaled by the road's specular map.
					float3 map = g_tRoadSpecular.SampleGrad( g_sGround, float3( roadUV, roadSurface.w - 1 ), roadDx, roadDy ).rgb;
					float gloss = pow( 2 / (max( roadSurface.y * map.b, 1 ) + 2), 0.25 );
					// Reflections are drawn from roughness alone, so a weak highlight has to read as a rough one.
					// The game lights a road with the sun only. Kept this rough, it never mirrors the sky.
					float rough = max( 1 - saturate( roadSurface.z * map.g ) * (1 - gloss), 0.58 );
					// The game's highlight isn't energy conserving. Match its peak: a tight one stays faint.
					float strength = saturate( roadSurface.z * map.g * 314 * rough * rough * rough * rough );
					p.Roughness = lerp( p.Roughness, rough, roadAlpha );
					specular = lerp( specular, strength, roadAlpha );
				}
				else
				{
					p.Roughness = lerp( p.Roughness, roadSurface.y, roadAlpha );
					specular = lerp( specular, roadSurface.z, roadAlpha );
				}
			}
		}
	#if S_MODE_DEPTH
		return DepthNormals::Output( p.Normal, p.Roughness, p.Opacity );
	#else
		if ( g_flGroundSpecular < 1 )
			return ShadeRvSurface( p, 1.0.xxx, 1.0.xxx, specular.xxx );
		return ShadingModelStandard::Shade( p );
	#endif
	}
}


