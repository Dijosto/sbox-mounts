namespace RealVirtuality;

/// <summary>
/// Solar and lunar directions, horizon angles, and lunar phase illumination at a given latitude, date, and local solar hour.
/// Directions are unit vectors in engine space (+X north, +Y west, +Z up) pointing toward each body.
/// </summary>
internal readonly record struct CelestialState(
	Vector3 SunDirection,
	float SunElevation,
	float SunAzimuth,
	Vector3 MoonDirection,
	float MoonElevation,
	float MoonAzimuth,
	float MoonIllumination );

/// <summary>
/// Interpolated lighting, sky, cloud, star, reflection, and fog state for a specific date, time of day, and weather.
/// </summary>
internal readonly record struct EnvironmentSample(
	CelestialState Celestial,
	Rotation LightRotation,
	Color SunColor,
	Color LightColor,
	float SunIntensity,
	float SceneLightIntensity,
	Color AmbientColor,
	Color SkyLightColor,
	Vector3 WaterAmbientLight,
	Vector3 WaterSunIrradiance,
	Color SkyColor,
	Color HorizonColor,
	Color SunAroundColor,
	Color GroundColor,
	Color ReflectionTint,
	float StarVisibility,
	float CloudCoverage,
	float CloudBaseKm,
	float CloudThicknessKm,
	float FogDensity,
	float FogStartMetres,
	float FogAttenuationMetres,
	Color FogColor,
	float FogColorScale,
	float FogSkyAffect,
	bool HeightFogEnabled,
	float FogBaseMetres,
	float HeightFogGradientMetres,
	float HeightFogOpacity );

/// <summary>
/// Full lighting, sky, cloud, and fog parameters extracted from a CfgWorlds entry (Arma 3 / DayZ LightingNew
/// and SimulWeather, or Arma 2 DayLightingBrightAlmost), with pure ephemeris and weather interpolation.
/// </summary>
internal sealed class EnvironmentConfig
{
	/// <summary>
	/// Default hour when an island's config omits startTime or starts at noon without an override.
	/// </summary>
	public const float DefaultHour = 9f;

	/// <summary>
	/// Target luminance of shadow/sky fill light at bright midday.
	/// </summary>
	const float MiddayShadowLuminance = 0.22f;

	/// <summary>
	/// Geographic latitude in degrees north (positive = northern hemisphere).
	/// Note: RV configs store northern latitudes as negative numbers; this value is already negated.
	/// </summary>
	public float Latitude { get; init; } = 40f;

	/// <summary>
	/// Geographic longitude in degrees east.
	/// </summary>
	public float Longitude { get; init; } = 20f;

	/// <summary>
	/// Calendar date parsed from startDate (used for solar declination, Equation of Time, and true lunar phase).
	/// </summary>
	public int Year { get; init; } = 2035;
	public int Month { get; init; } = 6;
	public int Day { get; init; } = 21;

	/// <summary>
	/// Day of year (1..366) parsed from startDate.
	/// </summary>
	public int DayOfYear { get; init; } = 172;

	/// <summary>
	/// CfgWorlds fogBeta0Min and fogBeta0Max (extinction per metre at fog = 0 and fog = 1).
	/// </summary>
	public float FogBeta0Min { get; init; } = 0.0001f;
	public float FogBeta0Max { get; init; } = 0.05f;

	/// <summary>
	/// Starting local solar hour (0..24) parsed from startTime.
	/// </summary>
	public float StartHour { get; init; } = DefaultHour;

	/// <summary>
	/// Starting overcast (0..1) from startWeather.
	/// </summary>
	public float StartOvercast { get; init; } = 0.2f;

	/// <summary>
	/// Starting fog density (0..1) from startFog.
	/// </summary>
	public float StartFog { get; init; }

	/// <summary>
	/// Reference altitude in metres above sea level where fog equals StartFog, from startFogBase.
	/// </summary>
	public float FogBaseMetres { get; init; }

	/// <summary>
	/// Exponential altitude decay per metre from startFogDecay. Positive thins upward; negative thickens upward.
	/// </summary>
	public float FogDecay { get; init; } = 0.005f;

	/// <summary>
	/// Star brightness multiplier from starEmissivity.
	/// </summary>
	public float StarEmissivity { get; init; } = 1f;

	/// <summary>
	/// SimulWeather.DefaultKeyframe cloud base altitude in km.
	/// </summary>
	public float CloudBaseKm { get; init; } = 1.5f;

	/// <summary>
	/// SimulWeather.DefaultKeyframe cloud layer thickness in km.
	/// </summary>
	public float CloudThicknessKm { get; init; } = 1.0f;

	/// <summary>
	/// SimulWeather.DefaultKeyframe haze visibility base in km.
	/// </summary>
	public float HazeBaseKm { get; init; } = 12f;

	/// <summary>
	/// SimulWeather.DefaultKeyframe haze density.
	/// </summary>
	public float HazeDensity { get; init; } = 0.15f;

	/// <summary>
	/// SimulWeather.DefaultKeyframe maximum fade distance in km.
	/// </summary>
	public float FadeMaxDistanceKm { get; init; } = 40f;

	/// <summary>
	/// Lighting bands sorted by overcast level, each containing keyframes sorted by sunAngle.
	/// </summary>
	readonly OvercastBand[] bands = [];
	readonly bool useIslandExposure;

	readonly record struct ColorEv( Vector3 Color, float? Ev );

