using System.Globalization;

namespace RealVirtuality;

/// <summary>
/// Client-only component that plays and smoothly crossfades Real Virtuality ambient soundscape
/// loops (<c>CfgEnvSounds</c>) based on the camera's surrounding environment.
/// </summary>
public sealed class RvSoundscape : Component
{
	const float StartThreshold = 0.02f;
	const float StopThreshold = 0.002f;
	const float Metre = RvUtility.Inches;

	[Property] public List<EnvSoundLayer> Layers { get; set; } = [];
	[Property] public DirectionalLight Sun { get; set; }
	[Property] public float MasterVolume { get; set; } = 1f;
	[Property] public float SampleInterval { get; set; } = 0.5f;
	[Property] public float FadeSpeed { get; set; } = 1.5f;

	sealed class ChannelState
	{
		public string Path;
		public SoundEvent Event;
		public bool Loaded;
		public SoundHandle Handle;
		public float Target;
		public float Current;

		public void Stop()
		{
			if ( Handle.IsValid() )
				Handle.Stop();

			Handle = null;
			Current = 0f;
			Target = 0f;
		}
	}

	sealed class LayerState( EnvSoundLayer layer )
	{
		public EnvSoundLayer Layer { get; } = layer;
		public ChannelState Day { get; } = new() { Path = layer.DaySoundPath };
		public ChannelState Night { get; } = new() { Path = layer.NightSoundPath };

		public void Stop()
		{
			Day.Stop();
			Night.Stop();
		}
	}

	readonly record struct EnvSample(
		float Sea,
		float Hills,
		float Forest,
		float Trees,
		float Houses,
		float Meadow,
		float Night,
		float Rain,
		float Windy,
		float WaterDepth );

	readonly List<LayerState> states = [];
	Terrain terrain;
	TimeUntil nextSample;

	protected override void OnUpdate()
	{
		if ( Application.IsDedicatedServer || Scene.Camera is not { } camera || Layers is null || Layers.Count == 0 )
			return;

		SyncStates();

		if ( nextSample <= 0 )
		{
			nextSample = MathF.Max( SampleInterval, 0.1f );
			UpdateTargets( camera.WorldPosition );
		}

		float blend = 1f - MathF.Exp( -MathF.Max( FadeSpeed, 0.1f ) * Time.Delta );
		for ( int i = 0; i < states.Count; i++ )
		{
			UpdateChannel( states[i].Day, blend );
			UpdateChannel( states[i].Night, blend );
		}
	}

	void SyncStates()
	{
		if ( states.Count == Layers.Count )
			return;

		StopAll();
		states.Clear();
		foreach ( var layer in Layers )
		{
			if ( layer is not null )
				states.Add( new LayerState( layer ) );
		}
	}

	void UpdateTargets( Vector3 eye )
	{
		if ( !terrain.IsValid() )
			terrain = GetComponent<Terrain>() ?? Scene.GetAllComponents<Terrain>().FirstOrDefault();

		if ( !Sun.IsValid() )
			Sun = Scene.GetAllComponents<DirectionalLight>().FirstOrDefault();

		var env = SampleEnvironment( eye );
		float master = Math.Clamp( MasterVolume, 0f, 2f );

		for ( int i = 0; i < states.Count; i++ )
		{
			var state = states[i];
			var layer = state.Layer;

			float evaluated = Math.Clamp( EvaluateExpression( layer.VolumeExpression, env ), 0f, 1f );
			float volume = Math.Clamp( evaluated * layer.BaseVolume * master, 0f, 1f );

			bool hasDay = !string.IsNullOrEmpty( state.Day.Path );
			bool hasNight = !string.IsNullOrEmpty( state.Night.Path );

			if ( hasDay && hasNight )
			{
				state.Day.Target = volume * (1f - env.Night);
				state.Night.Target = volume * env.Night;
			}
			else if ( hasDay )
			{
				state.Day.Target = volume;
				state.Night.Target = 0f;
			}
			else if ( hasNight )
			{
				state.Day.Target = 0f;
				state.Night.Target = volume;
			}
		}
	}

