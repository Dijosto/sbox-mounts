namespace Cyberpunk2077;

/// <summary>
/// A weapon the mount provides: its id in mount paths, the game's resources it's made from, the prefix its Wwise events
/// share, and the component that makes it a sandbox weapon.
/// </summary>
internal sealed record WeaponDefinition( string Id, string Title, WeaponAssets Assets, string SoundPrefix, Func<GameObject, CyberpunkWeapon> Create )
{
	public string ViewModelPath => $"weapons/{Id}/view";
	public string WorldModelPath => $"weapons/{Id}/world";
	public string PrefabPath => $"weapons/{Id}";

	/// <summary>
	/// The weapon's Wwise event for an action, such as "fire_single" or "aim_enter".
	/// </summary>
	public string Sound( string action ) => $"{SoundPrefix}_{action}";

	public static string MountPath( string path, string extension ) => $"mount://{GameMount.MountIdent}/{path}.{extension}";
}

/// <summary>
/// The weapons the mount provides, registered as models and pickup prefabs the sandbox lists under weapons.
/// </summary>
internal static class WeaponCatalog
{
	public static readonly WeaponDefinition Unity = new( "unity", "Unity",
		new WeaponAssets( @"base\weapons\firearms\handgun\constitutional_unity\w_handgun__constitutional_unity.app",
			@"base\animations\weapon\firearms\handgun\constitutional_unity\pwa_w_handgun__constitutional_unity.anims" ),
		"w_gun_pistol_power_unity",
		go => go.AddComponent<UnityPistol>() );

	public static readonly WeaponDefinition Ajax = new( "ajax", "Ajax",
		new WeaponAssets( @"base\weapons\firearms\rifle_assault\militech_ajax\w_rifle_assault__militech_ajax.app",
			@"base\animations\weapon\firearms\rifle_assault\militech_ajax\pwa_w_rifle_assault__militech_ajax.anims" ),
		"w_gun_rifle_power_ajax",
		go => go.AddComponent<AjaxRifle>() );

	public static readonly WeaponDefinition Lexington = new( "lexington", "Lexington",
		new WeaponAssets( @"base\weapons\firearms\handgun\militech_lexington\w_handgun__militech_lexington.app",
			@"base\animations\weapon\firearms\handgun\militech_lexington\pwa_w_handgun__militech_lexington.anims" ),
		"w_gun_pistol_power_lexington",
		go => go.AddComponent<LexingtonPistol>() );

	public static readonly WeaponDefinition Copperhead = new( "copperhead", "Copperhead",
		new WeaponAssets( @"base\weapons\firearms\rifle_assault\nokota_copperhead\w_rifle_assault__nokota_copperhead.app",
			@"base\animations\weapon\firearms\rifle_assault\nokota_copperhead\pwa_w_rifle_assault__nokota_copperhead.anims" ),
		"w_gun_rifle_power_copperhead",
		go => go.AddComponent<CopperheadRifle>() );

	public static readonly WeaponDefinition Overture = new( "overture", "Overture",
		new WeaponAssets( @"base\weapons\firearms\revolver\malorian_overture\w_revolver__malorian_overture.app",
			@"base\animations\weapon\firearms\revolver\malorian_overture\pwa_w_revolver__malorian_overture.anims" ),
		"w_gun_revol_power_overture",
		go => go.AddComponent<OvertureRevolver>() );

	// A property rather than a field: hotloading keeps static fields' old values, so weapons added since wouldn't register
	public static IReadOnlyList<WeaponDefinition> All => [Unity, Ajax, Lexington, Copperhead, Overture];

	public static void Register( MountContext context )
	{
		foreach ( var weapon in All )
		{
			context.Add( ResourceType.Model, weapon.ViewModelPath, new WeaponModelLoader( weapon, firstPerson: true ) );
			context.Add( ResourceType.Model, weapon.WorldModelPath, new WeaponModelLoader( weapon, firstPerson: false ) );

			var prefab = new WeaponPrefabLoader( weapon );
			prefab.Tags.Add( "weapon" );
			context.Add( ResourceType.PrefabFile, weapon.PrefabPath, prefab );
		}
	}

	static readonly Dictionary<string, Dictionary<string, (float Time, string Event)[]>> Sounds = new( StringComparer.Ordinal );

	/// <summary>
	/// The sounds of the weapon's view model sequences, read once. Empty if the game isn't mounted.
	/// </summary>
	public static IReadOnlyDictionary<string, (float Time, string Event)[]> SequenceSounds( WeaponDefinition weapon )
	{
		if ( Sounds.TryGetValue( weapon.Id, out var sounds ) ) return sounds;
		if ( Sandbox.Mounting.Directory.Get( GameMount.MountIdent ) is not GameMount { IsMounted: true } mount ) return new Dictionary<string, (float, string)[]>();

		try
		{
			sounds = WeaponModelBuilder.SequenceSounds( mount, weapon.Assets );
		}
		catch ( Exception e )
		{
			Log.Warning( e, $"Couldn't read the sounds of {weapon.Title}" );
			sounds = [];
		}

		return Sounds[weapon.Id] = sounds;
	}
}

/// <summary>
/// A weapon's first-person view model or its model alone.
/// </summary>
internal sealed class WeaponModelLoader : ResourceLoader<GameMount>
{
	readonly WeaponDefinition _weapon;
	readonly bool _firstPerson;

	public WeaponModelLoader( WeaponDefinition weapon, bool firstPerson )
	{
		_weapon = weapon;
		_firstPerson = firstPerson;
	}

	protected override object Load()
	{
		try
		{
			return _firstPerson
				? WeaponModelBuilder.BuildViewModel( Host, Path, _weapon.Assets )
				: WeaponModelBuilder.BuildWorldModel( Host, Path, _weapon.Assets );
		}
		catch ( Exception e )
		{
			Log.Warning( e, $"Couldn't build {Path}" );
			return Model.Error;
		}
	}
}

/// <summary>
/// A weapon pickup: the weapon alone, physical, with the weapon's component.
/// </summary>
internal sealed class WeaponPrefabLoader : ResourceLoader<GameMount>
{
	readonly WeaponDefinition _weapon;
	PrefabFile _prefab;

	public WeaponPrefabLoader( WeaponDefinition weapon ) => _weapon = weapon;

	protected override object Load()
	{
		var model = WeaponDefinition.MountPath( _weapon.WorldModelPath, "vmdl" );
		var builder = new PrefabBuilder().WithName( Path ).WithMetadata( "Title", _weapon.Title ).WithMetadata( "PreviewModel", model );
		using ( builder.Scope() )
		{
			Game.ActiveScene.Enabled = false;

			var root = new GameObject( true, _weapon.Title ) { NetworkMode = NetworkMode.Object };
			root.Tags.Add( "removable" );

			var renderer = root.AddComponent<SkinnedModelRenderer>();
			renderer.Model = Model.Load( model );

			var weapon = _weapon.Create( root );
			weapon.Setup();

			var bounds = renderer.Model?.Bounds ?? BBox.FromPositionAndSize( 0, 8 );
			var hull = root.AddComponent<BoxCollider>();
			hull.Scale = bounds.Size;
			hull.Center = bounds.Center;
			root.AddComponent<Rigidbody>();
		}

		return _prefab = builder.Create();
	}

	protected override void Shutdown()
	{
		PrefabBuilder.Destroy( _prefab );
		_prefab = null;
		base.Shutdown();
	}
}
