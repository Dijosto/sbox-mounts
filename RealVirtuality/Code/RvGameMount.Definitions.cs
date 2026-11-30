namespace RealVirtuality;

/// <summary>
/// Reads the addon configs and registers everything they describe on top of the plain files:
/// skin variants, damage states, effect sprites, sound events and the data buildings collapse with.
/// </summary>
public abstract partial class RvGameMount
{

	/// <summary>
	/// Clutter cutters are invisible terrain modifiers with no prop mesh.
	/// </summary>
	const string ClutterCutterClass = "cluttercutter_ep1";

	/// <summary>
	/// The spawn menu folder for everything that derives from one of the engine's base classes.
	/// </summary>
	static string ClassFolder( string baseClass ) => baseClass switch
	{
		"camanbase" => "characters",
		"caanimalbase" or "animal_base_f" => "animals",
		"car" or "tank" or "motorcycle" or "air" or "ship" => "vehicles",
		"thing" or "misc_thing_nointeractive" or "staticship" => "props",
		"housebase" or "house" => "buildings",
		_ => null
	};

	/// <summary>
	/// What a class has gathered from itself and its bases by the point its lineage reaches
	/// the engine base class that decides what kind of object it is.
	/// </summary>
	readonly record struct ResolvedClass( string Folder, string Model, object[] Selections, object[] Textures, float Scope );

	static bool TryResolve( VehicleClasses vehicles, string name, out ResolvedClass resolved )
	{
		string model = null;
		object[] selections = null, textures = null;
		float scope = -1;

		foreach ( var ancestor in vehicles.Hierarchy.Lineage( name ) )
		{
			model ??= vehicles.Models.GetValueOrDefault( ancestor );
			selections ??= vehicles.HiddenSelections.GetValueOrDefault( ancestor );
			textures ??= vehicles.HiddenTextures.GetValueOrDefault( ancestor );
			if ( scope < 0 )
				scope = vehicles.Scopes.GetValueOrDefault( ancestor, -1 );

			string baseClass = ancestor.ToLowerInvariant();
			if ( baseClass == ClutterCutterClass )
				break;

			if ( ClassFolder( baseClass ) is { } folder )
			{
				resolved = new( folder, model, selections, textures, scope );
				return true;
			}
		}

		resolved = default;
		return false;
	}

	void RegisterDefinitions( MountContext context, List<(string Path, ArchiveAsset Asset)> configs )
	{
		var vehicles = new VehicleClasses( Definitions, path => FindContent( path ) is not null );
		var ambient = new AmbientClasses();
		var effects = new EffectClasses();
		var envSounds = new EnvSoundClasses();
		var characterConfigs = Profile.CharacterConfigs.ToHashSet( StringComparer.OrdinalIgnoreCase );

		// Both executables provide engine defaults. Apply them before any base-game or expansion addons.
		foreach ( var (path, asset) in configs.OrderBy( entry => entry.Path == "bin/config.bin" ? 0 : 1 ) )
		{
			RvConfig config;
			try
			{
				config = RvConfig.Read( asset.Read() );
			}
			catch ( Exception e ) when ( e is InvalidDataException or IOException or FormatException )
			{
				Log.Warning( $"Skipping {path} in {asset.Archive}: {e.Message}" );
				continue;
			}

			Definitions.Moves.Add( config );
			Definitions.Worlds.Read( config );
			if ( characterConfigs.Contains( path ) )
				Definitions.Faces.Add( config );

			effects.Read( config );
			ambient.Read( config );
			envSounds.Read( config );
			vehicles.Read( config );
		}

		Definitions.EnvSounds = envSounds.Register( this, context );

		RegisterBlastEffects( context, effects );
		RegisterWreckSprites( context, effects );
		RegisterFootsteps( context, vehicles );

		ResolveEmptyModels( context, vehicles );
		RegisterVariants( context, vehicles );

		var animals = RegisterAmbientAnimals( context, ambient );
		RegisterClassModels( context, vehicles, animals );
		RegisterDrivableVehicles( context, vehicles );
	}

