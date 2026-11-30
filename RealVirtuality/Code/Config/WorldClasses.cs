namespace RealVirtuality;

/// <summary>
/// The sun and sky an island is lit by, worked out from its CfgWorlds entry.
/// </summary>
/// <param name="Sun">The direction the sunlight travels.</param>
/// <param name="SunColor">The sunlight's colour, brightest channel at one.</param>
/// <param name="AmbientColor">The colour of the light that reaches shadows, brightest channel at one.</param>
/// <param name="SkyTint">Sky colour from the island's lighting table, when authored.</param>
/// <param name="SunIntensity">Relative sun brightness derived from the lighting table's EV difference, when authored.</param>
internal sealed record WorldLighting( Angles Sun, Color SunColor, Color AmbientColor, Color? SkyTint = null, float? SunIntensity = null );

/// <summary>
/// An Arma 3 island's sea, from its Sea, Underwater, SeaWaterShaderPars and WaterExPars classes. Lengths are in metres.
/// </summary>
/// <param name="WaveHeight">MaxWave scaled by how rough the island's starting weather makes the sea.</param>
/// <param name="WaveLength">The swell's wavelength along the wind, from SeaWaveXScale, a frequency per metre.</param>
/// <param name="WaveWidth">The crest length across it, from SeaWaveZScale.</param>
/// <param name="DetailScale">WaterMapScale: how far one tile of the ripple normal map stretches.</param>
/// <param name="FogColor">The colour the water scatters back towards the eye.</param>
/// <param name="FogDensity">How quickly that scattering builds up, per metre of water.</param>
/// <param name="Extinction">How quickly each colour channel of light is absorbed, per metre of water.</param>
/// <param name="UnderwaterColor">The water's colour seen from below.</param>
/// <param name="Refraction">How far ripples bend what is seen through them, close by and from MaxDist away.</param>
/// <param name="RefractionMaxDist">The depth of water at which refraction reaches its maximum.</param>
/// <param name="SpecularPower">The sun highlight's Phong exponent under a clear sky.</param>
/// <param name="ReflectionStrength">ssReflectionStrength: how much of the reflection is seen.</param>
internal sealed record SeaConfig( float WaveHeight, float WaveLength, float WaveWidth, float DetailScale,
	Vector3 FogColor, float FogDensity, Vector3 Extinction, Vector3 DiffuseExtinction, Vector3 UnderwaterColor,
	Vector3 SurfaceColor, Vector3 DeepWaterColor, float DeepWaterDepth, float WaterFogNear, float WaterFogDistance,
	Vector2 Refraction, float RefractionMaxDist, float SpecularPower, float OvercastSpecularPower, float SpecularNormalModify, float SpecularMaxIntensity, float ReflectionStrength, float ReflectionRippleInfluence, Vector2 ReflectionFade, float ShoreFoamIntensity );

/// <summary>
/// Procedural infinite border terrain parsed from a CfgWorlds OutsideTerrain block.
/// </summary>
internal sealed record OutsideTerrainConfig( bool EnableTerrainSynth, string SatelliteTexture, string DetailTexture,
	string DetailNormalTexture, string MidDetailTexture, Color FallbackColor );

/// <summary>
/// CfgWorlds classes gathered from every addon. Island configs patch the classes the executable's
/// config declares, so each class keeps every body it was given and fields are looked up newest first.
/// </summary>
internal sealed class WorldClasses
{
	/// <summary>
	/// The hour the islands are shown at. The configs mostly start at noon, when the sun is nearly
	/// overhead and casts no useful shadow, so only their latitude and date are used.
	/// </summary>
	const float ShownHour = 9;

	readonly Dictionary<string, List<RvConfig>> bodies = new( StringComparer.OrdinalIgnoreCase );

	public void Read( RvConfig config )
	{
		if ( !config.Classes.TryGetValue( "CfgWorlds", out var worlds ) )
			return;

		foreach ( var (name, body) in worlds.Classes )
		{
			if ( !bodies.TryGetValue( name, out var list ) )
				bodies[name] = list = [];

			list.Add( body );
		}
	}

