using Sandbox.Rendering;

namespace RealVirtuality;

/// <summary>
/// Drives dynamic time of day, solar/lunar lighting, procedural RV sky &amp; clouds (<c>rv_sky.shader</c>),
/// and RV exponential height fog from CfgWorlds lighting &amp; weather tables with runtime ConVar overrides.
/// </summary>
public sealed class RvEnvironment : Component, Component.ExecuteInEditor
{
	/// <summary>
	/// Overrides the local solar hour (0..24). Negative uses the island's configured start time (or 9:00).
	/// </summary>
	[ConVar( "rv_time", ConVarFlags.Replicated )]
	public static float TimeOverride { get; set; } = -1f;

	/// <summary>
	/// Time-of-day speed multiplier (0 = static, 1 = real time, 60 = 1 game-minute per second, 3600 = 1 hour per second).
	/// </summary>
	[ConVar( "rv_time_scale", ConVarFlags.Replicated )]
	public static float TimeScale { get; set; }

	/// <summary>
	/// Overrides cloud overcast (0..1). Negative uses the island's configured startWeather.
	/// </summary>
	[ConVar( "rv_overcast", ConVarFlags.Replicated )]
	public static float OvercastOverride { get; set; } = -1f;

	/// <summary>
	/// Overrides fog density (0..1). Negative uses the island's configured startFog.
	/// </summary>
	[ConVar( "rv_fog", ConVarFlags.Replicated )]
	public static float FogOverride { get; set; } = -1f;

	/// <summary>
	/// Overrides the calendar date ("dd/mm/yyyy" or "yyyy-mm-dd"). Empty uses the island's startDate.
	/// </summary>
	[ConVar( "rv_date", ConVarFlags.Replicated )]
	public static string DateOverride { get; set; } = "";

	[Property] public string WorldPath { get; set; }
	[Property] public string MountIdent { get; set; }
	[Property] public float Latitude { get; set; } = 40f;
	[Property] public int Year { get; set; } = 2035;
	[Property] public int Month { get; set; } = 6;
	[Property] public int Day { get; set; } = 21;
	[Property] public int DayOfYear { get; set; } = 172;
	[Property] public float StartHour { get; set; } = EnvironmentConfig.DefaultHour;
	[Property] public float StartOvercast { get; set; } = 0.2f;
	[Property] public float StartFog { get; set; }
	[Property] public float FogBaseMetres { get; set; }
	[Property] public float FogDecay { get; set; } = 0.005f;
	[Property] public float FogBeta0Min { get; set; } = 0.0001f;
	[Property] public float FogBeta0Max { get; set; } = 0.05f;
	[Property] public float HazeBaseKm { get; set; } = 12f;
	[Property] public float StarEmissivity { get; set; } = 1f;
	[Property] public DirectionalLight Sun { get; set; }
	[Property] public SkyBox2D Sky { get; set; }
	[Property] public Fog DistanceFog { get; set; }

	/// <summary>
	/// Authoritative solar hour (0..24) replicated from the host so all players and late-joiners match.
	/// </summary>
	[Sync] public float SyncedHour { get; private set; } = EnvironmentConfig.DefaultHour;

	/// <summary>
	/// Authoritative cloud drift clock (seconds) replicated from the host.
	/// </summary>
	[Sync] public float SyncedCloudTime { get; private set; }

	EnvironmentConfig resolvedConfig;
	bool triedMountLookup;
	Material skyMaterial;
	float currentHour;
	float cloudTime;

	internal float CurrentOvercast => OvercastOverride >= 0f ? Math.Clamp( OvercastOverride, 0f, 1f ) : ResolveConfig().StartOvercast;
	internal float CurrentFog => FogOverride >= 0f ? Math.Clamp( FogOverride, 0f, 1f ) : ResolveConfig().StartFog;
	internal Vector3 SunDirection { get; private set; } = Vector3.Up;
	internal float SunElevation { get; private set; } = 45f;

	/// <summary>
	/// Populates the serialized fallback properties from a resolved <see cref="EnvironmentConfig"/>.
	/// </summary>
	internal void ConfigureFrom( EnvironmentConfig config )
	{
		if ( config is null )
			return;

		Latitude = config.Latitude;
		Year = config.Year;
		Month = config.Month;
		Day = config.Day;
		DayOfYear = config.DayOfYear;
		StartHour = config.StartHour;
		StartOvercast = config.StartOvercast;
		StartFog = config.StartFog;
		FogBaseMetres = config.FogBaseMetres;
		FogDecay = config.FogDecay;
		FogBeta0Min = config.FogBeta0Min;
		FogBeta0Max = config.FogBeta0Max;
		HazeBaseKm = config.HazeBaseKm;
		StarEmissivity = config.StarEmissivity;
		resolvedConfig = config;
		triedMountLookup = true;
	}