	static void UpdateChannel( ChannelState channel, float blend )
	{
		if ( string.IsNullOrEmpty( channel.Path ) )
			return;

		channel.Current = MathX.Lerp( channel.Current, channel.Target, blend );

		if ( channel.Target > StartThreshold )
		{
			if ( !channel.Handle.IsValid() || channel.Handle.IsStopped )
			{
				if ( !channel.Loaded )
				{
					channel.Loaded = true;
					channel.Event = GameResource.Load<SoundEvent>( channel.Path );
				}

				if ( channel.Event is not null )
				{
					channel.Handle = Sound.Play( channel.Event );
					if ( channel.Handle.IsValid() )
					{
						channel.Handle.ListenLocal = true;
						channel.Handle.SpacialBlend = 0f;
						channel.Handle.Volume = channel.Current;
					}
				}
			}
			else
			{
				channel.Handle.Volume = channel.Current;
			}
		}
		else if ( channel.Handle.IsValid() )
		{
			if ( channel.Current <= StopThreshold )
			{
				channel.Handle.Stop();
				channel.Handle = null;
				channel.Current = 0f;
			}
			else
			{
				channel.Handle.Volume = channel.Current;
			}
		}
		else if ( channel.Current <= StopThreshold )
		{
			channel.Current = 0f;
		}
	}

	EnvSample SampleEnvironment( Vector3 eye )
	{
		float elevationMetres = eye.z / Metre;
		float sea = 0f;
		float hills = 0f;
		float forest = 0f;
		float trees = 0f;
		float meadow = 0f;
		float waterDepth = 0f;

		if ( terrain.IsValid() && terrain.Storage is not null )
		{
			if ( RvUtility.TryGroundHeight( terrain, eye, out float groundZ ) )
			{
				elevationMetres = groundZ / Metre;
			}
			else
			{
				// Outside the island terrain is open sea.
				elevationMetres = -10f;
			}

			waterDepth = MathF.Max( 0f, -elevationMetres );

			// Sea: 1.0 at/below sea level, fading out over ~15 m elevation and ~80-150 m inland.
			if ( elevationMetres <= 0f )
			{
				sea = 1f;
			}
			else if ( elevationMetres < 30f )
			{
				float elevFactor = Math.Clamp( 1f - elevationMetres / 15f, 0f, 1f );
				float coastNear = WaterFraction( eye, 75f * Metre );
				float coastFar = WaterFraction( eye, 140f * Metre );
				sea = Math.Clamp( MathF.Max( elevFactor * 0.7f, coastNear * 0.85f + coastFar * 0.25f ) * Math.Clamp( 1f - elevationMetres / 30f, 0f, 1f ), 0f, 1f );
			}

			// Hills: ramp in above ~150 m elevation.
			hills = Math.Clamp( (elevationMetres - 150f) / 150f, 0f, 1f );

			// Sample terrain surface materials in a small ring around the camera for forest/meadow.
			SampleSurfaces( eye, sea, hills, out forest, out trees, out meadow );
		}
		else
		{
			sea = elevationMetres <= 0f ? 1f : Math.Clamp( 1f - elevationMetres / 15f, 0f, 1f );
			hills = Math.Clamp( (elevationMetres - 150f) / 150f, 0f, 1f );
			meadow = (1f - sea) * (1f - hills) * 0.5f;
		}

		// Houses: count nearby buildings via spatial physics query.
		float houses = SampleHouses( eye );

		// Night: DirectionalLight forward points along its rays; upward rays mean below the horizon.
		float night = Sun.IsValid() ? Math.Clamp( (Sun.WorldRotation.Forward.z + 0.1f) / 0.2f, 0f, 1f ) : 0f;

		// Subtle slowly varying wind in 0.2..0.5.
		float windy = Math.Clamp( 0.35f + 0.12f * MathF.Sin( Time.Now * 0.07f ) + hills * 0.08f, 0.2f, 0.5f );

		return new EnvSample( sea, hills, forest, trees, houses, meadow, night, 0f, windy, waterDepth );
	}

	float WaterFraction( Vector3 eye, float radius )
	{
		int water = 0;
		for ( int i = 0; i < 4; i++ )
		{
			var offset = i switch
			{
				0 => new Vector3( radius, 0, 0 ),
				1 => new Vector3( -radius, 0, 0 ),
				2 => new Vector3( 0, radius, 0 ),
				_ => new Vector3( 0, -radius, 0 )
			};

			if ( !RvUtility.TryGroundHeight( terrain, eye + offset, out float z ) || z <= 0f )
				water++;
		}

		return water * 0.25f;
	}