	readonly Dictionary<string, string> islands = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>
	/// The island whose worldName is this WRP, then each class it inherits from. Each level lists
	/// the bodies the addons gave that class, newest first.
	/// </summary>
	IEnumerable<IEnumerable<RvConfig>> Levels( string worldPath )
	{
		string name;
		// Loaders on worker threads ask too.
		lock ( islands )
		{
			if ( !islands.TryGetValue( worldPath, out name ) )
			{
				islands[worldPath] = name = bodies.FirstOrDefault( entry => entry.Value.Any( body =>
					body.Text( "worldName" ) is { } path && RvUtility.RelativePath( path ).Equals( worldPath, StringComparison.OrdinalIgnoreCase ) ) ).Key;
			}
		}

		for ( int depth = 0; name is not null && depth < 16; depth++ )
		{
			if ( !bodies.TryGetValue( name, out var list ) )
				yield break;

			yield return Enumerable.Reverse( list );
			name = list.LastOrDefault( body => !string.IsNullOrEmpty( body.Parent ) )?.Parent;
		}
	}

	IEnumerable<RvConfig> Lineage( string worldPath ) => Levels( worldPath ).SelectMany( level => level );

	/// <summary>
	/// A field of the island's class, or of the nearest class it inherits it from.
	/// </summary>
	public object Field( string worldPath, string key ) =>
		Lineage( worldPath ).Select( body => body.Field( key ) ).FirstOrDefault( value => value is not null );

	public float Number( string worldPath, string key, float fallback ) =>
		Field( worldPath, key ) is { } value ? RvConfig.ToNumber( value, fallback ) : fallback;

	/// <summary>
	/// A file the island's class names, as an archive path.
	/// </summary>
	public string Path( string worldPath, string key ) =>
		Field( worldPath, key ) is string path ? RvUtility.RelativePath( path ) : null;

	/// <summary>
	/// A class nested in the island's class, or in the nearest class it inherits one from.
	/// </summary>
	public RvConfig Class( string worldPath, string name ) =>
		Lineage( worldPath ).Select( body => body.Classes.GetValueOrDefault( name ) ).FirstOrDefault( found => found is not null );

	/// <summary>
	/// The classes inside a nested section, from the nearest level that has any. Every addon that patches
	/// that level adds to them: DayZ's surface addons each add clutter to the islands' shared base.
	/// </summary>
	public Dictionary<string, RvConfig> Entries( string worldPath, string section )
	{
		var entries = new Dictionary<string, RvConfig>( StringComparer.OrdinalIgnoreCase );
		foreach ( var level in Levels( worldPath ) )
		{
			foreach ( var body in level )
			{
				if ( body.Classes.GetValueOrDefault( section ) is { } found )
				{
					foreach ( var entry in found.Classes )
						entries.TryAdd( entry.Key, entry.Value );
				}
			}

			if ( entries.Count > 0 )
				break;
		}

		return entries;
	}

	/// <summary>
	/// The sun for the island with this WRP, or null when its config doesn't say enough.
	/// </summary>
	public WorldLighting Lighting( string worldPath )
	{
		var lineage = Lineage( worldPath ).ToArray();
		if ( lineage.Length == 0 )
			return null;

		object Field( string key ) => lineage.Select( body => body.Field( key ) ).FirstOrDefault( value => value is not null );

		if ( Field( "latitude" ) is not { } latitude || Field( "startDate" ) is not string date || !TryDayOfYear( date, out int day ) )
			return null;

		// RV latitudes are negative in the north.
		var (elevation, azimuth) = SunPosition( -RvConfig.ToNumber( latitude ), day, ShownHour );
		float overcast = RvConfig.ToNumber( Field( "startWeather" ) );

		// VR's named table is all zeros, and Enoch's old table is empty, so take whichever has light in it.
		var found = new[] { NamedLighting( lineage, elevation, overcast ), TableLighting( lineage, elevation, overcast ) }
			.FirstOrDefault( colours => colours is { } c && Brightest( c.Sun ) > 0 && Brightest( c.Ambient ) > 0 );
		if ( found is not { } colours )
			return null;

		// The light travels away from the sun. Engine yaw turns from north towards west.
		var sun = new Angles( elevation, (-(azimuth + 180) % 360 + 360) % 360, 0 );
		Color? skyTint = Brightest( colours.Sky ) > 0 ? SkyFromLighting( colours.Sky ) : null;
		return new( sun, Normalize( colours.Sun ), Normalize( colours.Ambient ), skyTint, colours.SunIntensity );
	}

	readonly record struct LightingSample( Vector3 Sun, Vector3 Ambient, Vector3 Sky, float? SunIntensity );