	/// <summary>
	/// Registers drivable four-wheel vehicles (DayZ, Arma 2/OA, Arma 3) as rigged models and spawnable
	/// Sandbox prefabs tagged "item" so they appear under Entities → Games in Sandbox's spawn menu.
	/// </summary>
	void RegisterDrivableVehicles( MountContext context, VehicleClasses vehicles )
	{
		bool isDayZ = Ident.Equals( "dayz", StringComparison.OrdinalIgnoreCase );
		bool isArma2 = Ident.Equals( "arma2", StringComparison.OrdinalIgnoreCase ) || Ident.Equals( "arma2oa", StringComparison.OrdinalIgnoreCase );
		bool isArma3 = Ident.Equals( "arma3", StringComparison.OrdinalIgnoreCase );
		if ( !isDayZ && !isArma2 && !isArma3 )
			return;

		var registeredModels = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
		var registeredSounds = new Dictionary<string, string>( StringComparer.OrdinalIgnoreCase );

		string RegisterVehicleSound( MountContext ctx, string soundPath, bool loop, float volume = 0.85f, float distance = 60f )
		{
			if ( string.IsNullOrEmpty( soundPath ) )
				return null;

			string key = $"{(loop ? "loop" : "one")}/{soundPath}";
			if ( registeredSounds.TryGetValue( key, out var existing ) )
				return existing;

			if ( FindContent( soundPath ) is not { } asset )
				return null;

			string soundKey = $"vehicles/sounds/{(loop ? "loop_" : "")}{Path.ChangeExtension( soundPath, null ).Replace( '/', '_' )}";
			bool isWss = soundPath.EndsWith( ".wss", StringComparison.OrdinalIgnoreCase );
			if ( loop )
			{
				// ResourceType.Sound automatically appends .vsnd, so register without extension and load with .vsnd.
				ctx.Add( ResourceType.Sound, soundKey, isWss ? new WssLoopSoundLoader( asset ) : new VehicleLoopSoundLoader( asset ) );
				string eventKey = $"{soundKey}.sound";
				ctx.Add( ResourceType.GameResource, eventKey, new VehicleSoundEventLoader( $"mount://{Ident}/{soundKey}.vsnd", volume, distance ) );
				return registeredSounds[key] = $"mount://{Ident}/{eventKey}";
			}
			else
			{
				string eventKey = $"{soundKey}.sound";
				ctx.Add( ResourceType.GameResource, eventKey, new SoundEventLoader( [soundPath], volume, 1f, distance ) );
				return registeredSounds[key] = $"mount://{Ident}/{eventKey}";
			}
		}

		string FirstExisting( params string[] candidates ) =>
			candidates.FirstOrDefault( c => !string.IsNullOrEmpty( c ) && FindContent( c ) is not null );

		VehicleSoundSet ResolveVehicleSounds( MountContext ctx, string className, string model, RvConfig config )
		{
			if ( !isDayZ )
				return ResolveArmaVehicleSounds( ctx, model, config );

			string lower = className.ToLowerInvariant();
			string folder = lower.Contains( "truck_01" ) ? "truck_01"
				: lower.Contains( "offroad_02" ) ? "offroad_02"
				: "offroad";

			string prefix = folder switch
			{
				"truck_01" => "truck_01",
				"offroad_02" => "offroad_02",
				_ => "offroad"
			};

			string hornFolder = lower.Contains( "civiliansedan" ) ? "civiliansedan"
				: lower.Contains( "hatchback_02" ) ? "hatchback_02"
				: lower.Contains( "sedan_02" ) ? "sedan_02"
				: folder;

			string hornPrefix = hornFolder switch
			{
				"offroad" => "offroadhatchback",
				_ => hornFolder
			};

			string basePath = $"dz/sounds/vehicles/{folder}";
			string sharedCol = "dz/sounds/vehicles/shared/collisions";
			string colPrefix = folder == "offroad_02" ? "offroad_02" : "offroad";

			string hornPath = FirstExisting(
				$"dz/sounds/vehicles/{hornFolder}/{hornPrefix}_horn_loop.ogg",
				$"dz/sounds/vehicles/{hornFolder}/{hornPrefix}_horn_short.ogg",
				"dz/sounds/vehicles/civiliansedan/civiliansedan_horn_loop.ogg" );

			return new VehicleSoundSet(
				Start: RegisterVehicleSound( ctx, FirstExisting( $"{basePath}/engine_start.ogg", "dz/sounds/vehicles/offroad/engine_start.ogg" ), loop: false, 0.9f, 50f ),
				Stop: RegisterVehicleSound( ctx, FirstExisting( $"{basePath}/engine_stop.ogg", "dz/sounds/vehicles/offroad/engine_stop.ogg" ), loop: false, 0.9f, 50f ),
				Idle: RegisterVehicleSound( ctx, FirstExisting( $"{basePath}/{prefix}_engine_ext_rpm0.ogg", "dz/sounds/vehicles/offroad/offroad_engine_ext_rpm0.ogg" ), loop: true, 0.7f, 65f ),
				Rpm1: RegisterVehicleSound( ctx, FirstExisting( $"{basePath}/{prefix}_engine_ext_rpm1.ogg", "dz/sounds/vehicles/offroad/offroad_engine_ext_rpm1.ogg" ), loop: true, 0.78f, 80f ),
				Rpm2: RegisterVehicleSound( ctx, FirstExisting( $"{basePath}/{prefix}_engine_ext_rpm2.ogg", "dz/sounds/vehicles/offroad/offroad_engine_ext_rpm2.ogg" ), loop: true, 0.82f, 90f ),
				Rpm3: RegisterVehicleSound( ctx, FirstExisting( $"{basePath}/{prefix}_engine_ext_rpm3.ogg", "dz/sounds/vehicles/offroad/offroad_engine_ext_rpm3.ogg" ), loop: true, 0.86f, 100f ),
				Rpm4: RegisterVehicleSound( ctx, FirstExisting( $"{basePath}/{prefix}_engine_ext_rpm4.ogg", $"{basePath}/{prefix}_engine_ext_rpm3.ogg", "dz/sounds/vehicles/offroad/offroad_engine_ext_rpm4.ogg" ), loop: true, 0.9f, 110f ),
				Rpm5: RegisterVehicleSound( ctx, FirstExisting( $"{basePath}/{prefix}_engine_ext_rpm5.ogg", $"{basePath}/{prefix}_engine_ext_rpm4.ogg", "dz/sounds/vehicles/offroad/offroad_engine_ext_rpm5.ogg" ), loop: true, 0.95f, 120f ),
				OffloadLow: RegisterVehicleSound( ctx, FirstExisting( $"{basePath}/{prefix}_engine_ext_offload_rpm1.ogg", "dz/sounds/vehicles/offroad/offroad_engine_ext_offload_rpm1.ogg" ), loop: true, 0.75f, 75f ),
				OffloadHigh: RegisterVehicleSound( ctx, FirstExisting( $"{basePath}/{prefix}_engine_ext_offload_rpm3.ogg", $"{basePath}/{prefix}_engine_ext_offload_rpm2.ogg", "dz/sounds/vehicles/offroad/offroad_engine_ext_offload_rpm3.ogg" ), loop: true, 0.8f, 85f ),
				Horn: RegisterVehicleSound( ctx, hornPath, loop: true, 0.9f, 110f ),
				CrashLight: RegisterVehicleSound( ctx, FirstExisting( $"{sharedCol}/{colPrefix}_hit_debris_1.ogg", $"{sharedCol}/offroad_hit_debris_1.ogg" ), loop: false, 0.85f, 65f ),
				CrashMedium: RegisterVehicleSound( ctx, FirstExisting( $"{sharedCol}/{colPrefix}_hit_debris_heavy_1.ogg", $"{sharedCol}/offroad_hit_debris_heavy_1.ogg" ), loop: false, 0.95f, 75f ),
				CrashHeavy: RegisterVehicleSound( ctx, FirstExisting( $"{sharedCol}/{colPrefix}_hit_heavy_1.ogg", $"{sharedCol}/offroad_hit_heavy_1.ogg" ), loop: false, 1.0f, 95f ),
				Suspension: RegisterVehicleSound( ctx, FirstExisting( $"{sharedCol}/{colPrefix}_damper_metal_1.ogg", $"{sharedCol}/offroad_damper_metal_1.ogg" ), loop: false, 0.65f, 45f ),
				Skid: RegisterVehicleSound( ctx, FirstExisting( $"dz/sounds/vehicles/shared/tires/{colPrefix}_skid_dirt_ext.ogg", "dz/sounds/vehicles/shared/tires/offroad_skid_dirt_ext.ogg" ), loop: true, 0.65f, 65f ),
				LightOn: RegisterVehicleSound( ctx, FirstExisting( "dz/sounds/vehicles/shared/lights/lights_1.ogg" ), loop: false, 0.7f, 20f ),
				LightOff: RegisterVehicleSound( ctx, FirstExisting( "dz/sounds/vehicles/shared/lights/lights_2.ogg" ), loop: false, 0.7f, 20f ) );
		}

		VehicleSoundSet ResolveArmaVehicleSounds( MountContext ctx, string model, RvConfig config )
		{
			if ( isArma3 )
			{
				var parts = model.Split( '/' );
				string family = parts[^2].ToLowerInvariant();
				string Sample( string vehicleFamily, string band ) =>
					$"a3/sounds_f/vehicles2/soft/{vehicleFamily}/{vehicleFamily}_engine_ext_{band}.wss";
				if ( FindContent( Sample( family, "rpm0" ) ) is null )
					family = family.StartsWith( "truck" ) ? "truck_01" : family.StartsWith( "mrap" ) ? "mrap_01" : "offroad_01";

				string Engine( MountContext context, string band, bool loop, float volume, float distance ) =>
					RegisterVehicleSound( context, Sample( family, band ), loop, volume, distance );
				string horn = family.StartsWith( "truck" ) ? "truck_horn_1" : "car_horn_1";
				return new VehicleSoundSet(
					Start: Engine( ctx, "start", false, 0.85f, 50f ), Stop: Engine( ctx, "stop", false, 0.85f, 50f ),
					Idle: Engine( ctx, "rpm0", true, 0.72f, 65f ), Rpm1: Engine( ctx, "rpm1", true, 0.78f, 80f ),
					Rpm2: Engine( ctx, "rpm2", true, 0.82f, 90f ), Rpm3: Engine( ctx, "rpm3", true, 0.86f, 100f ),
					Rpm4: Engine( ctx, "rpm4", true, 0.9f, 110f ), Rpm5: Engine( ctx, "rpm5", true, 0.94f, 120f ),
					OffloadLow: null, OffloadHigh: null,
					Horn: RegisterVehicleSound( ctx, $"a3/sounds_f/weapons/horns/{horn}.wss", true, 0.9f, 110f ),
					CrashLight: null, CrashMedium: null, CrashHeavy: null, Suspension: null, Skid: null, LightOn: null, LightOff: null );
			}

			var motor = config.Classes.GetValueOrDefault( "Sounds" );
			string SamplePath( object[] sample )
			{
				if ( sample?.FirstOrDefault() is not string file || string.IsNullOrWhiteSpace( file ) )
					return null;
				string path = SoundPath( file );
				return FindContent( path ) is not null ? path : null;
			}
			string LoopPath( string name ) => SamplePath( motor?.Classes.GetValueOrDefault( name )?.OptionalArray( "sound" ) );
			const string humvee = "ca/sounds/vehicles/wheeled/hmmwv/ext/";
			string low = LoopPath( "Engine" ) ?? LoopPath( "EngineLowOut" ) ?? SamplePath( config.OptionalArray( "soundEngine" ) );
			string idle = LoopPath( "IdleOut" ) ?? low ?? humvee + "idle_2.wss";
			string high = LoopPath( "EngineHighOut" ) ?? low ?? humvee + "engine_loop_high_1b.wss";
			return new VehicleSoundSet(
				Start: RegisterVehicleSound( ctx, SamplePath( config.OptionalArray( "soundEngineOnExt" ) ) ?? humvee + "engine_on1.wss", false, 0.85f, 50f ),
				Stop: RegisterVehicleSound( ctx, SamplePath( config.OptionalArray( "soundEngineOffExt" ) ) ?? humvee + "engine_off2.wss", false, 0.85f, 50f ),
				Idle: RegisterVehicleSound( ctx, idle, true, 0.72f, 65f ),
				Rpm1: RegisterVehicleSound( ctx, low ?? idle, true, 0.78f, 80f ),
				Rpm2: null, Rpm3: RegisterVehicleSound( ctx, high, true, 0.86f, 100f ), Rpm4: null, Rpm5: null,
				OffloadLow: null, OffloadHigh: null, Horn: RegisterVehicleSound( ctx, humvee + "horn.wss", true, 0.9f, 110f ),
				CrashLight: null, CrashMedium: null, CrashHeavy: null, Suspension: null, Skid: null, LightOn: null, LightOff: null );
		}

		// Collect every concrete wheeled vehicle class, resolving the model it inherits from its bases.
		foreach ( var name in vehicles.Scopes.Keys.Union( vehicles.Models.Keys, StringComparer.OrdinalIgnoreCase ).ToArray() )
		{
			string model = vehicles.Hierarchy.Inherited( vehicles.Models, name );
			if ( string.IsNullOrEmpty( model ) )
				continue;

			bool match = isDayZ ? model.StartsWith( "dz/vehicles/wheeled/", StringComparison.OrdinalIgnoreCase )
				: isArma2 ? model.StartsWith( "ca/wheeled", StringComparison.OrdinalIgnoreCase )
				: model.StartsWith( "a3/soft_f", StringComparison.OrdinalIgnoreCase );
			bool armor = isArma2 && model.StartsWith( "ca/tracked", StringComparison.OrdinalIgnoreCase )
				|| isArma3 && model.StartsWith( "a3/armor_f", StringComparison.OrdinalIgnoreCase );
			bool helicopter = isArma3 && vehicles.Hierarchy.Lineage( name ).Any( c => c.Equals( "Helicopter", StringComparison.OrdinalIgnoreCase ) );
			if ( !helicopter && !match && !(armor && vehicles.Hierarchy.Lineage( name ).Any( c => c.Equals( "Car", StringComparison.OrdinalIgnoreCase ) )) )
				continue;

			string lowerName = name.ToLowerInvariant();
			if ( lowerName.Contains( "wreck" ) || lowerName.Contains( "ruined" ) || lowerName.Contains( "debug" ) || lowerName.Contains( "base" ) || lowerName.Contains( "ugv" )
				|| lowerName.Contains( "bicycle" ) || lowerName.Contains( "moto" ) || lowerName.Contains( "tractor" ) || lowerName.Contains( "kart" ) )
				continue;

			string lowerModel = model.ToLowerInvariant();
			if ( lowerModel.Contains( "/proxy/" ) || lowerModel.Contains( "/wreck/" ) || lowerModel.Contains( "wreck" ) || lowerModel.Contains( "bicycle" ) || lowerModel.Contains( "motorcycle" )
				|| lowerModel.Contains( "kart" ) )
				continue;

			float scope = vehicles.Hierarchy.Inherited( vehicles.Scopes, name );
			if ( scope < 2 )
				continue;

			var config = vehicles.DrivingConfig( name );
			if ( config.Text( "simulation" )?.StartsWith( "tank", StringComparison.OrdinalIgnoreCase ) == true
				|| vehicles.Hierarchy.Lineage( name ).Any( c => c.Equals( "Tank", StringComparison.OrdinalIgnoreCase ) ) )
				continue;

			// Helicopter variants may share a P3D but have different flight coefficients and skins.
			if ( !helicopter && !registeredModels.Add( model ) )
				continue;

			if ( FindContent( model ) is not { } p3dAsset )
				continue;

			if ( helicopter && config.Number( "isUav", 0 ) != 0 ) continue;
			string displayName = vehicles.Hierarchy.Inherited( vehicles.DisplayNames, name );

			Dictionary<string, string> skins = null;
			var selections = vehicles.Hierarchy.Inherited( vehicles.HiddenSelections, name );
			var textures = vehicles.Hierarchy.Inherited( vehicles.HiddenTextures, name );
			if ( selections is { Length: > 0 } && textures is { Length: > 0 } )
			{
				skins = new Dictionary<string, string>( StringComparer.OrdinalIgnoreCase );
				for ( int i = 0; i < selections.Length && i < textures.Length; i++ )
				{
					if ( selections[i] is string sel && textures[i] is string tex && tex.Length > 0 && !tex.StartsWith( '#' ) )
					{
						var norm = RvUtility.NormalizePath( tex );
						if ( Find( norm ) is not null )
							skins[sel] = norm;
					}
				}
			}

			var drivable = DrivableVehicle.FromConfig( name, displayName, model, config, skins );
			if ( helicopter )
			{
				drivable.FlightConfig = config;
				string FlightSound( MountContext ctx, object[] sample, bool loop )
				{
					if ( sample?.FirstOrDefault() is not string file ) return null;
					return RegisterVehicleSound( ctx, SoundPath( file ), loop, sample.Length > 1 ? RvConfig.ToNumber( sample[1], 1 ) : 1,
						sample.Length > 3 ? RvConfig.ToNumber( sample[3], 400 ) : 400 );
				}
				var motor = config.Classes.GetValueOrDefault( "Sounds" );
				drivable.EngineSound = FlightSound( context, motor?.Classes.GetValueOrDefault( "EngineExt" )?.OptionalArray( "sound" ), true );
				drivable.RotorSound = FlightSound( context, motor?.Classes.GetValueOrDefault( "RotorExt" )?.OptionalArray( "sound" ), true );
				drivable.EngineStartSound = FlightSound( context, config.OptionalArray( "soundEngineOnExt" ), false );
				drivable.EngineStopSound = FlightSound( context, config.OptionalArray( "soundEngineOffExt" ), false );
			}
			else drivable.Sounds = ResolveVehicleSounds( context, name, model, config );
			Definitions.DrivableVehicles[name] = drivable;

			string key = name.ToLowerInvariant();
			string vehicleModelKey = $"vehicles/models/{key}";
			var modelLoader = new VehicleModelLoader( p3dAsset, drivable );
			context.Add( ResourceType.Model, vehicleModelKey, modelLoader );

			var prefabLoader = new VehiclePrefabLoader( drivable, modelLoader, $"mount://{Ident}/{vehicleModelKey}.vmdl" );
			prefabLoader.Tags.Add( "item" );
			context.Add( ResourceType.PrefabFile, $"entities/vehicles/{key}.prefab", prefabLoader );
		}
	}

