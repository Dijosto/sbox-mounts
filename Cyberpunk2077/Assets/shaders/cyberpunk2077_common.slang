// What the city's surfaces share: their lighting (the engine's, with sun shadows past the shadow maps), fog, meshes
// blending into the terrain they meet, overlays pulled towards the camera and the sRGB switches. Imported by each surface;
// it reads the view only through the surface API, so every pass (the GPU-driven ones too) compiles it the same way.
import sbox.surface.v1;

// Whether it's dark enough for lights to be on, a scene-wide attribute: 0 by day (the default), 1 at night
[Attribute( "Cp2077Night" )] float Cp2077Night = 0;

float3 Cp2077Linearize( float3 color, float srgb )
{
	return srgb > 0.5 ? SrgbGammaToLinear( color ) : color;
}

/// Decals, stickers and lenses lie exactly on the surface they cover. Drawn as they are, which of the two wins the depth
/// test changes with the angle, and from frame to frame as the view jitters, so they flicker. Overlays are pulled
/// towards the camera by this share of their distance: along the view ray, so they cover the same pixels.
void Cp2077PullTowardsCamera( inout WorldVertexInput v, float pull )
{
	if ( pull > 0 )
		v.Position = v.Camera + ( v.Position - v.Camera ) / ( 1.0 + pull );
}

//
// Sun shadows past the shadow maps. The cascades end a few hundred metres out, and everything further (the skyline,
// the hills, the Badlands) would be lit as if nothing stood between it and the sun. Out there a ray towards the sun is
// marched through the screen's depth: anything on screen in front of the ray shades the pixel. What's off screen or
// hidden behind something nearer casts nothing. DistantSunShadows.cs sets where the shadow maps end.
//
[Attribute( "Cp2077SunShadowDistance" )] float Cp2077SunShadowDistance = 0;

static const int Cp2077SunSteps = 40;

// How far towards the sun a ray looks for something in its way, in inches: the shadow of a 500 m tower at the sun's
// height reaches about this far
static const float Cp2077SunReach = 60000;

/// 1 lit, 0 shadowed. Steps grow with the square of their count, fine near the pixel and coarse far out, jittered per
/// pixel so their bands dissolve into the temporal anti-aliasing.
float Cp2077SunTrace<V, L : ISurfaceLighting>( SurfaceInput<V> i, L lighting, float3 toSun )
{
	// Lifted off its own surface by a sliver of its distance, which depth's precision out there needs
	float3 origin = i.Position + toSun * i.ViewDistance * 0.003;
	float jitter = frac( 52.9829189 * frac( dot( i.ScreenPosition.xy, float2( 0.06711056, 0.00583715 ) ) ) );

	[loop]
	for ( int step = 0; step < Cp2077SunSteps; step++ )
	{
		float along = ( step + jitter ) / Cp2077SunSteps;
		float3 p = origin + toSun * ( Cp2077SunReach * along * along );

		float4 clip = lighting.ProjectPosition( p );
		if ( clip.w <= 0 )
			return 1;

		float2 uv = clip.xy / clip.w * float2( 0.5, -0.5 ) + 0.5;
		if ( any( uv <= 0 ) || any( uv >= 1 ) )
			return 1;

		float3 scene = lighting.ScenePosition( uv * i.ViewportSize + i.ViewportOffset );
		if ( !all( isfinite( scene ) ) )
			continue;

		float rayDepth = dot( p - i.Camera, i.CameraDirection );
		float sceneDepth = dot( scene - i.Camera, i.CameraDirection );

		// Depth is one layer: what's drawn is taken as solid a little way back (a building's width far off), so a ray
		// passing well behind it isn't taken for blocked
		float thickness = clamp( sceneDepth * 0.03, 200, 4000 );
		float behind = rayDepth - sceneDepth;
		if ( behind > rayDepth * 0.002 + 8 && behind < thickness )
		{
			float2 border = smoothstep( 0, 0.05, min( uv, 1 - uv ) );
			return 1 - border.x * border.y;
		}
	}

	return 1;
}