	/// <summary>
	/// Arma 3 and DayZ list named lighting classes by sun angle, one set per overcast level.
	/// </summary>
	static LightingSample? NamedLighting( RvConfig[] lineage, float elevation, float overcast )
	{
		var table = lineage.Select( body => body.Classes.GetValueOrDefault( "Weather" )?.Classes.GetValueOrDefault( "LightingNew" ) )
			.FirstOrDefault( node => node is { Classes.Count: > 0 } );
		if ( table is null )
			return null;

		var rows = table.Classes.Values.Where( row => row.Field( "sunAngle" ) is not null ).ToArray();
		if ( rows.Length == 0 )
			return null;

		float Overcast( RvConfig row ) => RvConfig.ToNumber( row.Field( "overcast" ) );
		float nearest = rows.Select( Overcast ).MinBy( level => MathF.Abs( level - overcast ) );
		var set = rows.Where( row => Overcast( row ) == nearest ).OrderBy( row => RvConfig.ToNumber( row.Field( "sunAngle" ) ) ).ToArray();

		Vector3 Sample( string key ) => Interpolate( set.Select( row => (RvConfig.ToNumber( row.Field( "sunAngle" ) ), row.OptionalArray( key )) ), elevation );
		float? sunEv = InterpolateExposure( set.Select( row => (RvConfig.ToNumber( row.Field( "sunAngle" ) ), row.OptionalArray( "diffuse" )) ), elevation );
		float? ambEv = InterpolateExposure( set.Select( row => (RvConfig.ToNumber( row.Field( "sunAngle" ) ), row.OptionalArray( "ambient" )) ), elevation );
		float? intensity = sunEv is { } s && ambEv is { } a ? Math.Clamp( 1.4f + (s - a) * 0.45f, 1.5f, 3.5f ) : null;
		return new( Sample( "diffuse" ), Sample( "ambient" ), Sample( "sky" ), intensity );
	}

	/// <summary>
	/// Arma 2 lists rows of [sun angle, diffuse, ambient, cloudy diffuse, cloudy ambient, sky, sky around the sun].
	/// </summary>
	static LightingSample? TableLighting( RvConfig[] lineage, float elevation, float overcast )
	{
		var table = lineage.Select( body => body.Classes.GetValueOrDefault( "DayLightingBrightAlmost" ) )
			.FirstOrDefault( node => node is not null && node.FieldNames.Any() );
		if ( table is null )
			return null;

		var rows = table.FieldNames.Select( table.OptionalArray ).Where( row => row is { Length: >= 5 } ).ToArray();
		if ( rows.Length == 0 )
			return null;

		Vector3 Column( int index ) => Interpolate( rows.Select( row => (RvConfig.ToNumber( row[0] ), index < row.Length ? row[index] as object[] : null) ), elevation );
		return new( Vector3.Lerp( Column( 1 ), Column( 3 ), overcast ), Vector3.Lerp( Column( 2 ), Column( 4 ), overcast ), Column( 5 ), null );
	}

	static float? InterpolateExposure( IEnumerable<(float Angle, object[] Value)> rows, float elevation )
	{
		var points = rows.Select( row => (row.Angle, Ev: Exposure( row.Value )) )
			.Where( row => row.Ev.HasValue )
			.Select( row => (row.Angle, Ev: row.Ev.Value) )
			.OrderBy( row => row.Angle ).ToArray();
		if ( points.Length == 0 )
			return null;

		return Sample( points, elevation );
	}

	static float? Exposure( object[] value ) =>
		value is [object[], var ev] ? RvConfig.ToNumber( ev ) : null;

	static Color SkyFromLighting( Vector3 sky )
	{
		// Keep the sky's hue from LightingNew while giving it a modest daylight lift for s&box's skybox.
		var n = Normalize3( sky );
		return new Color( 1.25f + n.x * 0.45f, 1.25f + n.y * 0.45f, 1.25f + n.z * 0.45f );
	}

	/// <summary>
	/// The island's authored centerPosition in east/north metres, or null if not set.
	/// </summary>
	public (float East, float North)? CenterPosition( string worldPath )
	{
		if ( Field( worldPath, "centerPosition" ) is not object[] coords || coords.Length < 2 )
			return null;

		float east = RvConfig.ToNumber( coords[0] ), north = RvConfig.ToNumber( coords[1] );
		return east > 0 && north > 0 ? (east, north) : null;
	}