	sealed class VehicleLoopSoundLoader( ArchiveAsset asset ) : ResourceLoader<RvGameMount>
	{
		protected override object Load() => SoundFile.FromOgg( Path, asset.Read(), new SoundFile.LoadOptions { Loop = true } );
	}

	sealed class WssLoopSoundLoader( ArchiveAsset asset ) : ResourceLoader<RvGameMount>
	{
		protected override object Load()
		{
			var sound = WssSound.Decode( asset.Read(), Path );
			var options = new SoundFile.PcmOptions { Channels = sound.Channels, Rate = sound.Rate, Bits = sound.Bits, Loop = true };
			return SoundFile.FromPcm( Path, sound.Pcm, options );
		}
	}

	sealed class VehicleSoundEventLoader( string samplePath, float volume, float distance ) : ResourceLoader<RvGameMount>
	{
		protected override object Load() => new SoundEvent
		{
			Sounds = [SoundFile.Load( samplePath )],
			Volume = volume,
			Distance = distance * RvUtility.Inches,
			DistanceAttenuation = true
		};
	}

	void RegisterBlastEffects( MountContext context, EffectClasses effects )
	{
		var sounds = effects.BlastSounds;
		if ( !sounds.ContainsKey( "HelicopterExploSmall" ) && sounds.TryGetValue( "ShellBase", out var shell ) )
			sounds["HelicopterExploSmall"] = shell;

		sounds.Remove( "ShellBase" );

		foreach ( var (type, sample) in sounds )
			RegisterSound( context, $"effects/sounds/{type.ToLowerInvariant()}.sound", sample, requireContent: false );

		var sprites = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
		foreach ( var explosion in effects.Explosions.Values )
		{
			foreach ( var source in explosion.Classes.Values )
			{
				if ( source.Text( "type" ) is not { } type || !effects.BlastClouds.TryGetValue( type, out var cloud ) )
					continue;

				// Debris thrown as models has no sprite sheet.
				if ( cloud.Text( "particleType" ) == "SpaceObject" && cloud.Text( "particleShape" ) is { Length: > 0 } )
					continue;

				if ( RvCloudlet.Read( cloud, source.Number( "intensity", 1 ), source.Number( "interval", 1 ) ) is { Interval: > 0 } && sprites.Add( type ) )
					ParticleSpriteLoader.Register( this, context, cloud, $"effects/blast/{type.ToLowerInvariant()}.sprite" );
			}
		}

		if ( Profile.EffectAtlas is { } atlas )
		{
			ParticleSpriteLoader.Register( this, context, atlas, 16, 12, 13, false, "effects/aircraft_wave.sprite" );
			ParticleSpriteLoader.Register( this, context, atlas, 16, 13, 6, false, "effects/aircraft_splash.sprite" );
		}
	}