	protected override void OnEnabled()
	{
		if ( !IsProxy )
		{
			SyncedHour = StartHour >= 0f ? StartHour : EnvironmentConfig.DefaultHour;
			SyncedCloudTime = 0f;
		}

		currentHour = SyncedHour;
		cloudTime = SyncedCloudTime;
	}

	protected override void OnStart()
	{
		// SceneLoader enables components in a temporary scene before serializing it.
		// Install the per-scene procedural sky only once the loaded scene starts ticking.
		ApplyEnvironment();
	}

	protected override void OnUpdate()
	{
		float dt = MathF.Max( Time.Delta, 0f );

		if ( !IsProxy )
		{
			SyncedCloudTime += dt;
			if ( !Scene.IsEditor && TimeOverride < 0f && TimeScale != 0f )
			{
				SyncedHour = ((SyncedHour + dt * TimeScale / 3600f) % 24f + 24f) % 24f;
			}

			currentHour = SyncedHour;
			cloudTime = SyncedCloudTime;
		}
		else
		{
			cloudTime += dt;
			if ( MathF.Abs( cloudTime - SyncedCloudTime ) > 1.5f )
				cloudTime = SyncedCloudTime;
			else
				cloudTime = MathX.Lerp( cloudTime, SyncedCloudTime, MathF.Min( dt * 2f, 1f ) );

			if ( TimeOverride < 0f && TimeScale != 0f )
				currentHour = ((currentHour + dt * TimeScale / 3600f) % 24f + 24f) % 24f;

			float diff = ((SyncedHour - currentHour + 12f) % 24f + 24f) % 24f - 12f;
			if ( MathF.Abs( diff ) > 0.05f )
				currentHour = SyncedHour;
			else
				currentHour = ((currentHour + diff * MathF.Min( dt * 4f, 1f )) % 24f + 24f) % 24f;
		}

		ApplyEnvironment();
	}

	protected override void OnDisabled()
	{
		skyMaterial = null;
	}

	EnvironmentConfig ResolveConfig()
	{
		if ( resolvedConfig is not null )
			return resolvedConfig;

		if ( !triedMountLookup && !string.IsNullOrWhiteSpace( MountIdent ) && !string.IsNullOrWhiteSpace( WorldPath ) )
		{
			triedMountLookup = true;
			if ( Sandbox.Mounting.Directory.Get( MountIdent ) is RvGameMount mount )
			{
				resolvedConfig = EnvironmentConfig.From( mount, WorldPath );
				if ( resolvedConfig is not null )
					return resolvedConfig;
			}
		}

		// Graceful fallback built from serialized properties when the mount isn't active or has no lighting table.
		return new EnvironmentConfig
		{
			Latitude = Latitude,
			Year = Year > 0 ? Year : 2035,
			Month = Math.Clamp( Month, 1, 12 ),
			Day = Math.Clamp( Day, 1, 28 ),
			DayOfYear = Math.Clamp( DayOfYear, 1, 366 ),
			StartHour = StartHour >= 0f ? StartHour : EnvironmentConfig.DefaultHour,
			StartOvercast = Math.Clamp( StartOvercast, 0f, 1f ),
			StartFog = Math.Clamp( StartFog, 0f, 1f ),
			FogBaseMetres = FogBaseMetres,
			FogDecay = FogDecay,
			FogBeta0Min = FogBeta0Min,
			FogBeta0Max = FogBeta0Max,
			HazeBaseKm = HazeBaseKm,
			StarEmissivity = MathF.Max( 0f, StarEmissivity )
		};
	}

	static Texture cloudNoiseTexture;

