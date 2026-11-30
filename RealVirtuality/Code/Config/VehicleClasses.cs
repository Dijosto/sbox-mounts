namespace RealVirtuality;

/// <summary>
/// CfgVehicles fields from every addon, by class name. Later addons overwrite single fields
/// of a class, so nothing here is resolved through the hierarchy until all configs are read.
/// </summary>
internal sealed class VehicleClasses( GameDefinitions definitions, Func<string, bool> hasContent )
{
	/// <summary>
	/// Buildings can add up to four dust layers on top of the shared house smoke.
	/// </summary>
	static readonly string[] ExtraDustSlots = ["Smoke2", "Smoke3", "Smoke4", "Smoke5"];

	public ClassHierarchy Hierarchy { get; } = new();
	public Dictionary<string, string> Models { get; } = new( StringComparer.OrdinalIgnoreCase );
	public Dictionary<string, string> DisplayNames { get; } = new( StringComparer.OrdinalIgnoreCase );
	readonly Dictionary<string, RvConfig> driving = new( StringComparer.OrdinalIgnoreCase );
	public Dictionary<string, float> Scopes { get; } = new( StringComparer.OrdinalIgnoreCase );
	public Dictionary<string, float> Armor { get; } = new( StringComparer.OrdinalIgnoreCase );
	public Dictionary<string, string> Backpacks { get; } = new( StringComparer.OrdinalIgnoreCase );
	public Dictionary<string, object[]> HiddenSelections { get; } = new( StringComparer.OrdinalIgnoreCase );
	public Dictionary<string, object[]> HiddenTextures { get; } = new( StringComparer.OrdinalIgnoreCase );
	public Dictionary<string, object[]> DamageMaterials { get; } = new( StringComparer.OrdinalIgnoreCase );
	public Dictionary<string, object[]> DamageTextures { get; } = new( StringComparer.OrdinalIgnoreCase );
	public Dictionary<string, string> DestructionTypes { get; } = new( StringComparer.OrdinalIgnoreCase );
	public Dictionary<string, string> DestructionSounds { get; } = new( StringComparer.OrdinalIgnoreCase );
	public Dictionary<string, string> SoundSockets { get; } = new( StringComparer.OrdinalIgnoreCase );
	public Dictionary<string, string> CollapseMotions { get; } = new( StringComparer.OrdinalIgnoreCase );
	public Dictionary<string, string> Ruins { get; } = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>
	/// Cloudlet type by class, for each of <see cref="ExtraDustSlots"/>.
	/// </summary>
	public Dictionary<string, Dictionary<string, string>> ExtraDust { get; } =
		ExtraDustSlots.ToDictionary( slot => slot, _ => new Dictionary<string, string>( StringComparer.OrdinalIgnoreCase ) );

	/// <summary>
	/// The soldier's footstep samples, by sound environment.
	/// </summary>
	public Dictionary<string, RvConfig> Footsteps { get; } = new( StringComparer.OrdinalIgnoreCase );

	public string HouseDustSocket { get; private set; }
	public float HouseDustIntensity { get; private set; } = 0.15f;
	public float HouseDustInterval { get; private set; } = 1;

	public RvConfig DrivingConfig( string name )
	{
		var result = new RvConfig();
		foreach ( var ancestor in Hierarchy.Lineage( name ).Reverse() )
			if ( driving.TryGetValue( ancestor, out var config ) )
				result.Overlay( config );
		return result;
	}

	public float InheritedArmor( string name ) => Hierarchy.Inherited( Armor, name );
	public object[] InheritedDamageMaterials( string name ) => Hierarchy.Inherited( DamageMaterials, name ) ?? [];
	public object[] InheritedDamageTextures( string name ) => Hierarchy.Inherited( DamageTextures, name ) ?? [];

	/// <summary>
	/// The extra dust cloudlets a class ends up with, after inheritance.
	/// </summary>
	public string[] InheritedDustTypes( string name ) =>
		ExtraDust.Values.Select( classes => Hierarchy.Inherited( classes, name ) ).OfType<string>().ToArray();

	public void Read( RvConfig config )
	{
		if ( !config.Classes.TryGetValue( "CfgVehicles", out var vehicles ) )
			return;

		if ( vehicles.Classes.TryGetValue( "CAManBase", out var man ) && man.Classes.TryGetValue( "SoundEnvironExt", out var sounds ) )
		{
			foreach ( var environment in sounds.FieldNames )
				Footsteps[environment] = sounds;
		}

		foreach ( var (name, definition) in vehicles.Classes )
			ReadClass( name, definition );
	}

