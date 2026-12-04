using Sandbox;
using Sandbox.Animation;
using System.Linq;

namespace UnrealEngine2.Postal2.Weapons;

internal sealed record SelectFireSetup( string Mesh, ModeClips Semi, ModeClips Burst, ModeClips Auto, bool StartsAutomatic, float SwitchSpeed, float ReloadSpeed, float DrawSpeed,
	string Ammo, int Magazine, int Reserve, float Damage, float Momentum, float TraceDistance, Vector3 FireOffset, string Hold, string ShotSound, AutoFireCycle Cycle )
 : WeaponSetup
{

	public override SelectFire Create( GameObject root, string mount )
	{
		float Duration( string name ) => Clip.Load( $"mount://{mount}/models/{Mesh}.vmdl/{name}.anim" ).Duration;
		SelectFire weapon;
		if ( Cycle is not null )
		{
			var gun = root.AddComponent<SubmachineGun>();
			gun.PrepTime = Duration( Cycle.Prep ) / Cycle.PrepSpeed;
			gun.EndTime = Duration( Cycle.End ) / Cycle.EndSpeed;
			weapon = gun;
		}
		else
		{
			var pistol = root.AddComponent<MachinePistol>();
			var shot = Clip.Load( $"mount://{mount}/models/{Mesh}.vmdl/{Burst.Shoot}.anim" );
			pistol.BurstShots = shot.GetEvents<Base.AnimationNotify>().Where( e => e.Data.Name == "Notify_Fire" )
				.Select( e => Weapon.FireTweenDuration + e.StartTime / Burst.FireSpeed ).ToArray();
			weapon = pistol;
		}
		weapon.FireOffset = FireOffset.WithY( -FireOffset.y ) * Units.InchesPerUnit;
		weapon.Mode = StartsAutomatic ? SelectFire.FireMode.Auto : SelectFire.FireMode.Semi;
		weapon.SwitchTimes = new Vector3( Duration( Semi.Switch ), Burst is null ? 0 : Duration( Burst.Switch ), Duration( Auto.Switch ) ) / SwitchSpeed;
		weapon.ReloadTimes = new Vector3( Duration( Semi.Reload ), Burst is null ? 0 : Duration( Burst.Reload ), Duration( Auto.Reload ) ) / ReloadSpeed;
		weapon.ShotTimes = new( Duration( Semi.Shoot ) / Semi.FireSpeed, Burst is null ? 0 : Weapon.FireTweenDuration + Duration( Burst.Shoot ) / Burst.FireSpeed, Cycle is null ? Duration( Auto.Shoot ) / Auto.FireSpeed : Duration( Cycle.Loop ) / Cycle.LoopSpeed );
		weapon.DrawTimes = new Vector3( Duration( Semi.Draw ), Burst is null ? 0 : Duration( Burst.Draw ), Duration( Auto.Draw ) ) / DrawSpeed;
		weapon.CanCancelReload = false;
		weapon.PrimaryAmmoType = GameResource.Load<BaseAmmoResource>( $"mount://{mount}/{Ammo}" );
		weapon.UsesClips = Magazine > 0;
		weapon.ClipMaxSize = Magazine;
		weapon.StartingAmmo = Reserve;
		weapon.AttackSound = GameResource.Load<SoundEvent>( $"mount://{mount}/{ShotSound}" );
		weapon.HoldType = Hold;
		weapon.Ballistics = new() { Damage = Damage, Force = Momentum * Units.InchesPerUnit, Range = TraceDistance * Units.InchesPerUnit, Radius = 0 };
		weapon.SpreadAngles = new( FirearmPrefab.SpreadAngle( Semi.Accuracy, TraceDistance ), Burst is null ? 0 : FirearmPrefab.SpreadAngle( Burst.Accuracy, TraceDistance ), FirearmPrefab.SpreadAngle( Auto.Accuracy, TraceDistance ) );
		weapon.ApplyMode();
		return weapon;
	}

}