	/// <summary>
	/// CfgWorlds terrainBlendMaxDarkenCoef and terrainBlendMaxBrightenCoef, when authored.
	/// </summary>
	public Vector2? GroundBlendLimits( string worldPath )
	{
		var darken = Field( worldPath, "terrainBlendMaxDarkenCoef" );
		var brighten = Field( worldPath, "terrainBlendMaxBrightenCoef" );
		if ( darken is null && brighten is null )
			return null;

		return new Vector2(
			darken is not null ? Math.Clamp( RvConfig.ToNumber( darken, 0.85f ), 0f, 1f ) : 0.85f,
			brighten is not null ? Math.Clamp( RvConfig.ToNumber( brighten, 0.15f ), 0f, 1f ) : 0.15f );
	}

	/// <summary>
	/// Aerial perspective fog derived from an Arma 3 island's SimulWeather / LightingNew config, or null for legacy worlds.
	/// </summary>
	public FogProfile Fog( string worldPath, WorldLighting lighting )
	{
		var lineage = Lineage( worldPath ).ToArray();
		var simul = lineage.Select( body => body.Classes.GetValueOrDefault( "SimulWeather" ) )
			.FirstOrDefault( node => node is not null );
		bool hasNewLighting = lineage.Any( body => body.Classes.GetValueOrDefault( "Weather" )?.Classes.GetValueOrDefault( "LightingNew" ) is { Classes.Count: > 0 } );
		if ( simul is null && !hasNewLighting )
			return null;

		var keyframe = simul?.Classes.GetValueOrDefault( "DefaultKeyframe" );
		float hazeKm = keyframe?.Number( "hazeBaseKm", 0 ) ?? 0;
		float startFog = Math.Clamp( Number( worldPath, "startFog", 0 ), 0f, 1f );

		float startMetres = Math.Clamp( 600f * (1f - startFog * 0.7f), 150f, 800f );
		float attenuationMetres = hazeKm > 0.1f
			? Math.Clamp( hazeKm * 1200f, 2500f, 10000f )
			: Math.Clamp( 6500f * (1f - startFog * 0.6f), 2000f, 8000f );

		// Blend the lighting table's sky hue toward a clean daylight aerial-perspective blue.
		var tint = lighting?.SkyTint ?? new Color( 0.56f, 0.68f, 0.80f );
		float maxC = MathF.Max( tint.r, MathF.Max( tint.g, MathF.Max( tint.b, 0.001f ) ) );
		var fogColor = new Color(
			MathX.Lerp( 0.55f, tint.r / maxC * 0.75f, 0.5f ),
			MathX.Lerp( 0.67f, tint.g / maxC * 0.78f, 0.5f ),
			MathX.Lerp( 0.80f, tint.b / maxC * 0.85f, 0.5f ) );

		return new FogProfile( startMetres, attenuationMetres, fogColor, 0.8f, 0.07f );
	}

	/// <summary>
	/// A colour, as [r, g, b] or [[r, g, b], exposure], interpolated between the rows either side of the sun.
	/// Only the hue is kept, so the exposure is ignored.
	/// </summary>
	static Vector3 Interpolate( IEnumerable<(float Angle, object[] Value)> rows, float elevation )
	{
		var points = rows.Where( row => row.Value is not null ).Select( row => (row.Angle, Colour: Colour( row.Value )) ).OrderBy( row => row.Angle ).ToArray();
		if ( points.Length == 0 )
			return Vector3.Zero;

		if ( elevation <= points[0].Angle )
			return Normalize3( points[0].Colour );

		for ( int i = 1; i < points.Length; i++ )
		{
			if ( elevation > points[i].Angle )
				continue;

			var (a, b) = (points[i - 1], points[i]);
			float t = b.Angle > a.Angle ? (elevation - a.Angle) / (b.Angle - a.Angle) : 0;
			return Vector3.Lerp( Normalize3( a.Colour ), Normalize3( b.Colour ), t );
		}

		return Normalize3( points[^1].Colour );
	}

	/// <summary>
	/// A field of a class nested in the island's class, from the nearest level that sets it.
	/// </summary>
	object NestedField( string worldPath, string section, string key ) =>
		Lineage( worldPath ).Select( body => body.Classes.GetValueOrDefault( section )?.Field( key ) ).FirstOrDefault( value => value is not null );