	readonly record struct LightingKeyframe(
		float SunAngle,
		ColorEv Diffuse,
		ColorEv Ambient,
		ColorEv Sky,
		ColorEv SkyAroundSun,
		ColorEv Sun,
		Vector3? Horizon = null,
		Vector3? ExposedAmbient = null,
		Vector3? ExposedDiffuse = null );

	readonly record struct OvercastBand( float Overcast, LightingKeyframe[] Keyframes );

	public EnvironmentConfig() { }

	EnvironmentConfig( OvercastBand[] bands, bool useIslandExposure )
	{
		this.bands = bands;
		this.useIslandExposure = useIslandExposure;
	}

	/// <summary>
	/// Builds an EnvironmentConfig from CfgWorlds for <paramref name="worldPath"/>, or returns null
	/// when no CfgWorlds entry exists for that WRP.
	/// </summary>
	public static EnvironmentConfig From( RvGameMount mount, string worldPath )
	{
		var worlds = mount?.Definitions.Worlds;
		if ( worlds is null || string.IsNullOrWhiteSpace( worldPath ) )
			return null;

		if ( worlds.Field( worldPath, "latitude" ) is null
			&& worlds.Class( worldPath, "Weather" ) is null
			&& worlds.Class( worldPath, "DayLightingBrightAlmost" ) is null )
		{
			return null;
		}

		// RV latitudes are negative in the north.
		float latitude = -worlds.Number( worldPath, "latitude", -40f );
		float longitude = worlds.Number( worldPath, "longitude", 20f );

		int year = 2035, month = 6, day = 21, dayOfYear = 172;
		if ( worlds.Field( worldPath, "startDate" ) is string date && TryParseDate( date, out int y, out int m, out int d, out int doy ) )
		{
			year = y;
			month = m;
			day = d;
			dayOfYear = doy;
		}

		float startHour = TryParseHour( worlds.Field( worldPath, "startTime" ), out float parsedHour )
			? parsedHour
			: DefaultHour;

		float startOvercast = Math.Clamp( worlds.Number( worldPath, "startWeather", 0.2f ), 0f, 1f );
		float startFog = Math.Clamp( worlds.Number( worldPath, "startFog", 0f ), 0f, 1f );
		float fogBase = worlds.Number( worldPath, "startFogBase", 0f );
		float fogDecay = worlds.Number( worldPath, "startFogDecay", 0.005f );
		float fogBeta0Min = MathF.Max( 0.00001f, worlds.Number( worldPath, "fogBeta0Min", 0.0001f ) );
		float fogBeta0Max = MathF.Max( fogBeta0Min, worlds.Number( worldPath, "fogBeta0Max", 0.05f ) );
		float starEmissivity = MathF.Max( 0f, worlds.Number( worldPath, "starEmissivity", 1f ) );

		// SimulWeather.DefaultKeyframe
		var simulKeyframe = worlds.Entries( worldPath, "SimulWeather" ).GetValueOrDefault( "DefaultKeyframe" )
			?? worlds.Class( worldPath, "SimulWeather" )?.Classes.GetValueOrDefault( "DefaultKeyframe" );

		float cloudBaseKm = MathF.Max( 0.2f, simulKeyframe?.Number( "cloudBaseKm", 1.5f ) ?? 1.5f );
		float cloudThicknessKm = MathF.Max( 0.1f, simulKeyframe?.Number( "cloudThicknessKm", 1.0f ) ?? 1.0f );
		float hazeBaseKm = MathF.Max( 0f, simulKeyframe?.Number( "hazeBaseKm", 12f ) ?? 12f );
		float hazeDensity = Math.Clamp( simulKeyframe?.Number( "hazeDensity", 0.15f ) ?? 0.15f, 0f, 2f );
		float fadeMaxDistanceKm = MathF.Max( 1f, simulKeyframe?.Number( "fadeMaxDistanceKm", 40f ) ?? 40f );

		// Prefer Weather.LightingNew when it contains non-zero light; otherwise fall back to Arma 2 DayLightingBrightAlmost.
		var lightingNew = worlds.Entries( worldPath, "Weather" ).GetValueOrDefault( "LightingNew" )
			?? worlds.Class( worldPath, "Weather" )?.Classes.GetValueOrDefault( "LightingNew" );

		var bands = ReadLightingNew( lightingNew );
		if ( !HasUsableLight( bands ) )
			bands = ReadDayLighting( worlds.Class( worldPath, "DayLightingBrightAlmost" ) );

		return new EnvironmentConfig( bands, mount is Arma3Mount )
		{
			Latitude = latitude,
			Longitude = longitude,
			Year = year,
			Month = month,
			Day = day,
			DayOfYear = dayOfYear,
			StartHour = startHour,
			StartOvercast = startOvercast,
			StartFog = startFog,
			FogBaseMetres = fogBase,
			FogDecay = fogDecay,
			FogBeta0Min = fogBeta0Min,
			FogBeta0Max = fogBeta0Max,
			StarEmissivity = starEmissivity,
			CloudBaseKm = cloudBaseKm,
			CloudThicknessKm = cloudThicknessKm,
			HazeBaseKm = hazeBaseKm,
			HazeDensity = hazeDensity,
			FadeMaxDistanceKm = fadeMaxDistanceKm
		};
	}