	void RegisterWreckSprites( MountContext context, EffectClasses effects )
	{
		foreach ( var (type, sprite) in EffectClasses.WreckLayers )
			ParticleSpriteLoader.Register( this, context, effects.WreckClouds.GetValueOrDefault( type ), $"effects/{sprite}.sprite" );
	}

	void RegisterFootsteps( MountContext context, VehicleClasses vehicles )
	{
		foreach ( var (environment, sounds) in vehicles.Footsteps )
			FootstepSurfaceLoader.Register( this, context, environment.ToLowerInvariant(), sounds.ArrayValue( environment ) );
	}

	/// <summary>
	/// Some CorePatch vehicle classes reference a zero-byte P3D. Resolve its visual model
	/// from the configured parent while retaining the path used by placements.
	/// </summary>
	void ResolveEmptyModels( MountContext context, VehicleClasses vehicles )
	{
		foreach ( var (name, model) in vehicles.Models )
		{
			if ( Find( model ) is not { IsEmpty: true } )
				continue;

			foreach ( var ancestor in vehicles.Hierarchy.Ancestors( name ) )
			{
				if ( !vehicles.Models.TryGetValue( ancestor, out var inherited ) || FindContent( inherited ) is not { } asset )
					continue;

				assets[model] = asset;
				context.Add( ResourceType.Model, model, new ModelLoader( asset, model ) { Flags = asset.ModelFlags } );
				break;
			}
		}
	}

