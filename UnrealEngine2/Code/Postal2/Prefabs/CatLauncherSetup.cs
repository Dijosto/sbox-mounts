using Sandbox;
using Sandbox.Animation;

namespace UnrealEngine2.Postal2.Weapons;

internal sealed record CatLauncherSetup( string Mesh, float Draw, float Fire, string SwitchSound, string Projectile, string CatNado, Vector3 Offset, string FireSound ) : WeaponSetup
{
	public override Weapon Create( GameObject root, string mount )
	{
		string path = $"mount://{mount}";
		var weapon = root.AddComponent<CatLauncher>();
		weapon.DeployTime = Clip.Load( $"{path}/{Mesh}/Load.anim" ).Duration / Draw;
		var shot = Clip.Load( $"{path}/{Mesh}/Shoot1.anim" );
		weapon.PrimaryDelay = Weapon.FireTweenDuration + shot.Duration / Fire;
		weapon.LaunchDelay = Weapon.FireTweenDuration + Base.AnimationNotify.TimeOf( shot, "Notify_ShootLauncher" ) / Fire;
		weapon.Projectile = GameObject.GetPrefab( $"{path}/{Projectile}" );
		weapon.CatNado = GameObject.GetPrefab( $"{path}/{CatNado}" );
		weapon.AttackSound = GameResource.Load<SoundEvent>( $"{path}/{FireSound}" );
		weapon.Offset = Offset.WithY( -Offset.y ) * Units.InchesPerUnit;
		weapon.UsesAmmo = false;
		weapon.SecondaryAutomatic = false;
		weapon.SecondaryDelay = 0;
		weapon.SwitchSound = SoundFile.Load( $"{path}/sounds/{SwitchSound}.vsnd" );
		return weapon;
	}
}