	/// <summary>
	/// Pure solar and lunar ephemeris at geographic latitude (degrees north), calendar date,
	/// and local solar hour (0..24). Uses Julian Day for accurate seasonal declination, Equation of Time,
	/// and real synodic moon phase. Returns directions in engine space (+X north, +Y west, +Z up).
	/// </summary>
	public static CelestialState ComputeCelestial( float latitude, int year, int month, int day, int dayOfYear, float hour )
	{
		hour = WrapHour( hour );

		// Fractional day of year & Equation of Time (in hours) for accurate sunrise/sunset timing across seasons.
		double gamma = 2.0 * Math.PI / 365.0 * (dayOfYear - 1 + (hour - 12.0) / 24.0);
		double eqTimeMinutes = 229.18 * (0.000075
			+ 0.001868 * Math.Cos( gamma ) - 0.032077 * Math.Sin( gamma )
			- 0.014615 * Math.Cos( 2.0 * gamma ) - 0.040849 * Math.Sin( 2.0 * gamma ));
		double declRad = 0.006918
			- 0.399912 * Math.Cos( gamma ) + 0.070257 * Math.Sin( gamma )
			- 0.006758 * Math.Cos( 2.0 * gamma ) + 0.000907 * Math.Sin( 2.0 * gamma )
			- 0.002697 * Math.Cos( 3.0 * gamma ) + 0.00148 * Math.Sin( 3.0 * gamma );
		double sunDeclDeg = MathX.RadianToDegree( (float)declRad );

		float trueSolarHour = WrapHour( (float)(hour + eqTimeMinutes / 60.0) );
		var (sunElev, sunAz) = ComputeBodyAngles( latitude, sunDeclDeg, trueSolarHour );
		var sunDir = HorizontalToEngine( sunElev, sunAz );

		// True synodic lunar phase from Julian Day (reference New Moon: 2000-01-06 18:14 UT = JD 2451550.1).
		const double SynodicMonth = 29.530588853;
		const double ReferenceNewMoonJd = 2451550.1;
		double jd = JulianDay( year, month, day, hour );
		double cycles = (jd - ReferenceNewMoonJd) / SynodicMonth;
		double phase = cycles - Math.Floor( cycles );
		double lunarPhaseAngle = phase * 2.0 * Math.PI;
		float moonIllumination = (float)(0.5 * (1.0 - Math.Cos( lunarPhaseAngle )));

		// Moon lags the sun by phase * 24 hours; at full moon (phase = 0.5) it transits near midnight.
		float moonHour = WrapHour( (float)(trueSolarHour - phase * 24.0) );
		double moonDeclDeg = sunDeclDeg * Math.Cos( lunarPhaseAngle ) + 5.14 * Math.Sin( 2.0 * Math.PI * ((jd - ReferenceNewMoonJd) / 27.321661) );

		var (moonElev, moonAz) = ComputeBodyAngles( latitude, moonDeclDeg, moonHour );
		var moonDir = HorizontalToEngine( moonElev, moonAz );

		return new CelestialState( sunDir, sunElev, sunAz, moonDir, moonElev, moonAz, moonIllumination );
	}

	static double JulianDay( int year, int month, int day, float hour )
	{
		int y = year, m = month;
		if ( m <= 2 )
		{
			y--;
			m += 12;
		}
		int a = y / 100;
		int b = 2 - a + a / 4;
		return Math.Floor( 365.25 * (y + 4716) ) + Math.Floor( 30.6001 * (m + 1) ) + day + hour / 24.0 + b - 1524.5;
	}

