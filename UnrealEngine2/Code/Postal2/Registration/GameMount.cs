using Sandbox;
using Sandbox.Mounting;
using System.Threading.Tasks;

namespace UnrealEngine2.Postal2;

public sealed class GameMount : Base.GameMount
{
	public override string Ident => "postal2";
	public override string Title => "POSTAL 2";
	public override long? SteamAppId => 223470;
	protected override float UnitsToInches => Units.InchesPerUnit;
	internal RangedFloat FirearmPitch { get; private set; }
	Weapons.WeaponCatalog catalog;

	protected override Task Mount( MountContext context )
	{
		catalog = new();
		bool paradiseLost = GameFiles.DirectoryExists( "Paradise Lost" );
		foreach ( var (folder, pattern) in new[] { ("Textures", "*.utx"), ("Sounds", "*.uax"), ("Animations", "*.ukx"), ("StaticMeshes", "*.usx"), ("System", "*.u") } )
			AddPackages( context, folder, pattern, paradiseLost ? "Paradise Lost" : null );
		AddMusic( context, "Music", paradiseLost ? "Paradise Lost" : null );
		catalog.Register( context, GameFiles );
		catalog = null;
		IsMounted = true;
		return Task.CompletedTask;
	}

	private protected override void RegisterScriptPackage( MountContext context, string name, string path, System.IO.Stream stream, Formats.UnrealPackage package )
	{
		catalog.Index( name, path, package, stream );
		if ( name.Equals( "Postal2Game", System.StringComparison.OrdinalIgnoreCase ) )
		{
			foreach ( var export in package.Exports )
			{
				if ( export.Class != 0 || package.Names[export.Object.Name] != "P2Weapon" ) continue;
				using var reader = new Formats.ExportReader( stream, package, export );
				reader.SeekClassDefaults();
				float pitch = 1, variation = 0;
				while ( reader.ReadTag( out var tag ) )
				{
					switch ( tag.Name )
					{
						case "WeaponFirePitchStart": pitch = reader.ReadSingle(); break;
						case "WeaponFirePitchRand": variation = reader.ReadSingle(); break;
					}
					stream.Position = tag.End;
				}
				FirearmPitch = new( pitch, pitch + variation );
				break;
			}
		}
		if ( name is not ("Inventory" or "EDStuff" or "AWPStuff" or "PLInventory") ) return;
		foreach ( var export in package.Exports )
		{
			if ( export.Class != 0 ) continue;
			switch ( (name, package.Names[export.Object.Name]) )
			{
				case ("Inventory", "PistolWeapon"): RegisterFirearm( context, export, "pistol", WeaponHolds.Pistol, 1, 0.4f ); break;
				case ("Inventory", "RifleWeapon"): RegisterFirearm( context, export, "Inventory/RifleWeapon", WeaponHolds.Rifle, 2 ); break;
				case ("Inventory", "ShotGunWeapon"): RegisterFirearm( context, export, "shotgun", WeaponHolds.Shotgun, 3, multiPellet: true ); break;
				case ("Inventory", "MachineGunWeapon"): RegisterFirearm( context, export, "machinegun", WeaponHolds.Rifle, 2 ); break;
				case ("PLInventory", "BeanBagWeapon"): RegisterFirearm( context, export, "PLInventory/BeanBagWeapon", WeaponHolds.Rifle, 4 ); break;
				case ("PLInventory", "LeverActionShotgunWeapon"): RegisterFirearm( context, export, "PLInventory/LeverActionShotgunWeapon", WeaponHolds.Shotgun, 3, multiPellet: true ); break;
				case ("PLInventory", "RevolverWeapon"): RegisterFirearm( context, export, "PLInventory/RevolverWeapon", WeaponHolds.Pistol, 1 ); break;
				case ("AWPStuff", "SawnOffWeapon"): RegisterFirearm( context, export, "AWPStuff/SawnOffWeapon", WeaponHolds.Shotgun, 3, multiPellet: true ); break;
				case ("EDStuff", "BetaShotgunWeapon"): RegisterFirearm( context, export, "EDStuff/BetaShotgunWeapon", WeaponHolds.Shotgun, 3, multiPellet: true ); break;
			}
		}

		void RegisterFirearm( MountContext ctx, Formats.UnrealPackage.Export export, string id, string hold, int slot, float? delay = null, bool multiPellet = false )
		{
			var data = Weapons.FirearmData.Read( stream, package, name, export );
			string graph = $"animations/weapons/{id}.ag";
			string actionSound = null;
			if ( data.ActionSample is not null )
			{
				actionSound = $"sounds/weapons/{id}_action.sound";
				ctx.Add( ResourceType.GameResource, actionSound, new Weapons.WeaponSound( data.ActionSample ) );
			}
			var view = new Weapons.FirearmViewPrefab( data, graph, actionSound );
			if ( data.LeverSound is not null ) view.NotifySounds.Add( "Notify_PlayLeverSound", new( data.LeverSound ) );
			ctx.Add( ResourceType.PrefabFile, $"entities/parts/{id}_view.prefab", view );
			if ( data.CatModel is not null )
				ctx.Add( ResourceType.PrefabFile, $"entities/parts/{id}_cat_view.prefab", new Weapons.FirearmViewPrefab( data, $"animations/weapons/{id}_cat.ag", actionSound, data.CatModel ) );
			catalog.AddFirearm( $"{name}/{package.ObjectPath( export.Object )}", id, data );
			ctx.Add( ResourceType.GameResource, $"sounds/weapons/{id}_fire.sound", new Weapons.WeaponSound( data.FireSound ) );
			if ( data.AlternatePellets > 0 )
				ctx.Add( ResourceType.GameResource, $"sounds/weapons/{id}_alternate.sound", new Weapons.WeaponSound( data.AlternateSound ) );
			var prefab = new Weapons.FirearmPrefab( id, data, hold, slot, delay, multiPellet ? data.ShotCount : 1 );
			prefab.Tags.Add( "weapon" );
			ctx.Add( ResourceType.PrefabFile, $"entities/weapons/{id}.prefab", prefab );
		}
	}
}