/// The share of the sun's light the pixel gets past the shadow maps: all of it inside them, where the engine's shadows
/// hold, fading over to the trace across their last stretch. Translucent surfaces aren't in the depth buffer and would
/// shade themselves.
float Cp2077SunVisibility<V, L : ISurfaceLighting>( SurfaceInput<V> i, L lighting, float3 normal, bool translucent )
{
	if ( translucent || Cp2077SunShadowDistance <= 0 || i.Skybox || i.Orthographic || dot( i.SunColor, i.SunColor ) <= 0 )
		return 1;

	float coverage = smoothstep( Cp2077SunShadowDistance * 0.85, Cp2077SunShadowDistance, i.ViewDistance );
	float3 toSun = -normalize( i.SunDirection );
	if ( coverage <= 0 || dot( normal, toSun ) <= 0 )
		return 1;

	return lerp( 1, Cp2077SunTrace( i, lighting, toSun ), coverage );
}

float3 Cp2077Fog<L : ISurfaceLighting>( L lighting, SurfaceOutput o, float3 color )
{
	if ( o.Fog && lighting.FogEnabled() )
		color = lighting.Fog( color );
	return lighting.VolumetricFog( color );
}

/// The engine's lighting of an output, its direct light dimmed by the distant sun shadow, as the standard shading model
/// sums it (decals applied first, fog after when asked). Direct light out there is all but the sun's, so the whole term
/// is scaled rather than the sun's alone.
float4 Cp2077Shade<V, L : ISurfaceLighting>( SurfaceInput<V> i, L lighting, inout SurfaceOutput o, bool translucent, bool fog = true )
{
	o = lighting.ApplyDecals( o );
	SurfaceLight light = lighting.LightMaterial( o );
	float sun = Cp2077SunVisibility( i, lighting, o.Normal, translucent );
	light.Diffuse *= sun;
	light.Specular *= sun;

	float3 color = light.Color( o );
	if ( fog )
		color = Cp2077Fog( lighting, o, color );
	return float4( color, o.Opacity );
}

//
// Meshes blending into the terrain where they meet it: a rock's foot, a wall's base, a pipe half sunk in the sand take
// on the ground's colour, normal and roughness for a little way up, so they sit in it rather than cut through it with a
// hard line. The ground is a capture from straight above the camera (GroundCapture.cs) of the terrain's albedo and
// depth. Only objects that set Cp2077GroundBlend blend, which the streamed city does for everything but the terrain.
//
[Attribute( "Cp2077GroundColor" )] Texture2D Cp2077GroundColor;
[Attribute( "Cp2077GroundDepth" )] Texture2D Cp2077GroundDepth;
[Sampler( Filter.Bilinear, Address.Clamp )] SamplerState Cp2077GroundSampler;

// The capture camera's position (w: 1 once there's a capture), its right and up axes (w: the captured square's side),
// its forward axis (w: how far up a mesh the ground fades into it), and its near and far planes and texel size
[Attribute( "Cp2077GroundOrigin" )] float4 Cp2077GroundOrigin = float4( 0, 0, 0, 0 );
[Attribute( "Cp2077GroundRight" )] float4 Cp2077GroundRight = float4( 0, 0, 0, 1 );
[Attribute( "Cp2077GroundUp" )] float4 Cp2077GroundUp = float4( 0, 0, 0, 1 );
[Attribute( "Cp2077GroundForward" )] float4 Cp2077GroundForward = float4( 0, 0, -1, 1 );
[Attribute( "Cp2077GroundDepthRange" )] float4 Cp2077GroundDepthRange = float4( 1, 2, 0, 0 );
[Attribute( "Cp2077GroundBlend" )] float Cp2077GroundBlend = 0;

struct Cp2077Ground
{
	// Where in the capture a world position falls
	static float2 Uv( float3 offset )
	{
		return float2( 0.5 + dot( offset, Cp2077GroundRight.xyz ) / Cp2077GroundRight.w, 0.5 - dot( offset, Cp2077GroundUp.xyz ) / Cp2077GroundUp.w );
	}