	/// <summary>
	/// Evaluates the complete sky, lighting, cloud, star, reflection, and fog state at <paramref name="hour"/> (0..24)
	/// and <paramref name="overcast"/> (0..1), with optional fog and calendar date overrides.
	/// </summary>
	public EnvironmentSample Sample( float hour, float overcast, float fogOverride = -1f, (int Year, int Month, int Day, int DayOfYear)? dateOverride = null )
	{
		hour = WrapHour( hour );
		overcast = Math.Clamp( overcast, 0f, 1f );
		float fogDensity = fogOverride >= 0f ? Math.Clamp( fogOverride, 0f, 1f ) : StartFog;

		int y = dateOverride?.Year ?? Year;
		int m = dateOverride?.Month ?? Month;
		int d = dateOverride?.Day ?? Day;
		int doy = dateOverride?.DayOfYear ?? DayOfYear;
		var celestial = ComputeCelestial( Latitude, y, m, d, doy, hour );
		float sunElev = celestial.SunElevation;

		// Separate civil/nautical/astronomical twilight curves so nights actually get dark.
		float dayFactor = SmoothStep( -6f, 8f, sunElev );
		float twilightFactor = SmoothStep( -16f, -2f, sunElev ) * (1f - dayFactor);
		float sunAboveHorizon = SmoothStep( -1.5f, 4f, sunElev );

		// Sample authored lighting tables if present; otherwise use procedural atmospheric lighting.
		Vector3 diffuseHue, ambientHue, skyHue, sunAroundHue, sunDiscHue;
		float? tableSunEv = null, tableAmbEv = null;
		Vector3? tableHorizon = null;
		Vector3? tableAmbient = null;
		Vector3? tableDiffuse = null;

		if ( bands.Length > 0 )
		{
			var sampled = SampleBands( bands, sunElev, overcast );
			diffuseHue = sampled.Diffuse.Color;
			ambientHue = sampled.Ambient.Color;
			skyHue = sampled.Sky.Color;
			sunAroundHue = sampled.SkyAroundSun.Color;
			sunDiscHue = Brightest( sampled.Sun.Color ) > 0f ? sampled.Sun.Color : diffuseHue;
			tableSunEv = sampled.Diffuse.Ev;
			tableAmbEv = sampled.Ambient.Ev;
			tableHorizon = sampled.Horizon;
			tableAmbient = sampled.ExposedAmbient;
			tableDiffuse = useIslandExposure ? sampled.ExposedDiffuse : null;
		}
		else
		{
			ProceduralLighting( sunElev, overcast, out diffuseHue, out ambientHue, out skyHue, out sunAroundHue );
			sunDiscHue = diffuseHue;
		}

		// Normalize hues safely with sensible fallbacks if a row had zeroed channels.
		var normDiffuse = Brightest( diffuseHue ) > 0.001f ? Normalize3( diffuseHue ) : new Vector3( 1f, 0.96f, 0.90f );
		var normAmbient = Brightest( ambientHue ) > 0.001f ? Normalize3( ambientHue ) : new Vector3( 0.55f, 0.68f, 0.85f );
		var normSky = Brightest( skyHue ) > 0.001f ? Normalize3( skyHue ) : new Vector3( 0.35f, 0.58f, 0.95f );
		var normSunAround = Brightest( sunAroundHue ) > 0.001f ? Normalize3( sunAroundHue ) : Vector3.Lerp( normDiffuse, normSky, 0.35f );
		var normSunDisc = Brightest( sunDiscHue ) > 0.001f ? Normalize3( sunDiscHue ) : normDiffuse;

		// Desaturate direct light slightly under heavy overcast.
		float diffuseLuma = Luminance( normDiffuse );
		normDiffuse = Vector3.Lerp( normDiffuse, new Vector3( diffuseLuma, diffuseLuma, diffuseLuma ), overcast * 0.45f );

		// Sun intensity: from LightingNew EV difference when authored, scaled by elevation and overcast.
		float baseIntensity = tableSunEv is { } sEv && tableAmbEv is { } aEv
			? Math.Clamp( 1.4f + (sEv - aEv) * 0.45f, 1.5f, 3.5f )
			: 2.6f;

		float overcastAtten = MathX.Lerp( 1f, 0.32f, overcast );
		float sunIntensity = baseIntensity * sunAboveHorizon * overcastAtten;

		// Moonlight scaled by real lunar phase illumination and elevation (new moon = dark night).
		float moonVisibility = SmoothStep( 1f, 22f, celestial.MoonElevation ) * celestial.MoonIllumination * MathX.Lerp( 1f, 0.25f, overcast );
		bool useMoonLight = sunAboveHorizon < 0.05f && moonVisibility > 0.02f;
		Rotation lightRotation;
		Color lightColor;
		float lightIntensity;

		if ( useMoonLight )
		{
			lightRotation = DirectionToLightRotation( MathF.Max( celestial.MoonElevation, 4f ), celestial.MoonAzimuth );
			lightColor = new Color( 0.58f, 0.72f, 0.96f );
			lightIntensity = 0.09f * moonVisibility;
		}
		else
		{
			// Keep directional light pitch gently above horizon during twilight to avoid grazing shadow artifacts.
			float clampedElev = MathF.Max( sunElev, 3f );
			lightRotation = DirectionToLightRotation( clampedElev, celestial.SunAzimuth );
			lightColor = new Color( normDiffuse.x, normDiffuse.y, normDiffuse.z );
			lightIntensity = sunIntensity;
			if ( tableDiffuse is { } direct )
			{
				var hue = Normalize3( direct );
				lightColor = new Color( hue.x, hue.y, hue.z );
				lightIntensity = Brightest( direct ) * SmoothStep( -1.5f, 0f, sunElev );
			}
		}

		// Sky / shadow ambient light: drops to true dark starlight floor (0.0025) on moonless nights.
		float nightAmbFloor = 0.0025f + 0.009f * moonVisibility;
		float targetAmbLuma = MathX.Lerp( nightAmbFloor, MiddayShadowLuminance, dayFactor ) + twilightFactor * 0.028f;
		targetAmbLuma *= MathX.Lerp( 1f, 0.72f, overcast );
		float ambLuma = MathF.Max( Luminance( normAmbient ), 0.001f );
		var skyLightVec = normAmbient * (targetAmbLuma / ambLuma);
		float twilight = SmoothStep( -12f, -6f, sunElev );
		var groundAmbient = useIslandExposure && tableAmbient is { } ambient
			? Vector3.Lerp( skyLightVec, ambient, twilight ) : skyLightVec;
		// Apply the same daylight gain to direct and ambient light to preserve the shadow balance.
		float sceneExposure = tableDiffuse.HasValue && !useMoonLight
			? 1f + 0.65f * Math.Clamp( celestial.SunDirection.z * 2f, 0f, 1f ) : 1f;
		// At low sun angles the coastal shadows are lit predominantly by the coloured sky.
		// Calibrated against Stratis at sunset; only apply to exposed island lighting tables.
		float lowSunFill = tableAmbient.HasValue && tableDiffuse.HasValue && !useMoonLight
			? SmoothStep( -8f, 0f, sunElev ) * (1f - SmoothStep( 1f, 18f, sunElev )) : 0f;
		if ( lowSunFill > 0f )
		{
			var ambientTint = groundAmbient / MathF.Max( Luminance( groundAmbient ), 0.001f );
			groundAmbient = Vector3.Lerp( groundAmbient, groundAmbient * ambientTint * 7f, lowSunFill );
		}
		var skyLightColor = new Color( groundAmbient.x, groundAmbient.y, groundAmbient.z ) * sceneExposure;
		// Use the exposed sky to fill the light lost as direct sun grazes the surface.
		// Below twilight, the shadow lighting already accounts for moon phase and elevation.
		float skyFill = twilight * (1f - Math.Clamp( celestial.SunDirection.z, 0f, 1f ));
		var waterAmbient = Vector3.Lerp( skyLightVec, tableAmbient * MathF.PI ?? skyLightVec, skyFill );

		// Sky dome colors (linear-friendly values for rv_sky.shader).
		// Blend smoothly into a deep midnight navy hue at night so auto-exposure doesn't lift grey into mud.
		float nightBlend = 1f - SmoothStep( -10f, 2f, sunElev );
		var nightZenithHue = new Vector3( 0.14f, 0.26f, 0.58f );
		var nightHorizonHue = new Vector3( 0.22f, 0.34f, 0.56f );

		float overcastGrey = overcast * overcast * 0.60f;
		float nightSkyFloor = 0.004f + 0.010f * moonVisibility;
		float skyBrightness = (MathX.Lerp( nightSkyFloor, 0.95f, dayFactor ) + twilightFactor * 0.055f) * MathX.Lerp( 1f, 0.62f, overcast );
		var zenithHue = Vector3.Lerp( normSky, nightZenithHue, nightBlend * 0.85f );
		var zenithVec = Vector3.Lerp( zenithHue, new Vector3( 0.38f, 0.42f, 0.48f ), overcastGrey ) * skyBrightness;

		float horizonBrightness = (MathX.Lerp( nightSkyFloor * 1.55f, 1.05f, dayFactor ) + twilightFactor * 0.09f) * MathX.Lerp( 1f, 0.72f, overcast );
		var clearHorizon = Vector3.Lerp( normSky, new Vector3( 0.85f, 0.90f, 0.96f ), 0.52f );
		float goldenHour = SmoothStep( -8f, 2f, sunElev ) * (1f - SmoothStep( 6f, 22f, sunElev ));
		var horizonHue = Vector3.Lerp( clearHorizon, normSunAround, goldenHour * 0.60f * (1f - overcast * 0.7f) );
		horizonHue = Vector3.Lerp( horizonHue, nightHorizonHue, nightBlend * 0.85f );
		horizonHue = Vector3.Lerp( horizonHue, new Vector3( 0.48f, 0.52f, 0.58f ), overcastGrey );
		var horizonVec = tableHorizon ?? horizonHue * horizonBrightness;
		var waterSunIrradiance = new Vector3( lightColor.r, lightColor.g, lightColor.b )
			* (useMoonLight ? lightIntensity : sunIntensity) * MathF.Max( 0f, -lightRotation.Forward.z );
		if ( tableDiffuse.HasValue && tableHorizon is { } haze && Brightest( haze ) > 0f && !useMoonLight )
		{
			// Approximate daylight scattered along the sky-view path using the island's fog hue.
			// Near the horizon the longer path contributes more airlight to both sky and reflections.
			var airlight = Normalize3( haze ) * (0.75f * Brightest( waterSunIrradiance ) * sunAboveHorizon);
			airlight += waterAmbient * (0.36f * lowSunFill);
			zenithVec += airlight;
			horizonVec += airlight * 2f;
		}

		var sunAroundVec = Vector3.Lerp( normSunAround, normSunDisc, 0.35f ) * MathX.Lerp( 0.0f, 1.35f, SmoothStep( -10f, 12f, sunElev ) );
		var groundVec = Vector3.Lerp( skyLightVec, horizonVec * 0.30f, 0.5f );

		var skyColor = new Color( zenithVec.x, zenithVec.y, zenithVec.z );
		var horizonColor = new Color( horizonVec.x, horizonVec.y, horizonVec.z );
		var sunAroundColor = new Color( sunAroundVec.x, sunAroundVec.y, sunAroundVec.z );
		var groundColor = new Color( groundVec.x, groundVec.y, groundVec.z );
		var sunColor = new Color( normSunDisc.x, normSunDisc.y, normSunDisc.z );

		// Dynamic tint/scale for baked landscape EnvmapProbe and RvSea reflection cubemap so nights aren't lit by midday IBL.
		float reflScale = MathX.Lerp( 0.012f + 0.035f * moonVisibility, 1.0f, dayFactor ) + twilightFactor * 0.12f;
		reflScale *= MathX.Lerp( 1f, 0.68f, overcast );
		var reflHue = Vector3.Lerp( Vector3.One, horizonHue, goldenHour * 0.45f + (1f - dayFactor) * 0.35f );
		var reflectionTint = new Color( reflHue.x * reflScale, reflHue.y * reflScale, reflHue.z * reflScale );

		// Stars appear below civil twilight (-3 deg), modulated by starEmissivity, moon wash, and clear sky.
		float nightFactor = 1f - SmoothStep( -12f, -3f, sunElev );
		float starVisibility = Math.Clamp( StarEmissivity * nightFactor * (1f - overcast * 0.92f) * (1f - moonVisibility * 0.35f), 0f, 2f );

		// 1:1 Arma fog extinction from CfgWorlds fogBeta0Min / fogBeta0Max and SimulWeather hazeBaseKm.
		float hazeBeta = HazeBaseKm > 0.1f ? 1f / (HazeBaseKm * 1000f) : FogBeta0Min;
		float clearBeta = MathF.Max( FogBeta0Min, hazeBeta * MathX.Lerp( 0.6f, 1.5f, HazeDensity ) );
		float beta0 = MathX.Lerp( clearBeta, FogBeta0Max, fogDensity * fogDensity ) * MathX.Lerp( 1f, 1.45f, overcast );
		float fogAttenMetres = Math.Clamp( 1f / MathF.Max( beta0, 0.00005f ), 80f, MathF.Max( FadeMaxDistanceKm * 500f, 12000f ) );
		float fogStartMetres = Math.Clamp( fogAttenMetres * 0.06f * (1f - fogDensity * 0.85f), 10f, 500f );

		var fogColor = new Color(
			MathX.Lerp( horizonColor.r * 0.88f, skyColor.r * 0.5f + horizonColor.r * 0.5f, 0.25f ),
			MathX.Lerp( horizonColor.g * 0.90f, skyColor.g * 0.5f + horizonColor.g * 0.5f, 0.25f ),
			MathX.Lerp( horizonColor.b * 0.94f, skyColor.b * 0.5f + horizonColor.b * 0.5f, 0.25f ) );

		float fogColorScale = 1.0f;
		float fogSkyAffect = Math.Clamp( 0.08f + fogDensity * 0.72f + overcast * 0.15f, 0.06f, 0.92f );

		// RV exponential height fog: density(h) = beta0 * exp(-fogDecay * (h - fogBase)).
		bool heightFogEnabled = fogDensity > 0.01f && MathF.Abs( FogDecay ) > 0.0001f;
		float heightGradientMetres = heightFogEnabled
			? MathF.CopySign( Math.Clamp( 1.0f / MathF.Abs( FogDecay ), 15f, 3000f ), FogDecay )
			: 500f;
		float heightFogOpacity = heightFogEnabled ? Math.Clamp( fogDensity * 0.95f, 0f, 0.95f ) : 0f;

		return new EnvironmentSample(
			Celestial: celestial,
			LightRotation: lightRotation,
			SunColor: useMoonLight ? lightColor : sunColor,
			LightColor: useMoonLight || tableDiffuse.HasValue ? lightColor : sunColor,
			SunIntensity: lightIntensity,
			SceneLightIntensity: lightIntensity * sceneExposure,
			AmbientColor: new Color( normAmbient.x, normAmbient.y, normAmbient.z ),
			SkyLightColor: skyLightColor,
			WaterAmbientLight: waterAmbient,
			// The scattering coefficients were calibrated to this sun range. Geometry and
			// specular highlights receive the island's exposed directional light separately.
			WaterSunIrradiance: waterSunIrradiance,
			SkyColor: skyColor,
			HorizonColor: horizonColor,
			SunAroundColor: sunAroundColor,
			GroundColor: groundColor,
			ReflectionTint: reflectionTint,
			StarVisibility: starVisibility,
			CloudCoverage: overcast,
			CloudBaseKm: CloudBaseKm,
			CloudThicknessKm: CloudThicknessKm,
			FogDensity: fogDensity,
			FogStartMetres: fogStartMetres,
			FogAttenuationMetres: fogAttenMetres,
			FogColor: fogColor,
			FogColorScale: fogColorScale,
			FogSkyAffect: fogSkyAffect,
			HeightFogEnabled: heightFogEnabled,
			FogBaseMetres: FogBaseMetres,
			HeightFogGradientMetres: heightGradientMetres,
			HeightFogOpacity: heightFogOpacity );
	}