	/// <summary>
	/// A class that reskins its model through hidden selections, or adds a backpack, becomes its own model.
	/// </summary>
	void RegisterVariants( MountContext context, VehicleClasses vehicles )
	{
		var hierarchy = vehicles.Hierarchy;

		foreach ( var name in hierarchy.Parents.Keys.Union( vehicles.HiddenTextures.Keys, StringComparer.OrdinalIgnoreCase ) )
		{
			if ( !TryResolve( vehicles, name, out var resolved ) )
				continue;

			// Only classes the original game lists publicly.
			if ( resolved.Scope != 2 || resolved.Model is null || FindContent( resolved.Model ) is not { } asset )
				continue;

			string backpack = null;
			if ( resolved.Folder == "characters" && hierarchy.Inherited( vehicles.Backpacks, name ) is { Length: > 0 } backpackClass )
			{
				string model = hierarchy.Inherited( vehicles.Models, backpackClass );
				if ( model is not null && FindContent( model ) is not null )
					backpack = model;
			}

			var overrides = ReadTextureOverrides( resolved.Selections, resolved.Textures );
			if ( overrides.Count == 0 && backpack is null )
				continue;

			var path = $"{resolved.Folder}/variants/{name.ToLowerInvariant()}";
			var options = new ModelOptions { TextureOverrides = overrides, Backpack = backpack };
			context.Add( ResourceType.Model, path, new ModelLoader( asset, resolved.Model, options ) { Flags = asset.ModelFlags } );
			RegisterModelMetadata( context, vehicles, path, resolved.Model, resolved.Folder, name, overrides );
		}
	}