	void ReadClass( string name, RvConfig definition )
	{
		if ( definition.Text( "destrType" ) is { } type )
			DestructionTypes[name] = type.ToLowerInvariant();
		else if ( definition.Number( "destrType", -1 ) is var code && code >= 0 )
			DestructionTypes[name] = code switch { 1 => "destructbuilding", 6 => "destructdefault", _ => "other" };

		if ( definition.Classes.TryGetValue( "Damage", out var damage ) )
		{
			if ( damage.OptionalArray( "mat" ) is { } materials )
				DamageMaterials[name] = materials;

			if ( damage.OptionalArray( "tex" ) is { } textures )
				DamageTextures[name] = textures;
		}

		if ( definition.Text( "backpack" ) is { } backpack )
			Backpacks[name] = backpack;

		if ( definition.Classes.TryGetValue( "DestructionEffects", out var effects ) )
			ReadDestructionEffects( name, effects );

		if ( definition.Classes.TryGetValue( "Destruction", out var collapse ) && collapse.OptionalArray( "animations" ) is { } animations )
		{
			CollapseMotions[name] = animations.OfType<object[]>()
				.Select( animation => animation.FirstOrDefault() as string )
				.OfType<string>()
				.Select( RvUtility.NormalizePath )
				.FirstOrDefault( hasContent );
		}

		if ( definition.OptionalArray( "hiddenSelections" ) is { } selections )
			HiddenSelections[name] = selections;

		if ( definition.OptionalArray( "hiddenSelectionsTextures" ) is { } skins )
			HiddenTextures[name] = skins;

		if ( definition.Number( "armor", -1 ) is var health && health > 0 )
			Armor[name] = health;

		if ( definition.Number( "scope", -1 ) is var scope && scope >= 0 )
			Scopes[name] = scope;

		if ( !string.IsNullOrEmpty( definition.Parent ) )
			Hierarchy.Parents[name] = definition.Parent;

		if ( definition.Text( "displayName" ) is { Length: > 0 } displayName )
			DisplayNames[name] = displayName;

		var tuning = definition.DrivingFields();
		if ( tuning.FieldNames.Any() || tuning.Classes.Count > 0 )
		{
			if ( !driving.TryGetValue( name, out var existing ) )
				driving[name] = existing = new();
			existing.Overlay( tuning );
		}

		if ( definition.Text( "model" ) is { Length: > 0 } model )
			Models[name] = RvUtility.ModelPath( model );
	}

	void ReadDestructionEffects( string name, RvConfig effects )
	{
		// A class that doesn't inherit its effects clears whatever its bases declared. An addon
		// patching the same class only adds to it, so what an earlier addon set on it stays.
		bool replacesBase = string.IsNullOrEmpty( effects.Parent );

		foreach ( var (slot, classes) in ExtraDust )
		{
			if ( effects.Classes.TryGetValue( slot, out var entry ) && entry.Text( "type" ) is { } cloud )
				classes[name] = cloud.StartsWith( "HouseDestr", StringComparison.OrdinalIgnoreCase ) ? cloud : null;
			else if ( replacesBase )
				classes.TryAdd( name, null );
		}

		if ( effects.Classes.TryGetValue( "Sound", out var sound ) )
		{
			if ( sound.Text( "type" ) is { } soundType )
				DestructionSounds[name] = soundType;

			if ( sound.Text( "position" ) is { } socket )
			{
				SoundSockets[name] = socket.ToLowerInvariant();
				if ( socket.Length > 0 )
					definitions.DestructionSockets.Add( socket );
			}
		}
		else if ( replacesBase )
		{
			DestructionSounds.TryAdd( name, null );
			SoundSockets.TryAdd( name, null );
		}

		if ( name.Equals( "House", StringComparison.OrdinalIgnoreCase ) && effects.Classes.TryGetValue( "Smoke1", out var smoke ) )
		{
			HouseDustSocket = smoke.Text( "position" )?.ToLowerInvariant() ?? HouseDustSocket;
			HouseDustIntensity = smoke.Number( "intensity", HouseDustIntensity );
			HouseDustInterval = smoke.Number( "interval", HouseDustInterval );
		}

		var ruin = effects.Classes.Values.FirstOrDefault( effect =>
			string.Equals( effect.Text( "simulation" ), "ruin", StringComparison.OrdinalIgnoreCase ) );

		if ( ruin?.Text( "type" ) is { Length: > 0 } ruinModel )
			Ruins[name] = RvUtility.ModelPath( ruinModel );
		else if ( replacesBase )
			Ruins.TryAdd( name, null );
	}
}