	static OvercastBand[] ReadLightingNew( RvConfig table )
	{
		if ( table is not { Classes.Count: > 0 } )
			return [];

		var grouped = new Dictionary<float, List<LightingKeyframe>>();
		foreach ( var row in table.Classes.Values )
		{
			if ( row.Field( "sunAngle" ) is null )
				continue;

			float overcast = MathF.Round( RvConfig.ToNumber( row.Field( "overcast" ) ) * 1000f ) / 1000f;
			float angle = RvConfig.ToNumber( row.Field( "sunAngle" ) );

			var diffuse = ReadColorEv( row.OptionalArray( "diffuse" ) );
			var ambient = ReadColorEv( row.OptionalArray( "ambient" ) );
			var sky = ReadColorEv( row.OptionalArray( "sky" ) );
			var skyAroundSun = ReadColorEv( row.OptionalArray( "skyAroundSun" ) );
			var sun = ReadColorEv( row.OptionalArray( "sun" ) );
			var fog = ReadColorEv( row.OptionalArray( "fogColor" ) );
			float aperture = RvConfig.ToNumber( row.Field( "apertureStandard" ) );
			var horizon = ExposedLight( fog, aperture );
			var exposedAmbient = ExposedLight( ambient, aperture );
			var exposedDiffuse = ExposedLight( diffuse, aperture );

			if ( !grouped.TryGetValue( overcast, out var list ) )
				grouped[overcast] = list = [];

			list.Add( new LightingKeyframe( angle, diffuse, ambient, sky, skyAroundSun, sun, horizon, exposedAmbient, exposedDiffuse ) );
		}

		return grouped
			.OrderBy( pair => pair.Key )
			.Select( pair => new OvercastBand( pair.Key, pair.Value.OrderBy( k => k.SunAngle ).ToArray() ) )
			.Where( band => band.Keyframes.Length > 0 )
			.ToArray();
	}