	/// <summary>
	/// The island's sea, or null for an island without Arma 3's water classes.
	/// </summary>
	public SeaConfig Sea( string worldPath )
	{
		if ( NestedField( worldPath, "WaterExPars", "fogDensity" ) is null || NestedField( worldPath, "Sea", "MaxWave" ) is null )
			return null;

		float Number( string section, string key, float fallback ) =>
			NestedField( worldPath, section, key ) is { } value ? RvConfig.ToNumber( value, fallback ) : fallback;

		Vector3 Vector( string section, string key ) =>
			NestedField( worldPath, section, key ) is object[] value ? Colour( value ) : Vector3.Zero;

		// The swell grows with cloud: each overcast level of the weather lists how rough the sea is under it.
		float overcast = RvConfig.ToNumber( Field( worldPath, "startWeather" ) );
		var levels = Lineage( worldPath ).Select( body => body.Classes.GetValueOrDefault( "Weather" )?.Classes.GetValueOrDefault( "Overcast" ) )
			.FirstOrDefault( node => node is { Classes.Count: > 0 } )?.Classes.Values
			.Where( level => level.Field( "waves" ) is not null )
			.Select( level => (Overcast: RvConfig.ToNumber( level.Field( "overcast" ) ), Waves: RvConfig.ToNumber( level.Field( "waves" ) )) )
			.OrderBy( level => level.Overcast ).ToArray() ?? [];
		float roughness = levels.Length == 0 ? 1 : Sample( levels, overcast );

		return new SeaConfig(
			WaveHeight: Number( "Sea", "MaxWave", 0.25f ) * roughness,
			WaveLength: 1 / Math.Max( Number( "Sea", "SeaWaveXScale", 0.04f ), 0.001f ),
			WaveWidth: 1 / Math.Max( Number( "Sea", "SeaWaveZScale", 0.02f ), 0.001f ),
			DetailScale: Number( "Sea", "WaterMapScale", 20 ),
			FogColor: Vector( "WaterExPars", "fogColor" ),
			FogDensity: Number( "WaterExPars", "fogDensity", 0.07f ),
			Extinction: Vector( "WaterExPars", "ligtExtinctionSpeed" ),
			DiffuseExtinction: Vector( "WaterExPars", "diffuseLigtExtinctionSpeed" ),
			UnderwaterColor: Vector( "Underwater", "waterColor" ),
			SurfaceColor: Vector( "Underwater", "surfaceColor" ),
			DeepWaterColor: Vector( "Underwater", "deepWaterColor" ),
			DeepWaterDepth: Number( "Underwater", "deepWaterFog", 200 ),
			WaterFogNear: Number( "Underwater", "waterFogDistanceNear", 10 ),
			WaterFogDistance: Number( "Underwater", "waterFogDistance", 40 ),
			Refraction: new Vector2( Number( "WaterExPars", "refractionMinCoef", 0.03f ), Number( "WaterExPars", "refractionMaxCoef", 0.14f ) ),
			RefractionMaxDist: Number( "WaterExPars", "refractionMaxDist", 5 ),
			SpecularPower: Number( "WaterExPars", "specularPowerOvercast0", 750 ),
			OvercastSpecularPower: Number( "WaterExPars", "specularPowerOvercast1", 50 ),
			SpecularNormalModify: Number( "WaterExPars", "specularNormalModifyCoef", 0 ),
			SpecularMaxIntensity: Number( "WaterExPars", "specularMaxIntensity", 100 ),
			ReflectionStrength: Number( "WaterExPars", "ssReflectionStrength", 0.85f ),
			ReflectionRippleInfluence: Number( "WaterExPars", "ssReflectionRippleInfluence", 0.2f ),
			ReflectionFade: new Vector2( Number( "WaterExPars", "ssReflectionEdgeFadingCoef", 10f ), Number( "WaterExPars", "ssReflectionDistFadingCoef", 4f ) ),
			ShoreFoamIntensity: Number( "WaterExPars", "shoreFoamIntensity", 0.25f ) );
	}

	/// <summary>
	/// OutsideTerrain config for seamless procedural border hills (or seabed on islands).
	/// </summary>
	public OutsideTerrainConfig OutsideTerrain( string worldPath )
	{
		var outside = Class( worldPath, "OutsideTerrain" );
		if ( outside is null )
			return null;

		bool synth = outside.Number( "enableTerrainSynth", 0 ) > 0.5f;
		string sat = outside.Text( "satellite" ) is { Length: > 0 } s ? RvUtility.RelativePath( s ) : null;
		var layer0 = outside.Classes.GetValueOrDefault( "Layers" )?.Classes.GetValueOrDefault( "Layer0" );
		string detail = layer0?.Text( "texture" ) is { Length: > 0 } d ? RvUtility.RelativePath( d ) : null;
		string detailNormal = layer0?.Text( "nopx" ) is { Length: > 0 } n ? RvUtility.RelativePath( n ) : null;
		string midDetail = Path( worldPath, "midDetailTexture" );

		var fallback = new Color( 0.24f, 0.28f, 0.20f );
		if ( outside.OptionalArray( "color" ) is { Length: >= 3 } colorArr )
		{
			var v = Colour( colorArr );
			if ( Brightest( v ) > 0.001f )
				fallback = new Color( Math.Clamp( v.x, 0f, 1f ), Math.Clamp( v.y, 0f, 1f ), Math.Clamp( v.z, 0f, 1f ) );
		}
		else if ( outside.Text( "colorOutside" ) is { Length: > 0 } hex && TryParseHexColor( hex, out var parsed ) )
		{
			fallback = parsed;
		}

		return new OutsideTerrainConfig( synth, sat, detail, detailNormal, midDetail, fallback );
	}