	static Texture GetCloudNoiseTexture()
	{
		if ( cloudNoiseTexture.IsValid() )
			return cloudNoiseTexture;

		const int Size = 256;
		var pixels = new byte[Size * Size * 4];

		static (float X, float Y) Grad2( int cx, int cy, int period )
		{
			uint x = (uint)((cx % period + period) % period);
			uint y = (uint)((cy % period + period) % period);
			uint h = x * 1597334677u ^ y * 3812015801u ^ (uint)period * 2654435761u;
			h = (h ^ (h >> 16)) * 2246822519u;
			h = (h ^ (h >> 13)) * 3266489917u;
			h ^= (h >> 16);
			float angle = (h & 0xFFFFu) * (MathF.Tau / 65536f);
			return (MathF.Cos( angle ), MathF.Sin( angle ));
		}

		static float PeriodicNoise( float u, float v, int period )
		{
			float px = u * period;
			float py = v * period;
			int ix = (int)MathF.Floor( px );
			int iy = (int)MathF.Floor( py );
			float fx = px - ix;
			float fy = py - iy;
			float ux = fx * fx * fx * (fx * (fx * 6f - 15f) + 10f);
			float uy = fy * fy * fy * (fy * (fy * 6f - 15f) + 10f);

			var g00 = Grad2( ix, iy, period );
			var g10 = Grad2( ix + 1, iy, period );
			var g01 = Grad2( ix, iy + 1, period );
			var g11 = Grad2( ix + 1, iy + 1, period );

			float n00 = g00.X * fx + g00.Y * fy;
			float n10 = g10.X * (fx - 1f) + g10.Y * fy;
			float n01 = g01.X * fx + g01.Y * (fy - 1f);
			float n11 = g11.X * (fx - 1f) + g11.Y * (fy - 1f);

			float nx0 = n00 + (n10 - n00) * ux;
			float nx1 = n01 + (n11 - n01) * ux;
			return Math.Clamp( (nx0 + (nx1 - nx0) * uy) * 0.5f + 0.5f, 0f, 1f );
		}

		for ( int y = 0; y < Size; y++ )
		{
			float v = (y + 0.5f) / Size;
			for ( int x = 0; x < Size; x++ )
			{
				float u = (x + 0.5f) / Size;
				float low = (PeriodicNoise( u, v, 4 ) * 0.67f + PeriodicNoise( u, v, 8 ) * 0.33f);
				float high = (PeriodicNoise( u, v, 16 ) * 0.57f + PeriodicNoise( u, v, 32 ) * 0.29f + PeriodicNoise( u, v, 64 ) * 0.14f);
				int o = (y * Size + x) * 4;
				pixels[o + 0] = (byte)Math.Clamp( (int)(low * 255f + 0.5f), 0, 255 );
				pixels[o + 1] = (byte)Math.Clamp( (int)(high * 255f + 0.5f), 0, 255 );
				pixels[o + 2] = pixels[o + 0];
				pixels[o + 3] = 255;
			}
		}

		cloudNoiseTexture = Texture.Create( Size, Size, ImageFormat.RGBA8888 )
			.WithData( pixels )
			.WithStaticUsage()
			.Finish();
		return cloudNoiseTexture;
	}

	void EnsureSkyMaterial()
	{
		if ( Application.IsDedicatedServer || !Sky.IsValid() )
			return;

		if ( !skyMaterial.IsValid() )
		{
			skyMaterial = Material.Create( "rv_sky", "shaders/rv_sky.shader" );
			skyMaterial.Set( "g_tCloudNoise", GetCloudNoiseTexture() );
		}

		if ( skyMaterial.IsValid() && Sky.SkyMaterial != skyMaterial )
		{
			Sky.SkyMaterial = skyMaterial;
			Sky.Tint = Color.White;
		}
	}

	void ApplyEnvironment()
	{
		var config = ResolveConfig();
		float hour = TimeOverride >= 0f ? TimeOverride : currentHour;
		float overcast = OvercastOverride >= 0f ? Math.Clamp( OvercastOverride, 0f, 1f ) : config.StartOvercast;
		float fogOverride = FogOverride >= 0f ? Math.Clamp( FogOverride, 0f, 1f ) : -1f;
		(int, int, int, int)? dateOverride = !string.IsNullOrWhiteSpace( DateOverride )
			&& EnvironmentConfig.TryParseDate( DateOverride, out int y, out int m, out int d, out int doy )
			? (y, m, d, doy)
			: null;

		var sample = config.Sample( hour, overcast, fogOverride, dateOverride );
		SunDirection = sample.Celestial.SunDirection;
		SunElevation = sample.Celestial.SunElevation;

		if ( !Application.IsDedicatedServer && Scene.IsValid() )
		{
			float nightFactor = 1f - Math.Clamp( (SunElevation + 1f) / 6f, 0f, 1f );
			Scene.RenderAttributes.Set( "RvNightFactor", nightFactor );
		}

		ApplySun( sample );
		ApplySky( sample );
		ApplyReflections( sample );
		ApplyFog( sample );
	}

	EnvmapProbe cachedProbe;
	RvSea cachedSea;

