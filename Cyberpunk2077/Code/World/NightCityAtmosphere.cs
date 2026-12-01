namespace Cyberpunk2077;

/// <summary>
/// Keeps sunlight, ambient light and fog consistent with the sun's elevation, the way Night City's smoggy air reads in
/// the game: neutral and clear at midday, warm and hazy near the horizon, dim and blue at night. The sky itself is the
/// procedural atmosphere, which already follows the sun; fog samples that sky for its colour. Rotate the sun to change
/// the time of day; the settings below are driven from it every frame.
/// </summary>
/// <remarks>
/// Ambient light is image based: the sky, captured into <see cref="SkyReflection"/>, and the game's own reflection
/// probes light surfaces from the directions they face. A flat ambient colour would light every side of every building
/// the same, which is most of what makes a scene look flat; only a small share of it is kept, mostly for night.
/// </remarks>
[Title( "Night City Atmosphere" ), Category( "Cyberpunk 2077" ), Icon( "wb_twilight" )]
public sealed class NightCityAtmosphere : Component, Component.ExecuteInEditor
{
	[Property] public DirectionalLight Sun { get; set; }
	[Property] public AmbientLight Ambient { get; set; }
	[Property] public Fog Fog { get; set; }

	/// <summary>
	/// A capture of the sky alone, the fallback reflection and ambient light wherever no local probe reaches.
	/// Recaptured when the sun moves.
	/// </summary>
	[Property] public EnvmapProbe SkyReflection { get; set; }

	/// <summary>
	/// Volumetric haze around the camera, which the sun lights into shafts.
	/// </summary>
	[Property] public VolumetricFogVolume Haze { get; set; }

	/// <summary>
	/// Sunlight brightness with the sun high in the sky.
	/// </summary>
	[Property, Range( 0, 10 )]
	public float SunIntensity { get; set; } = 4.5f;

	/// <summary>
	/// How thick the city's smog is, from clear desert air to dense haze.
	/// </summary>
	[Property, Range( 0, 1 )]
	public float Smog { get; set; } = 0.6f;

	/// <summary>
	/// Distance in meters at which fog hides about 63% of the scene, in clear air and in dense smog.
	/// </summary>
	const float ClearVisibility = 4000;
	const float SmoggyVisibility = 900;

	/// <summary>
	/// Meters from the camera before any fog, so the street around you stays crisp.
	/// </summary>
	const float FogStart = 30;

	/// <summary>
	/// Volumetric haze density in dense smog; it's thin, the distance fog does the bulk of the hiding.
	/// </summary>
	const float MaxHazeStrength = 0.12f;

	/// <summary>
	/// Share of ambient light from a flat colour rather than the sky and probes, by day and at night.
	/// </summary>
	const float DayFlatAmbient = 0.1f;
	const float NightFlatAmbient = 0.5f;

	/// <summary>
	/// Degrees the sun moves before the sky is captured again.
	/// </summary>
	const float RecaptureAngle = 2;

	static readonly Color NoonSun = new( 1f, 0.95f, 0.87f );
	static readonly Color HorizonSun = new( 1f, 0.55f, 0.28f );
	static readonly Color DayAmbient = new( 0.3f, 0.33f, 0.38f );
	static readonly Color DuskAmbient = new( 0.32f, 0.24f, 0.22f );
	static readonly Color NightAmbient = new( 0.05f, 0.06f, 0.1f );

	/// <summary>
	/// Night City's smog away from the sun: a dusty, slightly cool grey.
	/// </summary>
	static readonly Color SmogColor = new( 0.82f, 0.84f, 0.86f );

	Vector3 _capturedSun;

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
		{
			// Alpha blends the flat colour with image based light from the sky and probes. The editor never captures
			// realtime probes (the engine only renders them for game scenes), so there it's the flat colour alone;
			// the image based share would read their blank cubemaps as black.
			var flat = Color.Lerp( NightAmbient, Color.Lerp( DayAmbient, DuskAmbient, lowSun ), daylight );
			var flatShare = Scene.IsEditor ? 1 : MathX.Lerp( NightFlatAmbient, DayFlatAmbient, daylight );
			Ambient.Color = flat.WithAlpha( flatShare );
		}

		RecaptureSky( toSun );
		UpdateHaze( sunColor, daylight );

		if ( !Fog.IsValid() ) return;

		// Low sun lights the smog side-on, so the same air reads denser and warmer at dusk
		var visibility = MathX.Lerp( ClearVisibility, SmoggyVisibility, Smog ) * MathX.Lerp( 1, 0.6f, lowSun );

		Fog.FogEnabled = true;
		Fog.DistanceEnabled = true;
		Fog.Mode = Sandbox.Rendering.FogMode.Exponential;
		Fog.StartDistance = FogStart * RedSpace.MetersToInches;
		Fog.AttenuationDistance = visibility * RedSpace.MetersToInches;
		Fog.MaximumOpacity = MathX.Lerp( 0.7f, 0.92f, Smog );
		Fog.ColorSource = FogColorSource.SceneSky;
		Fog.Color = SmogColor;

		// Looking towards the sun, the smog glows with its light
		Fog.DirectionalColorEnabled = true;
		Fog.ColorDirection = toSun;
		Fog.SecondaryColor = Color.Lerp( SmogColor, sunColor * 1.3f, MathX.Lerp( 0.4f, 0.8f, lowSun ) * daylight );

		// The engine's height fog depends on a surface's height alone, not how far away it is, so it would veil the
		// street at your feet as much as the skyline. Distance fog alone reads as smog.
		Fog.HeightEnabled = false;
	}

	void RecaptureSky( Vector3 toSun )
	{
		if ( !SkyReflection.IsValid() ) return;

		// Uncaptured, it would only black out the ambient light
		if ( Scene.IsEditor )
		{
			if ( SkyReflection.GameObject.Enabled ) SkyReflection.GameObject.Enabled = false;
			return;
		}

		var moved = _capturedSun == Vector3.Zero || Vector3.GetAngle( toSun, _capturedSun ) >= RecaptureAngle;
		if ( !moved && SkyReflection.GameObject.Enabled ) return;

		// Enabling a probe set to update once captures it
		_capturedSun = toSun;
		SkyReflection.GameObject.Enabled = false;
		SkyReflection.GameObject.Enabled = true;
	}

	void UpdateHaze( Color sunColor, float daylight )
	{
		if ( !Haze.IsValid() ) return;

		if ( ViewCamera is { } camera )
			Haze.WorldPosition = camera.WorldPosition;

		Haze.Strength = MaxHazeStrength * Smog * MathX.Lerp( 0.3f, 1, daylight );
		Haze.Color = Color.Lerp( SmogColor, sunColor, 0.3f );
	}

	/// <summary>
	/// The camera the haze follows: the editor's viewport while editing, the scene's main camera while playing.
	/// </summary>
	CameraComponent ViewCamera => Scene.IsEditor ? Application.Editor?.Camera : Scene.Camera;

	static float SmoothStep( float from, float to, float value )
	{
		var t = Math.Clamp( (value - from) / (to - from), 0, 1 );
		return t * t * (3 - 2 * t);
	}

	static Color Scaled( Color color, float scale ) => new( color.r * scale, color.g * scale, color.b * scale, color.a );
}
