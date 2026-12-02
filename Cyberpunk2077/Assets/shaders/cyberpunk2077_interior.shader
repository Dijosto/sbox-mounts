
HEADER
{
	Description = "Cyberpunk 2077 windows onto parallax rooms";
}

FEATURES
{
	#include "common/features.hlsl"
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

	// The rooms are laid out in the mesh's own space, as the game lays them: where the surface is there (xyz, in
	// inches), where the camera is, and the mesh's tangent with its sign. Each placement of a mesh also gets two
	// random numbers (in 1023rds, so they survive interpolation), or every copy of a building would hold the same
	// rooms with the same lights on.
	float4 vRoomPositionOs : TEXCOORD8;
	float4 vRoomCameraOs : TEXCOORD9;
	float4 vRoomTangentOs : TEXCOORD10;
};

VS
{
	#include "common/vertex.hlsl"

	float PlacementRandom( float3 origin, float salt )
	{
		float random = frac( sin( dot( floor( origin ), float3( 12.9898, 78.233, 37.719 ) ) + salt ) * 43758.5453 );
		return floor( random * 1023.0 ) / 1023.0;
	}

	PixelInput MainVs( VertexInput v )
	{
		PixelInput i = ProcessVertex( v );

		float3 normalOs;
		float4 tangentOs;
		VS_DecodeObjectSpaceNormalAndTangent( v, normalOs, tangentOs );

		// The camera in the mesh's space, measured along each of the placement's axes: they stay at right angles
		// however it's scaled
		float3x4 objectToWorld = GetTransformMatrix( v.nInstanceTransformID, v.nBoneIndex.x );
		float3 origin = float3( objectToWorld[0][3], objectToWorld[1][3], objectToWorld[2][3] );
		float3x3 axes = transpose( (float3x3)objectToWorld );
		float3 toCamera = g_vCameraPositionWs.xyz - origin;
		float3 cameraOs = float3( dot( axes[0], toCamera ), dot( axes[1], toCamera ), dot( axes[2], toCamera ) )
			/ max( float3( dot( axes[0], axes[0] ), dot( axes[1], axes[1] ), dot( axes[2], axes[2] ) ), 1e-8 );

		i.vRoomPositionOs = float4( v.vPositionOs.xyz, PlacementRandom( origin, 0.0 ) );
		i.vRoomCameraOs = float4( cameraOs, PlacementRandom( origin, 17.0 ) );
		i.vRoomTangentOs = tangentOs;

		return FinalizeVertex( i );
	}
}