	static OvercastBand[] ReadDayLighting( RvConfig table )
	{
		if ( table is null || !table.FieldNames.Any() )
			return [];

		var clear = new List<LightingKeyframe>();
		var cloudy = new List<LightingKeyframe>();

		foreach ( var fieldName in table.FieldNames )
		{
			var row = table.OptionalArray( fieldName );
			if ( row is not { Length: >= 5 } )
				continue;

			float angle = RvConfig.ToNumber( row[0] );
			var diffuse = ReadColorEv( row[1] as object[] );
			var ambient = ReadColorEv( row[2] as object[] );
			var cloudyDiffuse = ReadColorEv( row[3] as object[] );
			var cloudyAmbient = ReadColorEv( row[4] as object[] );
			var sky = row.Length > 5 ? ReadColorEv( row[5] as object[] ) : default;
			var skyAroundSun = row.Length > 6 ? ReadColorEv( row[6] as object[] ) : sky;

			clear.Add( new LightingKeyframe( angle, diffuse, ambient, sky, skyAroundSun, diffuse ) );
			cloudy.Add( new LightingKeyframe( angle, cloudyDiffuse, cloudyAmbient, sky, skyAroundSun, cloudyDiffuse ) );
		}

		if ( clear.Count == 0 )
			return [];

		return
		[
			new OvercastBand( 0f, clear.OrderBy( k => k.SunAngle ).ToArray() ),
			new OvercastBand( 1f, cloudy.OrderBy( k => k.SunAngle ).ToArray() )
		];
	}

