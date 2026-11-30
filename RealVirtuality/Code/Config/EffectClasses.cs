namespace RealVirtuality;

/// <summary>
/// The particle, explosion and sound effect classes that destruction uses, gathered from every addon.
/// </summary>
internal sealed class EffectClasses
{
	static readonly string[] ExplosionEffects = ["VehicleExplosionEffects", "HelicopterExplosionEffects", "HelicopterExplosionEffects2"];
	static readonly string[] BlastAmmo = ["FuelExplosion", "ShellBase", "HelicopterExploSmall", "HelicopterExploBig"];
	static readonly string[] BlastCloudlets =
	[
		"VehExplosionParticles", "FireBallBright", "VehExpSmoke", "VehExpSmoke2", "ObjectDestructionShards",
		"ObjectDestructionShardsStatic", "HeliDestructionShards2", "HeliDestructionShards1", "ExplosionParticles", "CloudMedDark"
	];

	/// <summary>
	/// Cloudlets that burn on a wreck, and the sprite each one is registered as.
	/// </summary>
	public static readonly (string Type, string Sprite)[] WreckLayers =
	[
		("ObjectDestructionFire1", "vehicle_destruction_fire"),
		("ObjectDestructionSmoke", "vehicle_destruction_smoke"),
		("ObjectDestructionFire2", "vehicle_destruction_fire2"),
		("ObjectDestructionSmoke1_2", "vehicle_destruction_smoke2")
	];

	/// <summary>
	/// Explosion effect classes, each a list of particle sources.
	/// </summary>
	public Dictionary<string, RvConfig> Explosions { get; } = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>
	/// The cloudlets explosion sources refer to.
	/// </summary>
	public Dictionary<string, RvConfig> BlastClouds { get; } = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>
	/// CfgAmmo soundHit samples by ammo class.
	/// </summary>
	public Dictionary<string, object[]> BlastSounds { get; } = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>
	/// CfgSFX classes that list their samples.
	/// </summary>
	public Dictionary<string, RvConfig> SoundEffects { get; } = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>
	/// Every HouseDestr* cloudlet, for buildings that add their own dust.
	/// </summary>
	public Dictionary<string, RvConfig> HouseDustLayers { get; } = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>
	/// The cloudlets named in <see cref="WreckLayers"/>.
	/// </summary>
	public Dictionary<string, RvConfig> WreckClouds { get; } = new( StringComparer.OrdinalIgnoreCase );

	public RvConfig HouseDust { get; private set; }
	public RvConfig WallFragments { get; private set; }

	public void Read( RvConfig config )
	{
		foreach ( string key in ExplosionEffects )
		{
			if ( config.Classes.TryGetValue( key, out var effect ) && effect.Classes.ContainsKey( "Explosion1" ) )
				Explosions[key] = effect;
		}

		if ( config.Classes.TryGetValue( "CfgAmmo", out var ammo ) )
		{
			foreach ( string key in BlastAmmo )
			{
				if ( ammo.Classes.TryGetValue( key, out var entry ) && entry.OptionalArray( "soundHit" ) is { Length: >= 4 } hit )
					BlastSounds[key] = hit;
			}
		}

		if ( config.Classes.TryGetValue( "CfgSFX", out var effects ) )
		{
			foreach ( var (name, sound) in effects.Classes )
			{
				if ( sound.OptionalArray( "sounds" ) is not null )
					SoundEffects[name] = sound;
			}
		}

		if ( config.Classes.TryGetValue( "CfgCloudlets", out var clouds ) )
			ReadCloudlets( clouds );
	}

	void ReadCloudlets( RvConfig clouds )
	{
		static bool HasSize( RvConfig cloud ) => cloud.OptionalArray( "size" ) is not null;

		if ( clouds.Classes.TryGetValue( "HouseDestructionSmoke", out var dust ) && HasSize( dust ) )
			HouseDust = dust;

		if ( clouds.Classes.TryGetValue( "HousePartWall", out var wall ) && wall.Text( "particleShape" ) is not null )
			WallFragments = wall;

		foreach ( string key in BlastCloudlets )
		{
			if ( clouds.Classes.TryGetValue( key, out var cloud ) && HasSize( cloud ) )
				BlastClouds[key] = cloud;
		}

		foreach ( var (type, cloud) in clouds.Classes )
		{
			if ( type.StartsWith( "HouseDestr", StringComparison.OrdinalIgnoreCase ) && HasSize( cloud ) )
				HouseDustLayers[type] = cloud;
		}

		foreach ( var (type, _) in WreckLayers )
		{
			if ( clouds.Classes.TryGetValue( type, out var cloud ) && HasSize( cloud ) )
				WreckClouds[type] = cloud;
		}
	}
}