	void SampleSurfaces( Vector3 eye, float sea, float hills, out float forest, out float trees, out float meadow )
	{
		float radius = 25f * Metre;
		float forestHits = 0f;
		float meadowHits = 0f;
		int valid = 0;

		for ( int i = 0; i < 5; i++ )
		{
			var sample = i switch
			{
				0 => eye,
				1 => eye + new Vector3( radius, 0, 0 ),
				2 => eye + new Vector3( -radius, 0, 0 ),
				3 => eye + new Vector3( 0, radius, 0 ),
				_ => eye + new Vector3( 0, -radius, 0 )
			};

			var local = terrain.WorldTransform.PointToLocal( sample );
			float size = terrain.Storage.TerrainSize;
			if ( local.x < 0f || local.y < 0f || local.x >= size || local.y >= size )
				continue;

			valid++;
			var surfacePath = terrain.GetMaterialAtWorldPosition( sample )?.BaseMaterial?.Surface?.ResourcePath;
			if ( string.IsNullOrEmpty( surfacePath ) )
				continue;

			if ( surfacePath.Contains( "forest", StringComparison.OrdinalIgnoreCase ) )
				forestHits += 1f;
			else if ( surfacePath.Contains( "grass", StringComparison.OrdinalIgnoreCase ) || surfacePath.Contains( "meadow", StringComparison.OrdinalIgnoreCase ) )
				meadowHits += 1f;
		}

		if ( valid > 0 )
		{
			forest = forestHits / valid;
			trees = forest;
			meadow = (meadowHits / valid) * (1f - sea);

			// Fallback gentle meadow weight on dry open land if terrain surfaces are untagged.
			if ( forestHits == 0f && meadowHits == 0f )
				meadow = (1f - sea) * (1f - hills) * 0.4f;
		}
		else
		{
			forest = 0f;
			trees = 0f;
			meadow = 0f;
		}
	}

	float SampleHouses( Vector3 eye )
	{
		int count = 0;
		foreach ( var go in Scene.FindInPhysics( new Sphere( eye, 50f * Metre ) ) )
		{
			if ( go.GetComponent<RvStaticBuilding>() is not null )
			{
				count++;
				if ( count >= 4 )
					break;
			}
		}

		return Math.Clamp( count / 4f, 0f, 1f );
	}