	static bool TryParseHexColor( string text, out Color color )
	{
		color = default;
		string s = text.Trim();
		if ( s.StartsWith( "0x", StringComparison.OrdinalIgnoreCase ) )
			s = s[2..];
		if ( !uint.TryParse( s, System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture, out uint value ) )
			return false;

		float r = ((value >> 16) & 0xFF) / 255f;
		float g = ((value >> 8) & 0xFF) / 255f;
		float b = (value & 0xFF) / 255f;
		color = new Color( r, g, b );
		return true;
	}

	/// <summary>
	/// Linear interpolation through (x, y) points sorted by x, held flat beyond either end.
	/// </summary>
	static float Sample( (float X, float Y)[] points, float x )
	{
		if ( x <= points[0].X )
			return points[0].Y;

		for ( int i = 1; i < points.Length; i++ )
		{
			if ( x > points[i].X )
				continue;

			var (a, b) = (points[i - 1], points[i]);
			return b.X > a.X ? a.Y + (b.Y - a.Y) * (x - a.X) / (b.X - a.X) : b.Y;
		}

		return points[^1].Y;
	}

	static Vector3 Colour( object[] value )
	{
		if ( value is [object[] rgb, _] )
			value = rgb;

		return value.Length >= 3 ? new Vector3( RvConfig.ToNumber( value[0] ), RvConfig.ToNumber( value[1] ), RvConfig.ToNumber( value[2] ) ) : Vector3.Zero;
	}

	static float Brightest( Vector3 v ) => Math.Max( v.x, Math.Max( v.y, v.z ) );

	static Vector3 Normalize3( Vector3 v ) => Brightest( v ) > 0 ? v / Brightest( v ) : v;

	static Color Normalize( Vector3 v )
	{
		v = Normalize3( v );
		return new Color( v.x, v.y, v.z );
	}

	/// <summary>
	/// Reads a d/m/y start date.
	/// </summary>
	static bool TryDayOfYear( string date, out int day )
	{
		day = 0;
		var parts = date.Split( '/' );
		if ( parts.Length != 3 || !int.TryParse( parts[0], out int d ) || !int.TryParse( parts[1], out int m ) || !int.TryParse( parts[2], out int y ) )
			return false;

		if ( y < 1 || y > 9999 || m < 1 || m > 12 || d < 1 || d > DateTime.DaysInMonth( y, m ) )
			return false;

		day = new DateTime( y, m, d ).DayOfYear;
		return true;
	}

	/// <summary>
	/// The sun's elevation and its compass bearing, clockwise from north, both in degrees, at a local solar hour.
	/// </summary>
	static (float Elevation, float Azimuth) SunPosition( float latitude, int dayOfYear, float hour )
	{
		double declination = MathX.DegreeToRadian( 23.44f ) * Math.Sin( 2 * Math.PI * (284 + dayOfYear) / 365 );
		double hourAngle = MathX.DegreeToRadian( 15 * (hour - 12) );
		double lat = MathX.DegreeToRadian( latitude );

		double elevation = Math.Asin( Math.Clamp( Math.Sin( lat ) * Math.Sin( declination ) + Math.Cos( lat ) * Math.Cos( declination ) * Math.Cos( hourAngle ), -1, 1 ) );
		double azimuth = Math.Atan2( -Math.Sin( hourAngle ) * Math.Cos( declination ),
			Math.Cos( lat ) * Math.Sin( declination ) - Math.Sin( lat ) * Math.Cos( declination ) * Math.Cos( hourAngle ) );

		return (MathX.RadianToDegree( (float)elevation ), (MathX.RadianToDegree( (float)azimuth ) % 360 + 360) % 360);
	}
}
