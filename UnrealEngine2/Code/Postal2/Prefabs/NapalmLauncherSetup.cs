using Sandbox;
using Sandbox.Animation;

namespace UnrealEngine2.Postal2.Weapons;

internal sealed record NapalmLauncherSetup( string Mesh, string Projectile, string Ammo, int Reserve, string Sound, Vector3 Offset,
	float Draw, float Primary, float Alternate, float Reload ) : WeaponSetup
{
	public override Weapon Create( GameObject root, string mount )
	{
		var path = $"mount://{mount}";
		Clip Sequence( string name ) => Clip.Load( $"{path}/{Mesh}/{name}.anim" );
		var weapon = root.AddComponent<NapalmLauncher>();
		weapon.Canister = GameObject.GetPrefab( $"{path}/{Projectile}" );
		weapon.UsesClips = false;
		weapon.PrimaryAmmoType = GameResource.Load<BaseAmmoResource>( $"{path}/{Ammo}" );
		weapon.StartingAmmo = Reserve;
		weapon.AttackSound = GameResource.Load<SoundEvent>( $"{path}/{Sound}" );
		weapon.Offset = Offset.WithY( -Offset.y ) * Units.InchesPerUnit;
		weapon.DeployTime = Sequence( "Load" ).Duration / Draw;
		var primary = Sequence( "Shoot1" );
		var alternate = Sequence( "Shoot2" );
		weapon.ReleaseTimes = new( Base.AnimationNotify.TimeOf( primary, "Notify_ShootNapalm" ) / Primary,
			Base.AnimationNotify.TimeOf( alternate, "Notify_ShootNapalm" ) / Alternate );
		weapon.ShotTimes = new( primary.Duration / Primary, alternate.Duration / Alternate );
		weapon.ReloadTime = Sequence( "Shoot1Unload" ).Duration / Reload;
		weapon.PrimaryDelay = weapon.ShotTimes.x + weapon.ReloadTime;
		weapon.SecondaryDelay = weapon.ShotTimes.y + weapon.ReloadTime;
		return weapon;
	}
}