	/// <summary>
	/// Pairs hiddenSelections with hiddenSelectionsTextures, keeping the textures that exist.
	/// </summary>
	Dictionary<string, string> ReadTextureOverrides( object[] selections, object[] textures )
	{
		var overrides = new Dictionary<string, string>( StringComparer.OrdinalIgnoreCase );

		for ( int i = 0; i < Math.Min( selections?.Length ?? 0, textures?.Length ?? 0 ); i++ )
		{
			if ( selections[i] is not string selection || textures[i] is not string texture )
				continue;

			texture = RvUtility.NormalizePath( texture );

			// Where the game uses an empty entry as a placeholder, the selection keeps the model's own texture.
			if ( texture.Length == 0 && !Profile.EmptyTextureHides )
				continue;

			// An empty texture hides the selection, and procedural colours need no file.
			if ( texture.Length == 0 || (texture.StartsWith( '#' ) && texture.Contains( "color(", StringComparison.Ordinal )) )
			{
				overrides[selection] = texture;
				continue;
			}

			if ( !Path.HasExtension( texture ) )
				texture += ".paa";

			if ( Find( texture ) is not null )
				overrides[selection] = texture;
		}

		return overrides;
	}

	/// <summary>
	/// Record what a registered model needs beyond its mesh: health and, for vehicles, a model for
	/// each damage stage.
	/// </summary>
	void RegisterModelMetadata( MountContext context, VehicleClasses vehicles, string path, string model, string folder, string name,
		Dictionary<string, string> overrides = null )
	{
		float health = vehicles.InheritedArmor( name );
		if ( folder is "vehicles" or "props" && health > 0 && float.IsFinite( health ) )
			Definitions.PropHealth[path] = health;

		if ( folder != "vehicles" )
			return;

		var materials = vehicles.InheritedDamageMaterials( name );
		var textures = vehicles.InheritedDamageTextures( name );

		for ( int stage = 1; stage <= 2; stage++ )
		{
			var damage = new RvDamageMaterials( this, materials, textures, stage );
			if ( !damage.HasReplacements )
				continue;

			var asset = Find( model );
			context.Add( ResourceType.Model, $"damage/{name.ToLowerInvariant()}/{path}/{stage}",
				new ModelLoader( asset, model, new() { TextureOverrides = overrides, Damage = damage } ) { Flags = asset.ModelFlags } );
		}
	}