PS
{
	// The game's window_parallax_interior: each window looks into a box of a room that isn't there, textured with a
	// picture of a room taken from in front of it. A ray from the eye through the pane is followed to where it meets
	// the box, and that point is looked up in the picture by the perspective the picture was taken with. Rooms tile
	// the facade; each picks one of the pictures in its atlas, may have something standing in it and a blind drawn
	// some way down, and at night is lit or not. Textures are uploaded raw, see cyberpunk2077.shader.
	CreateInputTexture2D( TextureRooms, Linear, 8, "None", "_color", ",0/,0/0", Default4( 0, 0, 0, 0 ) );
	CreateInputTexture2D( TextureFurniture, Linear, 8, "None", "_color", ",0/,0/0", Default4( 0, 0, 0, 0 ) );
	CreateInputTexture2D( TextureCurtains, Linear, 8, "None", "_color", ",0/,0/0", Default4( 0, 0, 0, 0 ) );
	CreateInputTexture2D( TextureGlass, Linear, 8, "None", "_color", ",0/,0/0", Default4( 0, 0, 0, 0 ) );
	CreateInputTexture2D( TextureDistricts, Linear, 8, "None", "_color", ",0/,0/0", Default4( 1, 1, 1, 1 ) );

	// Rooms: the atlas of pictures. RGB is a room in its own light, A how brightly its lamps light each part of it.
	Texture2D g_tRooms < Channel( RGBA, Box( TextureRooms ), Linear ); OutputFormat( BC7 ); SrgbRead( false ); >;
	// Furniture: things standing in the room, on a plane part way in, cut out by alpha. Laid out like the rooms.
	Texture2D g_tFurniture < Channel( RGBA, Box( TextureFurniture ), Linear ); OutputFormat( BC7 ); SrgbRead( false ); >;
	// Curtains: blinds just behind the pane, by alpha. Laid out like the rooms.
	Texture2D g_tCurtains < Channel( RGBA, Box( TextureCurtains ), Linear ); OutputFormat( BC7 ); SrgbRead( false ); >;
	// Glass: grime on the pane, by alpha, once across each room.
	Texture2D g_tGlass < Channel( RGBA, Box( TextureGlass ), Linear ); OutputFormat( BC7 ); SrgbRead( false ); >;
	// Districts: a map of the city, north up, tinting every window of a district.
	Texture2D g_tDistricts < Channel( RGBA, Box( TextureDistricts ), Linear ); OutputFormat( BC7 ); SrgbRead( false ); >;

	#include "common/pixel.hlsl"
	#include "cyberpunk2077_sun.hlsl"

	SamplerState g_sAtlas < Filter( ANISOTROPIC ); AddressU( CLAMP ); AddressV( CLAMP ); MaxAniso( 8 ); >;
	SamplerState g_sPane < Filter( ANISOTROPIC ); AddressU( WRAP ); AddressV( WRAP ); MaxAniso( 8 ); >;
	SamplerState g_sMap < Filter( BILINEAR ); AddressU( CLAMP ); AddressV( CLAMP ); >;

	// A room's width, height and depth in meters
	float3 g_vRoomSize < Default3( 6, 4, 4 ); >;
	// Where the rooms start, in rooms across and up, then how far each floor's rooms vary in width (meters) and in
	// where they start (rooms)
	float4 g_vRoomLayout < Default4( 0, 0, 0, 0 ); >;
	// The atlas: columns and rows of pictures, then the perspective each was taken with: how deep its room is against
	// the camera's distance, and the size its back wall has in it
	float4 g_vRoomAtlas < Default4( 1, 1, 1, 0.5 ); >;
	// The furniture's plane: how near it is (the same measure as the curtains'), and whether there is any
	float2 g_vFurniture < Default2( 1, 0 ); >;
	// The curtains' plane: how near it is, how far down a blind comes at most (0 to 1), how much that varies from
	// room to room, and how much of a room's light it stops
	float4 g_vCurtains < Default4( 4, 0.4, 0.5, 0.9 ); >;
	// Which of the rooms, furniture, curtains and glass colours are sRGB-encoded, and then the districts map
	float4 g_vRoomSrgb < Default4( 1, 1, 1, 1 ); >;
	float g_flDistrictsSrgb < Default( 1 ); >;
	// Whether there are curtains, glass and a districts map
	float3 g_vRoomHas < Default3( 0, 0, 0 ); >;
	// At night: the colour and strength of the rooms' light, the share of rooms left dark and how far their light's
	// colour temperature varies
	float3 g_vRoomEmission < Default3( 0, 0, 0 ); >;
	float2 g_vRoomLights < Default2( 0.2, 0 ); >;

	// Whether it's dark enough for lights to be on, a scene-wide attribute: 0 by day (the default), 1 at night
	float g_flCp2077Night < Attribute( "Cp2077Night" ); Default( 0 ); >;

	// A room by day glows with its picture: the sun never reaches it, and drawn as a lit surface it would come out as
	// bright as the street. Its lamps (the picture's alpha, in its top eighth) glow far brighter than the rest.
	static const float RoomByDay = 0.08;
	static const float LampsByDay = 1.5;
	// What the glass reflects head-on and, at most, seen along it. Office glass is tinted: it reflects far more than
	// clear glass head-on, and swallows some of what it reflects even at a grazing angle.
	static const float GlassReflectance = 0.12;
	static const float GlassGrazing = 0.6;
	static const float InchesToMeters = 0.0254;

	float3 Linearize( float3 color, float srgb )
	{
		return srgb > 0.5 ? SrgbGammaToLinear( color ) : color;
	}

	float RoomRandom( float2 seed )
	{
		return frac( sin( dot( seed, float2( 12.9898, 78.233 ) ) ) * 43758.5453 );
	}

	float2 RoomRandom2( float2 seed )
	{
		return frac( sin( float2( dot( seed, float2( 127.1, 311.7 ) ), dot( seed, float2( 269.5, 183.3 ) ) ) ) * 43758.5453 );
	}

	// How far a ray from a point on the room's opening (xy -1 to 1, z -1) travels to each pair of the walls of a box
	// reaching from -1 to 1: across, up and down, and to the back. Rays never run exactly along a wall.
	float3 RoomTravel( float3 from, float3 ray )
	{
		ray = float3( abs( ray.x ) < 1e-6 ? 1e-6 : ray.x, abs( ray.y ) < 1e-6 ? 1e-6 : ray.y, max( ray.z, 1e-6 ) );
		float3 inverse = 1.0 / ray;
		return abs( inverse ) - from * inverse;
	}

	// A picture of a room is taken from in front of it, so a point further in is drawn smaller. How far in a point at
	// a depth (0 at the opening, 1 at the back) looks in the picture, for the perspective it was taken with.
	float PictureDepth( float depth, float perspective )
	{
		return ( 1.0 - 1.0 / ( saturate( depth ) / perspective + 1.0 ) ) * ( perspective + 1.0 );
	}

	// A picture of the atlas, looked up by where a ray ends in its room: x across and y up, -1 to 1. The pictures
	// are stored floor first, as the engine reads them. Neighbouring rooms hold different pictures, so the mip comes
	// from how the pane itself crosses the screen, and the lookup keeps off the picture's edges.
	float4 RoomPicture( Texture2D atlas, float2 at, float2 picture, float4 gradients )
	{
		float2 uv = clamp( at * 0.5 + 0.5, 0.004, 0.996 );
		return atlas.SampleGrad( g_sAtlas, ( uv + picture ) / g_vRoomAtlas.xy, gradients.xy, gradients.zw );
	}

	float4 MainPs( PixelInput i ) : SV_Target0
	{
		// The pane's own plane, from its position's derivatives: proxies' vertex normals are smoothed across corners.
		// The tangent runs along the facade, and the rooms stand upright on a wall whichever way the mesh's UVs run.
		float3 positionOs = i.vRoomPositionOs.xyz;
		float3 fromCamera = positionOs - i.vRoomCameraOs.xyz;
		float3 normal = normalize( cross( ddx( positionOs ), ddy( positionOs ) ) + 1e-12 );
		normal *= dot( normal, fromCamera ) > 0 ? -1.0 : 1.0;

		float3 tangent = i.vRoomTangentOs.xyz - normal * dot( i.vRoomTangentOs.xyz, normal );
		if ( dot( tangent, tangent ) < 1e-6 )
			tangent = cross( float3( 0, 0, 1 ), normal ) + float3( 1e-4, 1e-4, 0 );
		tangent = normalize( tangent );

		float3 up = cross( normal, tangent );
		up *= abs( up.z ) > 0.5 ? ( up.z > 0 ? 1.0 : -1.0 ) : -i.vRoomTangentOs.w;

		float2 pane = float2( dot( positionOs, tangent ), dot( positionOs, up ) ) * InchesToMeters;
		float3 view = normalize( float3( dot( fromCamera, tangent ), dot( fromCamera, up ), dot( fromCamera, normal ) ) );

		// Which room: floors are a room high, and each floor's rooms have a width and a start of their own
		float2 placement = round( float2( i.vRoomPositionOs.w, i.vRoomCameraOs.w ) * 1023.0 );
		float floorAt = pane.y / g_vRoomSize.y + g_vRoomLayout.y;
		float floorRandom = RoomRandom( float2( floor( floorAt ), placement.x ) ) * 2.0 - 1.0;
		float width = max( g_vRoomSize.x + ( floorRandom + placement.x / 1023.0 ) * g_vRoomLayout.z, 0.25 );
		float2 grid = float2( pane.x / width + g_vRoomLayout.x + ( floorRandom + placement.y / 1023.0 ) * g_vRoomLayout.w, floorAt );
		float2 room = floor( grid );
		float2 random = RoomRandom2( room + placement * 0.37 );
		float chance = RoomRandom( random * 91.7 );

		// Into the room: the box reaches from -1 to 1 each way, the ray entering at z -1
		float3 from = float3( frac( grid ) * 2.0 - 1.0, -1.0 );
		float2 across = view.xy / float2( width, g_vRoomSize.y );
		float inward = max( -view.z, 0.0 );

		float3 travel = RoomTravel( from, float3( across, inward * g_vRoomAtlas.z / g_vRoomSize.z ) );
		float3 hit = from + float3( across, inward * g_vRoomAtlas.z / g_vRoomSize.z ) * min( min( travel.x, travel.y ), travel.z );
		float depth = PictureDepth( hit.z * 0.5 + 0.5, g_vRoomAtlas.z );

		// Every picture of the atlas is used, and half the rooms are mirrored
		float2 picture = min( floor( random * g_vRoomAtlas.xy ), g_vRoomAtlas.xy - 1.0 );
		float mirror = frac( chance * 100.0 ) > 0.5 ? -1.0 : 1.0;
		float2 paneUv = pane / g_vRoomSize.xy;
		float4 gradients = float4( ddx( paneUv ), ddy( paneUv ) ) / g_vRoomAtlas.xyxy;

		float4 walls = RoomPicture( g_tRooms, float2( hit.x * mirror, hit.y ) * lerp( 1.0, g_vRoomAtlas.w, depth ), picture, gradients );
		float3 day = Linearize( walls.rgb, g_vRoomSrgb.x );
		float lamps = walls.a * walls.a * 1.5;
		float3 night = day * lamps;

		// By day only the ceiling lamps stand out, as the game has it: the picture's brightest parts near the top
		float ceiling = pow( saturate( hit.y * 4.0 - 3.0 ), 2.2 );
		float3 lampsByDay = day * pow( walls.a, 6.0 ) * 4.0 * ceiling * LampsByDay;

		// Furniture and curtains stand on planes across the room, where the ray reaches them before a side wall
		if ( g_vFurniture.y > 0.5 )
		{
			float3 ray = float3( across, inward * g_vFurniture.x );
			float3 reach = RoomTravel( from, ray );
			float2 at = from.xy + ray.xy * reach.z;
			float4 furniture = RoomPicture( g_tFurniture, float2( at.x * mirror, at.y ), picture, gradients );
			float3 color = Linearize( furniture.rgb, g_vRoomSrgb.y );
			float cover = furniture.a * step( reach.z, reach.x ) * step( reach.z, reach.y );
			day = lerp( day, color, cover );
			night = lerp( night, color * furniture.a, cover );
		}

		if ( g_vRoomHas.x > 0.5 )
		{
			float3 ray = float3( across, inward * g_vCurtains.x );
			float3 reach = RoomTravel( from, ray );
			float2 at = from.xy + ray.xy * reach.z;

			// A blind hangs from the top of the room, drawn up by a height of its own (in half rooms)
			at.y -= ( 1.0 - g_vCurtains.y ) * 2.0 + random.x * g_vCurtains.z * 3.0;
			float4 curtain = RoomPicture( g_tCurtains, at, picture, gradients );
			float cover = curtain.a * step( 0.01, at.y * 0.5 + 0.5 ) * step( reach.z, reach.x );
			day = lerp( day, Linearize( curtain.rgb, g_vRoomSrgb.z ), cover );
			night *= saturate( 1.0 - ( cover - ( 1.0 - g_vCurtains.w ) ) );
		}

		// The game draws a room darker towards its window, which hides where its walls meet the frame
		day *= depth;
		night *= depth;
		lampsByDay *= depth;

		float grime = 0.0;
		if ( g_vRoomHas.y > 0.5 )
		{
			float2 glassUv = frac( grid ) * float2( 1, -1 );
			float4 glass = g_tGlass.SampleGrad( g_sPane, glassUv, gradients.xy * g_vRoomAtlas.xy, gradients.zw * g_vRoomAtlas.xy );
			grime = glass.a;
			day = lerp( day, Linearize( glass.rgb, g_vRoomSrgb.w ), grime );
			night *= 1.0 - grime;
		}

		// The districts map covers 10.5 km of the game's world, north up; the engine's x is the game's y, its y the
		// game's -x
		float3 positionWs = i.vPositionWithOffsetWs.xyz + g_vHighPrecisionLightingOffsetWs.xyz;
		float3 district = float3( 1, 1, 1 );
		if ( g_vRoomHas.z > 0.5 )
		{
			float2 game = float2( -positionWs.y, positionWs.x ) * InchesToMeters;
			float2 districtUv = saturate( ( game + float2( 6000.0, 5000.0 ) ) / 10500.0 );
			district = Linearize( g_tDistricts.SampleLevel( g_sMap, float2( districtUv.x, 1.0 - districtUv.y ), 0 ).rgb, g_flDistrictsSrgb );
		}

		// At night a room is lit or not, at a colour temperature of its own
		float lit = step( g_vRoomLights.x, RoomRandom( random.yx + 3.1 ) );
		float temperature = ( chance - 0.5 ) * g_vRoomLights.y;
		float3 light = lit * float3( 1.0 + temperature * 0.3, 1.0, 1.0 - temperature * 0.5 );

		// The pane reflects more the more steeply it's seen, as the game has it: facing is the squared cosine of the
		// view angle (eased in over the first few meters), and the reflection takes (1 - facing)³ of the window, at
		// least a tenth. Seen along a facade the windows turn to a mirror of the sky; straight on they show their rooms.
		float meters = length( fromCamera ) * InchesToMeters;
		float facing = 1.0 + ( view.z * view.z - 1.0 ) * saturate( ( meters - 4.0 ) / 4.0 );
		float reflection = max( pow( 1.0 - facing, 3.0 ), 0.1 );

		// The glass is a tinted mirror over the room: the room shows through what it doesn't reflect
		float3 inside = lerp( day * RoomByDay + lampsByDay, night * light * g_vRoomEmission, g_flCp2077Night );

		Material m = Material::Init( i );
		float reflectance = lerp( GlassReflectance, GlassGrazing, reflection );
		m.Albedo = reflectance.xxx;
		m.Normal = normalize( i.vNormalWs );
		m.Roughness = lerp( saturate( facing * 0.2 ), 0.6, grime );
		m.Metalness = 1.0 - grime;
		m.Emission = inside * district * ( 1.0 - reflectance );
		m.Opacity = 1.0;
		m.AmbientOcclusion = 1.0;
		m.Transmission = 0.0;
		m.TextureCoords = i.vTextureCoords.xy;

		return ShadeWithDistantSun( i, m );
	}
}