	static bool HasUsableLight( OvercastBand[] bands )
	{
		foreach ( var band in bands )
		{
			foreach ( var k in band.Keyframes )
			{
				if ( Brightest( k.Diffuse.Color ) > 0f && Brightest( k.Ambient.Color ) > 0f )
					return true;
			}
		}

		return false;
	}

	static LightingKeyframe SampleBands( OvercastBand[] bands, float elevation, float overcast )
	{
		if ( bands.Length == 1 || overcast <= bands[0].Overcast )
			return SampleBand( bands[0].Keyframes, elevation );

		for ( int i = 1; i < bands.Length; i++ )
		{
			if ( overcast > bands[i].Overcast )
				continue;

			var a = bands[i - 1];
			var b = bands[i];
			float t = b.Overcast > a.Overcast ? (overcast - a.Overcast) / (b.Overcast - a.Overcast) : 0f;
			return LerpKeyframe( SampleBand( a.Keyframes, elevation ), SampleBand( b.Keyframes, elevation ), t );
		}

		return SampleBand( bands[^1].Keyframes, elevation );
	}

	static LightingKeyframe SampleBand( LightingKeyframe[] frames, float elevation )
	{
		if ( frames.Length == 1 || elevation <= frames[0].SunAngle )
			return frames[0];

		for ( int i = 1; i < frames.Length; i++ )
		{
			if ( elevation > frames[i].SunAngle )
				continue;

			var a = frames[i - 1];
			var b = frames[i];
			float t = b.SunAngle > a.SunAngle ? (elevation - a.SunAngle) / (b.SunAngle - a.SunAngle) : 0f;
			return LerpKeyframe( a, b, t );
		}

		return frames[^1];
	}

	static LightingKeyframe LerpKeyframe( LightingKeyframe a, LightingKeyframe b, float t ) => new(
		MathX.Lerp( a.SunAngle, b.SunAngle, t ),
		LerpColorEv( a.Diffuse, b.Diffuse, t ),
		LerpColorEv( a.Ambient, b.Ambient, t ),
		LerpColorEv( a.Sky, b.Sky, t ),
		LerpColorEv( a.SkyAroundSun, b.SkyAroundSun, t ),
		LerpColorEv( a.Sun, b.Sun, t ),
		LerpOptionalLight( a.Horizon, b.Horizon, t ),
		LerpOptionalLight( a.ExposedAmbient, b.ExposedAmbient, t ),
		LerpOptionalLight( a.ExposedDiffuse, b.ExposedDiffuse, t ) );

	static Vector3? LerpOptionalLight( Vector3? a, Vector3? b, float t ) =>
		a is { } first && b is { } second ? Vector3.Lerp( first, second, t ) : a ?? b;

	// Convert RV radiance and standard aperture together, before interpolating lighting keys.
	static Vector3? ExposedLight( ColorEv light, float aperture ) =>
		light.Ev is { } ev && aperture > 0 ? light.Color * (MathF.Pow( 2f, ev ) / (aperture * aperture) ) : null;

	static ColorEv LerpColorEv( ColorEv a, ColorEv b, float t )
	{
		var color = Vector3.Lerp( Normalize3( a.Color ), Normalize3( b.Color ), t );
		float? ev = a.Ev is { } ea && b.Ev is { } eb ? MathX.Lerp( ea, eb, t ) : a.Ev ?? b.Ev;
		return new ColorEv( color, ev );
	}

	static void ProceduralLighting( float sunElev, float overcast, out Vector3 diffuse, out Vector3 ambient, out Vector3 sky, out Vector3 sunAround )
	{
		float high = SmoothStep( 5f, 35f, sunElev );
		float horizon = SmoothStep( -6f, 6f, sunElev );

		var nightSky = new Vector3( 0.08f, 0.13f, 0.28f );
		var twilightSky = new Vector3( 0.28f, 0.36f, 0.62f );
		var daySky = new Vector3( 0.24f, 0.50f, 0.94f );

		var sunsetSun = new Vector3( 1.00f, 0.46f, 0.18f );
		var daySun = new Vector3( 1.00f, 0.95f, 0.86f );

		var nightAmb = new Vector3( 0.18f, 0.24f, 0.42f );
		var twilightAmb = new Vector3( 0.55f, 0.46f, 0.56f );
		var dayAmb = new Vector3( 0.52f, 0.68f, 0.92f );

		diffuse = Vector3.Lerp( sunsetSun, daySun, high );
		ambient = Vector3.Lerp( Vector3.Lerp( nightAmb, twilightAmb, horizon ), dayAmb, high );
		sky = Vector3.Lerp( Vector3.Lerp( nightSky, twilightSky, horizon ), daySky, high );
		sunAround = Vector3.Lerp( new Vector3( 1.00f, 0.52f, 0.24f ), new Vector3( 0.98f, 0.92f, 0.80f ), high );

		float grey = Luminance( sky );
		sky = Vector3.Lerp( sky, new Vector3( grey, grey, grey ), overcast * 0.5f );
	}