	void ApplyReflections( in EnvironmentSample sample )
	{
		if ( Application.IsDedicatedServer )
			return;

		if ( !cachedProbe.IsValid() )
			cachedProbe = Scene.GetAll<EnvmapProbe>().FirstOrDefault();
		if ( cachedProbe.IsValid() )
			cachedProbe.TintColor = sample.ReflectionTint;

		if ( !cachedSea.IsValid() )
			cachedSea = Scene.GetAll<RvSea>().FirstOrDefault();
		if ( cachedSea.IsValid() )
		{
			cachedSea.ReflectionTint = sample.ReflectionTint;
			cachedSea.SkyColor = new Vector3( sample.SkyColor.r, sample.SkyColor.g, sample.SkyColor.b );
			cachedSea.HorizonColor = new Vector3( sample.HorizonColor.r, sample.HorizonColor.g, sample.HorizonColor.b );
			cachedSea.Overcast = CurrentOvercast;
			cachedSea.SunIrradiance = sample.WaterSunIrradiance;
			cachedSea.AmbientIrradiance = sample.WaterAmbientLight;
		}
	}

	void ApplySun( in EnvironmentSample sample )
	{
		if ( !Sun.IsValid() )
			return;

		Sun.WorldRotation = sample.LightRotation;
		Sun.LightColor = sample.LightColor;
		Sun.Intensity = sample.SceneLightIntensity;
		Sun.SkyColor = sample.SkyLightColor;
	}

	void ApplySky( in EnvironmentSample sample )
	{
		if ( Application.IsDedicatedServer || !Sky.IsValid() )
			return;

		EnsureSkyMaterial();
		if ( !skyMaterial.IsValid() )
			return;

		skyMaterial.Set( "g_vSkyColor", new Vector3( sample.SkyColor.r, sample.SkyColor.g, sample.SkyColor.b ) );
		skyMaterial.Set( "g_vHorizonColor", new Vector3( sample.HorizonColor.r, sample.HorizonColor.g, sample.HorizonColor.b ) );
		skyMaterial.Set( "g_vSunAroundColor", new Vector3( sample.SunAroundColor.r, sample.SunAroundColor.g, sample.SunAroundColor.b ) );
		skyMaterial.Set( "g_vGroundColor", new Vector3( sample.GroundColor.r, sample.GroundColor.g, sample.GroundColor.b ) );

		skyMaterial.Set( "g_vSunDir", sample.Celestial.SunDirection );
		skyMaterial.Set( "g_vSunColor", new Vector3( sample.SunColor.r, sample.SunColor.g, sample.SunColor.b ) );
		skyMaterial.Set( "g_flSunIntensity", sample.SunIntensity );
		skyMaterial.Set( "g_vMoonDir", sample.Celestial.MoonDirection );
		skyMaterial.Set( "g_flStarVisibility", sample.StarVisibility );

		skyMaterial.Set( "g_flCloudCoverage", sample.CloudCoverage );
		skyMaterial.Set( "g_flCloudBase", sample.CloudBaseKm );
		skyMaterial.Set( "g_flCloudThickness", sample.CloudThicknessKm );
		skyMaterial.Set( "g_flCloudTime", cloudTime );
		skyMaterial.Set( "g_vWindDir", new Vector2( 0.82f, 0.57f ) );
	}

	void ApplyFog( in EnvironmentSample sample )
	{
		if ( !DistanceFog.IsValid() )
			return;

		const float Metre = RvUtility.Inches;

		DistanceFog.FogEnabled = true;
		DistanceFog.DistanceEnabled = true;
		DistanceFog.Mode = FogMode.Exponential;
		DistanceFog.StartDistance = sample.FogStartMetres * Metre;
		DistanceFog.AttenuationDistance = sample.FogAttenuationMetres * Metre;
		// Procedural rv_sky.shader has no g_tSkyTexture, so SceneSky would fall back to white.
		// Drive DistanceFog directly from the live horizon color so day, dusk, and night match seamlessly.
		DistanceFog.ColorSource = FogColorSource.Constant;
		DistanceFog.Color = sample.FogColor;
		DistanceFog.ColorScale = sample.FogColorScale;
		DistanceFog.SkyAffect = sample.FogSkyAffect;

		DistanceFog.SunLightingEnabled = sample.Celestial.SunElevation > -4f && sample.SunIntensity > 0.05f;
		DistanceFog.SunIntensity = Math.Clamp( sample.SunIntensity * 0.35f * (1f - sample.CloudCoverage * 0.6f), 0f, 1.5f );

		DistanceFog.HeightEnabled = sample.HeightFogEnabled;
		if ( sample.HeightFogEnabled )
		{
			DistanceFog.HeightOffset = sample.FogBaseMetres * Metre - DistanceFog.WorldPosition.z;
			DistanceFog.HeightGradientLength = sample.HeightFogGradientMetres * Metre;
			DistanceFog.HeightExponent = 1.8f;
			DistanceFog.HeightColorSource = FogColorSource.Constant;
			DistanceFog.HeightColor = sample.FogColor.WithAlpha( sample.HeightFogOpacity );
		}
	}
}