	/// <summary>
	/// Registers the birds and insects, returning the models they use.
	/// </summary>
	HashSet<string> RegisterAmbientAnimals( MountContext context, AmbientClasses ambient )
	{
		var models = new HashSet<string>();
		var calls = RegisterAnimalSounds( context, ambient.Calls, "calls" );
		var wings = RegisterAnimalSounds( context, ambient.FlightSounds, "flight" );

		foreach ( var (name, model) in ambient.Models )
		{
			if ( FindContent( model ) is null )
				continue;

			float speed = ambient.Speeds.GetValueOrDefault( name );
			float height = ambient.Heights.GetValueOrDefault( name );
			string moves = ambient.MoveSets.GetValueOrDefault( name );
			string flightOwner = ambient.FlightSounds.ContainsKey( name ) ? name : null;
			string callOwner = ambient.Calls.ContainsKey( name ) ? name : null;

			foreach ( var ancestor in ambient.Hierarchy.Ancestors( name ) )
			{
				if ( speed <= 0 )
					speed = ambient.Speeds.GetValueOrDefault( ancestor );
				if ( height <= 0 )
					height = ambient.Heights.GetValueOrDefault( ancestor );

				moves ??= ambient.MoveSets.GetValueOrDefault( ancestor );
				if ( flightOwner is null && ambient.FlightSounds.ContainsKey( ancestor ) )
					flightOwner = ancestor;
				if ( callOwner is null && ambient.Calls.ContainsKey( ancestor ) )
					callOwner = ancestor;

				bool insect = ancestor.Equals( "Insect", StringComparison.OrdinalIgnoreCase );
				if ( !insect && !ancestor.Equals( "Bird", StringComparison.OrdinalIgnoreCase ) )
					continue;

				Definitions.AnimalModels.Add( model );
				if ( height > 0 )
				{
					// Birds glide at a fixed pace. Only insects use their configured top speed.
					Definitions.FlyingAnimals[name] = new( model, height, insect ? speed : 12, moves,
						calls.GetValueOrDefault( callOwner ?? "" ), wings.GetValueOrDefault( flightOwner ?? "" ) );
				}

				models.Add( model );
				break;
			}
		}

		return models;
	}

