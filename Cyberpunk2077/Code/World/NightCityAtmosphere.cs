namespace Cyberpunk2077;

/// <summary>
/// Keeps sunlight, ambient light and fog consistent with the sun's elevation, the way Night City's smoggy air reads in
/// the game: neutral and clear at midday, warm and hazy near the horizon, dim and blue at night. The sky itself is the
/// procedural atmosphere, which already follows the sun; fog samples that sky for its colour. Rotate the sun to change
/// the time of day; the settings below are driven from it every frame.
/// </summary>
[Title( "Night City Atmosphere" ), Category( "Cyberpunk 2077" ), Icon( "wb_twilight" )]
public sealed class NightCityAtmosphere : Component, Component.ExecuteInEditor
{
	[Property] public DirectionalLight Sun { get; set; }
	[Property] public AmbientLight Ambient { get; set; }
	[Property] public Fog Fog { get; set; }

	/// <summary>
	/// Sunlight brightness with the sun high in the sky.
	/// </summary>
	[Property, Range( 0, 8 )]
	public float SunIntensity { get; set; } = 3;

	/// <summary>
	/// How thick the city's smog is, from clear desert air to dense haze.
	/// </summary>
	[Property, Range( 0, 1 )]
	public float Haze { get; set; } = 0.45f;

	/// <summary>
	/// Distance in meters at which fog hides about 63% of the scene, in clear air and in dense haze.
	/// </summary>
	const float ClearVisibility = 6000;
	const float HazyVisibility = 900;

	/// <summary>
	/// Meters from the camera before any fog, so the street around you stays crisp.
	/// </summary>
	const float FogStart = 40;

	static readonly Color NoonSun = new( 1f, 0.96f, 0.9f );
	static readonly Color HorizonSun = new( 1f, 0.56f, 0.3f );
	static readonly Color DayAmbient = new( 0.34f, 0.36f, 0.4f );
	static readonly Color DuskAmbient = new( 0.36f, 0.27f, 0.24f );
	static readonly Color NightAmbient = new( 0.05f, 0.06f, 0.1f );

	protected override void OnUpdate() => Apply();

	void Apply()
	{
		if ( !Sun.IsValid() ) return;

		var toSun = -Sun.WorldRotation.Forward;
		var elevation = MathF.Asin( Math.Clamp( toSun.z, -1, 1 ) ) * (180 / MathF.PI);

		// Civil twilight to full day, and the warm long light of the last few degrees above the horizon
		var daylight = SmoothStep( -6, 8, elevation );
		var lowSun = 1 - SmoothStep( 2, 30, elevation );

		var sunColor = Color.Lerp( NoonSun, HorizonSun, lowSun );
		Sun.LightColor = Scaled( sunColor, SunIntensity * daylight );

		if ( Ambient.IsValid() )
			Ambient.Color = Color.Lerp( NightAmbient, Color.Lerp( DayAmbient, DuskAmbient, lowSun ), daylight );

		if ( !Fog.IsValid() ) return;

		// Low sun lights the smog side-on, so the same air reads denser and warmer at dusk
		var visibility = MathX.Lerp( ClearVisibility, HazyVisibility, Haze ) * MathX.Lerp( 1, 0.6f, lowSun );

		Fog.FogEnabled = true;
		Fog.DistanceEnabled = true;
		Fog.Mode = Sandbox.Rendering.FogMode.Exponential;
		Fog.StartDistance = FogStart * RedSpace.MetersToInches;
		Fog.AttenuationDistance = visibility * RedSpace.MetersToInches;
		Fog.MaximumOpacity = MathX.Lerp( 0.7f, 0.95f, Haze );
		Fog.ColorSource = FogColorSource.SceneSky;
		Fog.Color = Color.Lerp( Color.White, sunColor, 0.4f * lowSun );

		// The engine's height fog depends on a surface's height alone, not how far away it is, so it would veil the
		// street at your feet as much as the skyline. Distance fog alone reads as smog.
		Fog.HeightEnabled = false;
	}

	static float SmoothStep( float from, float to, float value )
	{
		var t = Math.Clamp( (value - from) / (to - from), 0, 1 );
		return t * t * (3 - 2 * t);
	}

	static Color Scaled( Color color, float scale ) => new( color.r * scale, color.g * scale, color.b * scale, color.a );
}