	static ColorEv ReadColorEv( object[] value )
	{
		if ( value is null )
			return default;

		float? ev = null;
		if ( value is [object[] rgb, var evObj] )
		{
			value = rgb;
			ev = RvConfig.ToNumber( evObj );
		}

		if ( value.Length < 3 )
			return new ColorEv( Vector3.Zero, ev );

		var color = new Vector3(
			RvConfig.ToNumber( value[0] ),
			RvConfig.ToNumber( value[1] ),
			RvConfig.ToNumber( value[2] ) );
		return new ColorEv( color, ev );
	}

	static (float Elevation, float Azimuth) ComputeSolarAngles( float latitude, int dayOfYear, float hour )
	{
		double declinationDeg = 23.44 * Math.Sin( 2.0 * Math.PI * (284 + dayOfYear) / 365.0 );
		return ComputeBodyAngles( latitude, declinationDeg, hour );
	}

	static (float Elevation, float Azimuth) ComputeBodyAngles( float latitudeDeg, double declinationDeg, float hour )
	{
		double decl = MathX.DegreeToRadian( (float)declinationDeg );
		double hourAngle = MathX.DegreeToRadian( 15f * (hour - 12f) );
		double lat = MathX.DegreeToRadian( latitudeDeg );

		double elevation = Math.Asin( Math.Clamp(
			Math.Sin( lat ) * Math.Sin( decl ) + Math.Cos( lat ) * Math.Cos( decl ) * Math.Cos( hourAngle ),
			-1.0, 1.0 ) );
		double azimuth = Math.Atan2(
			-Math.Sin( hourAngle ) * Math.Cos( decl ),
			Math.Cos( lat ) * Math.Sin( decl ) - Math.Sin( lat ) * Math.Cos( decl ) * Math.Cos( hourAngle ) );

		return (MathX.RadianToDegree( (float)elevation ), (MathX.RadianToDegree( (float)azimuth ) % 360f + 360f) % 360f);
	}

	/// <summary>
	/// Converts elevation and compass azimuth (clockwise from north) in degrees to a unit direction vector
	/// in engine space (+X north, +Y west, +Z up) pointing toward the celestial body.
	/// </summary>
	static Vector3 HorizontalToEngine( float elevationDeg, float azimuthDeg )
	{
		float elev = MathX.DegreeToRadian( elevationDeg );
		float az = MathX.DegreeToRadian( azimuthDeg );
		float cosElev = MathF.Cos( elev );
		return new Vector3( cosElev * MathF.Cos( az ), -cosElev * MathF.Sin( az ), MathF.Sin( elev ) ).Normal;
	}

	/// <summary>
	/// DirectionalLight rotation for light travelling away from a celestial body at (elevation, azimuth).
	/// </summary>
	static Rotation DirectionToLightRotation( float elevationDeg, float azimuthDeg ) =>
		new Angles( elevationDeg, (-(azimuthDeg + 180f) % 360f + 360f) % 360f, 0f ).ToRotation();

	/// <summary>
	/// Parses a date string as "dd/mm/yyyy" (RV config format) or "yyyy-mm-dd".
	/// </summary>
	public static bool TryParseDate( string date, out int year, out int month, out int day, out int dayOfYear )
	{
		year = month = day = dayOfYear = 0;
		if ( string.IsNullOrWhiteSpace( date ) )
			return false;

		int d, m, y;
		if ( date.Contains( '-' ) )
		{
			var parts = date.Split( '-' );
			if ( parts.Length != 3 || !int.TryParse( parts[0], out y ) || !int.TryParse( parts[1], out m ) || !int.TryParse( parts[2], out d ) )
				return false;
		}
		else
		{
			var parts = date.Split( '/' );
			if ( parts.Length != 3 || !int.TryParse( parts[0], out d ) || !int.TryParse( parts[1], out m ) || !int.TryParse( parts[2], out y ) )
				return false;
		}

		if ( y < 1 || y > 9999 || m < 1 || m > 12 || d < 1 || d > DateTime.DaysInMonth( y, m ) )
			return false;

		year = y;
		month = m;
		day = d;
		dayOfYear = new DateTime( y, m, d ).DayOfYear;
		return true;
	}

	static bool TryParseHour( object value, out float hour )
	{
		hour = DefaultHour;
		if ( value is string s )
		{
			var parts = s.Split( ':' );
			if ( parts.Length >= 2 && float.TryParse( parts[0], out float h ) && float.TryParse( parts[1], out float m ) )
			{
				hour = WrapHour( h + m / 60f );
				return true;
			}

			if ( float.TryParse( s, out float f ) )
			{
				hour = WrapHour( f );
				return true;
			}

			return false;
		}

		if ( value is float or int )
		{
			hour = WrapHour( RvConfig.ToNumber( value, DefaultHour ) );
			return true;
		}

		return false;
	}

	static float WrapHour( float hour ) => (hour % 24f + 24f) % 24f;
	static float Brightest( Vector3 v ) => MathF.Max( v.x, MathF.Max( v.y, v.z ) );
	static Vector3 Normalize3( Vector3 v ) => Brightest( v ) > 0f ? v / Brightest( v ) : v;
	static float Luminance( Vector3 v ) => v.x * 0.2126f + v.y * 0.7152f + v.z * 0.0722f;

	static float SmoothStep( float edge0, float edge1, float x )
	{
		float t = Math.Clamp( (x - edge0) / (edge1 - edge0), 0f, 1f );
		return t * t * (3f - 2f * t);
	}
}
