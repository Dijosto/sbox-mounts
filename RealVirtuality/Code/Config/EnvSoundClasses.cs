using System.Globalization;

namespace RealVirtuality;

/// <summary>
/// A resolved ambient soundscape layer from <c>CfgEnvSounds</c>.
/// </summary>
public sealed record EnvSoundLayer
{
	public string Name { get; set; }
	public string DaySoundPath { get; set; }
	public string NightSoundPath { get; set; }
	public string VolumeExpression { get; set; }
	public float BaseVolume { get; set; } = 1f;

	public EnvSoundLayer() { }

	public EnvSoundLayer( string name, string daySoundPath, string nightSoundPath, string volumeExpression, float baseVolume )
	{
		Name = name;
		DaySoundPath = daySoundPath;
		NightSoundPath = nightSoundPath;
		VolumeExpression = volumeExpression;
		BaseVolume = baseVolume;
	}
}

/// <summary>
/// Reads <c>CfgEnvSounds</c> across addon configs (supporting <c>Default</c> inheritance and
/// per-class overrides) and registers looping <see cref="SoundEvent"/> assets for each layer.
/// </summary>
internal sealed class EnvSoundClasses
{
	const string DefaultClass = "Default";

	public ClassHierarchy Hierarchy { get; } = new();
	public Dictionary<string, object[]> Sounds { get; } = new( StringComparer.OrdinalIgnoreCase );
	public Dictionary<string, object[]> NightSounds { get; } = new( StringComparer.OrdinalIgnoreCase );
	public Dictionary<string, string> Volumes { get; } = new( StringComparer.OrdinalIgnoreCase );

	readonly List<string> declared = [];
	readonly HashSet<string> seen = new( StringComparer.OrdinalIgnoreCase );

	public void Read( RvConfig config )
	{
		if ( !config.Classes.TryGetValue( "CfgEnvSounds", out var envSounds ) )
			return;

		ReadSection( envSounds );
	}

	/// <summary>
	/// Reads a <c>CfgEnvSounds</c> or world-specific <c>EnvSounds</c> class block.
	/// </summary>
	public void ReadSection( RvConfig section )
	{
		if ( section is null )
			return;

		foreach ( var (name, definition) in section.Classes )
		{
			if ( seen.Add( name ) )
				declared.Add( name );

			if ( !string.IsNullOrEmpty( definition.Parent ) )
				Hierarchy.Parents[name] = definition.Parent;

			if ( definition.OptionalArray( "sound" ) is { } sound )
				Sounds[name] = sound;

			if ( definition.OptionalArray( "soundNight" ) is { } soundNight )
				NightSounds[name] = soundNight;

			if ( definition.Field( "volume" ) is { } volume )
			{
				Volumes[name] = volume as string
					?? RvConfig.ToNumber( volume, 1 ).ToString( CultureInfo.InvariantCulture );
			}
		}
	}

	/// <summary>
	/// Registers looping sound files and <see cref="SoundEvent"/> resources for all valid
	/// <c>CfgEnvSounds</c> entries and returns the resolved layers.
	/// </summary>
	public List<EnvSoundLayer> Register( RvGameMount host, MountContext context )
	{
		var layers = new List<EnvSoundLayer>();
		var registeredLoops = new HashSet<string>( StringComparer.OrdinalIgnoreCase );

		foreach ( var name in declared )
		{
			if ( name.Equals( DefaultClass, StringComparison.OrdinalIgnoreCase ) )
				continue;

			var soundArray = Inherited( Sounds, name );
			var nightArray = Inherited( NightSounds, name );
			var volumeExpr = Inherited( Volumes, name );

			var daySample = TryReadSample( host, soundArray );
			var nightSample = TryReadSample( host, nightArray );
			if ( daySample is null && nightSample is null )
				continue;

			string keyBase = $"envsounds/{name.ToLowerInvariant()}";
			string dayPath = daySample is { } day
				? RegisterLoopEvent( host, context, registeredLoops, $"{keyBase}_day.sound", day )
				: null;
			string nightPath = nightSample is { } night
				? RegisterLoopEvent( host, context, registeredLoops, $"{keyBase}_night.sound", night )
				: null;

			float baseVolume = daySample?.Volume ?? nightSample!.Value.Volume;
			string expression = string.IsNullOrWhiteSpace( volumeExpr ) ? "1" : volumeExpr;

			layers.Add( new EnvSoundLayer( name, dayPath, nightPath, expression, baseVolume ) );
		}

		return layers;
	}