	// How far the ground is from the capture camera, along its forward axis. The projection is orthographic and depth
	// reversed: 1 at the near plane, 0 at the far, where nothing was drawn.
	static float Distance( float2 uv, out bool found )
	{
		float depth = Cp2077GroundDepth.SampleLevel( Cp2077GroundSampler, uv, 0 ).r;
		found = depth > 0.0;
		return lerp( Cp2077GroundDepthRange.y, Cp2077GroundDepthRange.x, depth );
	}

	static float Noise( float2 p )
	{
		float2 i = floor( p );
		float2 f = frac( p );
		f = f * f * ( 3.0 - 2.0 * f );
		float a = frac( sin( dot( i, float2( 127.1, 311.7 ) ) ) * 43758.5453 );
		float b = frac( sin( dot( i + float2( 1, 0 ), float2( 127.1, 311.7 ) ) ) * 43758.5453 );
		float c = frac( sin( dot( i + float2( 0, 1 ), float2( 127.1, 311.7 ) ) ) * 43758.5453 );
		float d = frac( sin( dot( i + float2( 1, 1 ), float2( 127.1, 311.7 ) ) ) * 43758.5453 );
		return lerp( lerp( a, b, f.x ), lerp( c, d, f.x ), f.y );
	}

	// The ground's normal, from the slope of its depth across neighbouring texels
	static float3 Normal( float2 uv )
	{
		float texel = Cp2077GroundDepthRange.z;
		bool found;
		float left = Distance( uv - float2( texel, 0 ), found );
		float right = Distance( uv + float2( texel, 0 ), found );
		float top = Distance( uv - float2( 0, texel ), found );
		float bottom = Distance( uv + float2( 0, texel ), found );

		float span = 2.0 * texel;
		float3 alongU = Cp2077GroundRight.xyz * ( span * Cp2077GroundRight.w ) + Cp2077GroundForward.xyz * ( right - left );
		float3 alongV = -Cp2077GroundUp.xyz * ( span * Cp2077GroundUp.w ) + Cp2077GroundForward.xyz * ( bottom - top );
		float3 normal = normalize( cross( alongU, alongV ) );
		return dot( normal, Cp2077GroundForward.xyz ) > 0.0 ? -normal : normal;
	}

	// Fade the output into the ground where the surface comes within the blend height of it. Flat, upward-facing
	// surfaces are left alone: a road or a floor lies on the ground all over, and would take its colour everywhere.
	static void Blend( float3 positionWs, float3 geometricNormalWs, inout SurfaceOutput o )
	{
		if ( Cp2077GroundBlend < 0.5 || Cp2077GroundOrigin.w < 0.5 )
			return;

		float3 offset = positionWs - Cp2077GroundOrigin.xyz;
		float2 uv = Uv( offset );
		if ( any( uv <= 0.0 ) || any( uv >= 1.0 ) )
			return;

		bool found;
		float ground = Distance( uv, found );
		if ( !found )
			return;

		// Positive above the ground. A little way below it fades out again: cellars and tunnels under the terrain keep
		// their own look.
		float above = ground - dot( offset, Cp2077GroundForward.xyz );
		float height = Cp2077GroundForward.w * lerp( 0.5, 1.5, Noise( positionWs.xy / 24.0 ) );
		float weight = ( 1.0 - smoothstep( 0.0, height, above ) ) * saturate( 1.0 + above / ( 2.0 * height ) );

		float2 edge = min( uv, 1.0 - uv );
		weight *= saturate( min( edge.x, edge.y ) * 10.0 );
		weight *= 1.0 - smoothstep( 0.75, 0.95, normalize( geometricNormalWs ).z );
		if ( weight <= 0.001 )
			return;

		float3 color = Cp2077GroundColor.SampleLevel( Cp2077GroundSampler, uv, 0 ).rgb;
		o.Albedo = lerp( o.Albedo, color, weight );
		o.Normal = normalize( lerp( o.Normal, Normal( uv ), weight ) );
		o.Roughness = lerp( o.Roughness, 0.9, weight );
		o.Metalness = lerp( o.Metalness, 0.0, weight );
	}
}