	Dictionary<string, string> RegisterAnimalSounds( MountContext context, Dictionary<string, object[]> samples, string folder )
	{
		var sounds = new Dictionary<string, string>( StringComparer.OrdinalIgnoreCase );

		foreach ( var (name, sample) in samples )
		{
			if ( RegisterSound( context, $"animals/{folder}/{name.ToLowerInvariant()}.sound", sample, requireContent: true ) is { } sound )
				sounds[name] = sound;
		}

		return sounds;
	}

	/// <summary>
	/// Every model a config class names gets its class data, unless an ambient animal already claimed it.
	/// </summary>
	void RegisterClassModels( MountContext context, VehicleClasses vehicles, HashSet<string> registered )
	{
		foreach ( var (name, model) in vehicles.Models )
		{
			if ( FindContent( model ) is null || registered.Contains( model ) )
				continue;

			if ( !TryResolve( vehicles, name, out var resolved ) )
				continue;

			if ( resolved.Folder == "animals" )
				Definitions.AnimalModels.Add( model );

			if ( resolved.Folder == "buildings" )
				Definitions.Buildings[model] = ReadBuilding( vehicles, name );

			RegisterModelMetadata( context, vehicles, model, model, resolved.Folder, name );
			registered.Add( model );
		}
	}

	BuildingDefinition ReadBuilding( VehicleClasses vehicles, string name )
	{
		var hierarchy = vehicles.Hierarchy;
		var materials = vehicles.InheritedDamageMaterials( name );
		var textures = vehicles.InheritedDamageTextures( name );

		string ruin = hierarchy.Inherited( vehicles.Ruins, name );
		var facade = new RvDamageMaterials( this, materials, textures, 1 );

		// Other destruction types (trees, tents, walls) fall over without swapping materials.
		RvDamageMaterials destroyed = null;
		if ( hierarchy.Inherited( vehicles.DestructionTypes, name ) is null or "destructdefault" or "destructbuilding" )
			destroyed = new RvDamageMaterials( this, materials, textures, 2 );

		return new BuildingDefinition( vehicles.InheritedArmor( name ) is > 0 and var armor ? armor : 100 )
		{
			Ruin = ruin is not null && FindContent( ruin ) is not null ? ruin : null,
			CollapseMotion = hierarchy.Inherited( vehicles.CollapseMotions, name ),
			DustTypes = vehicles.InheritedDustTypes( name ),
			FacadeDamage = facade.HasReplacements ? facade : null,
			DestroyedFacade = destroyed is { HasReplacements: true } ? destroyed : null
		};
	}
}