	T Inherited<T>( Dictionary<string, T> values, string name )
	{
		foreach ( var ancestor in Hierarchy.Lineage( name ) )
		{
			if ( values.TryGetValue( ancestor, out var value ) )
				return value;
		}

		return values.TryGetValue( DefaultClass, out var fallback ) ? fallback : default;
	}

	readonly record struct EnvSample( string File, ArchiveAsset Asset, float Volume, float Pitch );

	static EnvSample? TryReadSample( RvGameMount host, object[] sample )
	{
		if ( sample is not [string rawFile, ..] || string.IsNullOrWhiteSpace( rawFile ) )
			return null;

		float volume = sample.Length > 1 ? ParseLevel( sample[1] ) : 1f;
		float pitch = sample.Length > 2 ? ParseLevel( sample[2] ) : 1f;
		if ( !float.IsFinite( volume ) || volume <= 0f )
			return null;

		if ( !float.IsFinite( pitch ) || pitch <= 0f )
			pitch = 1f;

		string file = host.SoundPath( rawFile );
		if ( host.FindContent( file ) is not { } asset )
			return null;

		return new EnvSample( file, asset, volume, pitch );
	}

	static float ParseLevel( object value )
	{
		if ( value is string text && text.TrimStart().StartsWith( "db", StringComparison.OrdinalIgnoreCase ) )
			return MathF.Pow( 10f, RvArithmetic.Evaluate( text.TrimStart()[2..] ) / 20f );

		return RvConfig.ToNumber( value, 1f );
	}

	static string RegisterLoopEvent( RvGameMount host, MountContext context, HashSet<string> registeredLoops, string eventKey, EnvSample sample )
	{
		string loopKey = $"envsounds/loops/{sample.File}";
		if ( registeredLoops.Add( loopKey ) )
		{
			bool isWss = sample.File.EndsWith( ".wss", StringComparison.OrdinalIgnoreCase );
			context.Add( ResourceType.Sound, loopKey, new LoopingSoundLoader( sample.Asset, isWss ) );
		}

		context.Add( ResourceType.GameResource, eventKey, new EnvSoundEventLoader( loopKey, sample.Pitch ) );
		return $"mount://{host.Ident}/{eventKey}";
	}

	/// <summary>
	/// Loads an archive OGG or WSS sample with native looping enabled.
	/// </summary>
	sealed class LoopingSoundLoader( ArchiveAsset asset, bool isWss ) : ResourceLoader<RvGameMount>
	{
		protected override object Load()
		{
			if ( isWss )
			{
				var sound = WssSound.Decode( asset.Read(), Path );
				var options = new SoundFile.PcmOptions
				{
					Channels = sound.Channels,
					Rate = sound.Rate,
					Bits = sound.Bits,
					Loop = true
				};
				return SoundFile.FromPcm( Path, sound.Pcm, options );
			}

			return SoundFile.FromOgg( Path, asset.Read(), new SoundFile.LoadOptions { Loop = true } );
		}
	}

	/// <summary>
	/// A 2D non-attenuated looping sound event for ambient soundscape playback.
	/// Volume is driven dynamically at runtime by <see cref="RvSoundscape"/>.
	/// </summary>
	sealed class EnvSoundEventLoader( string loopKey, float pitch ) : ResourceLoader<RvGameMount>
	{
		protected override object Load() => new SoundEvent
		{
			Sounds = [SoundFile.Load( $"mount://{Host.Ident}/{loopKey}.vsnd" )],
			Volume = 1f,
			Pitch = pitch,
			DistanceAttenuation = false,
			AirAbsorption = false,
			OcclusionEnabled = false,
			ReverbEnabled = false,
			Doppler = false
		};
	}
}