	/// <summary>
	/// Evaluates a Real Virtuality soundscape volume expression against continuous environment
	/// factors (supporting arithmetic, parentheses, <c>factor[a,b]</c>, <c>interpolate[a,b,c,d]</c>,
	/// <c>min</c>, and <c>max</c>).
	/// </summary>
	static float EvaluateExpression( string text, EnvSample env )
	{
		if ( string.IsNullOrWhiteSpace( text ) )
			return 1f;

		int pos = 0;
		bool valid = true;

		void Skip()
		{
			while ( pos < text.Length && char.IsWhiteSpace( text[pos] ) )
				pos++;
		}

		bool MatchKeyword( string keyword )
		{
			Skip();
			if ( pos + keyword.Length > text.Length )
				return false;
			if ( !text.AsSpan( pos, keyword.Length ).Equals( keyword, StringComparison.OrdinalIgnoreCase ) )
				return false;
			int after = pos + keyword.Length;
			if ( after < text.Length && (char.IsLetterOrDigit( text[after] ) || text[after] == '_') )
				return false;
			pos = after;
			return true;
		}

		float Atom( int depth )
		{
			Skip();
			if ( pos >= text.Length )
			{
				valid = false;
				return 0f;
			}

			if ( text[pos] == '(' && depth < 32 )
			{
				pos++;
				float inner = Sum( depth + 1 );
				Skip();
				if ( pos == text.Length || text[pos++] != ')' )
					valid = false;
				return inner;
			}

			if ( text[pos] == '-' && depth < 32 )
			{
				pos++;
				return -Atom( depth + 1 );
			}

			if ( text[pos] == '+' && depth < 32 )
			{
				pos++;
				return Atom( depth + 1 );
			}

			int start = pos;
			while ( pos < text.Length && (char.IsLetterOrDigit( text[pos] ) || text[pos] == '.' || text[pos] == '_') )
				pos++;

			if ( pos == start )
			{
				valid = false;
				return 0f;
			}

			string token = text[start..pos];
			if ( float.TryParse( token, NumberStyles.Float, CultureInfo.InvariantCulture, out float number ) )
				return number;

			return token.ToLowerInvariant() switch
			{
				"sea" => env.Sea,
				"hills" => env.Hills,
				"forest" => env.Forest,
				"trees" => env.Trees,
				"houses" => env.Houses,
				"meadow" => env.Meadow,
				"night" => env.Night,
				"rain" => env.Rain,
				"windy" => env.Windy,
				"waterdepth" => env.WaterDepth,
				"deadbody" => 0f,
				"interior" => 0f,
				"campos" => 0f,
				"daytime" => 1f - env.Night,
				"overcast" => 0f,
				"fog" => 0f,
				_ => 0f
			};
		}

		float Postfix( int depth )
		{
			float value = Atom( depth );
			while ( valid )
			{
				if ( MatchKeyword( "factor" ) )
				{
					if ( !ReadBracketArgs( 2, out float a, out float b, out _, out _ ) )
						return 0f;
					value = a == b ? (value >= b ? 1f : 0f) : Math.Clamp( (value - a) / (b - a), 0f, 1f );
				}
				else if ( MatchKeyword( "interpolate" ) )
				{
					if ( !ReadBracketArgs( 4, out float a, out float b, out float c, out float d ) )
						return 0f;
					float t = a == b ? (value >= b ? 1f : 0f) : Math.Clamp( (value - a) / (b - a), 0f, 1f );
					value = c + t * (d - c);
				}
				else
				{
					break;
				}
			}

			return value;
		}

		bool ReadBracketArgs( int expected, out float a, out float b, out float c, out float d )
		{
			a = b = c = d = 0f;
			Skip();
			if ( pos >= text.Length || text[pos] != '[' )
			{
				valid = false;
				return false;
			}

			int end = text.IndexOf( ']', pos );
			if ( end < 0 )
			{
				valid = false;
				return false;
			}

			var parts = text[(pos + 1)..end].Split( ',' );
			pos = end + 1;
			if ( parts.Length != expected )
			{
				valid = false;
				return false;
			}

			if ( !float.TryParse( parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out a )
				|| !float.TryParse( parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out b ) )
			{
				valid = false;
				return false;
			}

			if ( expected == 4 && (!float.TryParse( parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out c )
				|| !float.TryParse( parts[3], NumberStyles.Float, CultureInfo.InvariantCulture, out d )) )
			{
				valid = false;
				return false;
			}

			return true;
		}

		float Product( int depth )
		{
			float value = Postfix( depth );
			while ( valid )
			{
				Skip();
				if ( pos < text.Length && text[pos] == '*' )
				{
					pos++;
					value *= Postfix( depth );
				}
				else if ( pos < text.Length && text[pos] == '/' )
				{
					pos++;
					float divisor = Postfix( depth );
					value = MathF.Abs( divisor ) > 1e-6f ? value / divisor : 0f;
				}
				else if ( MatchKeyword( "min" ) )
				{
					value = MathF.Min( value, Postfix( depth ) );
				}
				else if ( MatchKeyword( "max" ) )
				{
					value = MathF.Max( value, Postfix( depth ) );
				}
				else
				{
					break;
				}
			}

			return value;
		}

		float Sum( int depth )
		{
			float value = Product( depth );
			while ( valid )
			{
				Skip();
				if ( pos < text.Length && (text[pos] == '+' || text[pos] == '-') )
				{
					bool add = text[pos++] == '+';
					float term = Product( depth );
					value += add ? term : -term;
				}
				else
				{
					break;
				}
			}

			return value;
		}

		float result = Sum( 0 );
		Skip();
		if ( valid && pos == text.Length && float.IsFinite( result ) )
			return result;

		// Fallback to HabitatProbability for any legacy expression form.
		var weights = HabitatProbability.Evaluate( text, waterDepth: env.WaterDepth, night: env.Night >= 0.5f );
		return env.Forest * weights.z + env.Meadow * weights.y + MathF.Max( 0f, 1f - env.Forest - env.Meadow ) * weights.x;
	}

	void StopAll()
	{
		for ( int i = 0; i < states.Count; i++ )
			states[i].Stop();
	}

	protected override void OnDisabled() => StopAll();
	protected override void OnDestroy() => StopAll();
}
