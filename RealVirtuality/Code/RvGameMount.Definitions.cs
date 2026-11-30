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
