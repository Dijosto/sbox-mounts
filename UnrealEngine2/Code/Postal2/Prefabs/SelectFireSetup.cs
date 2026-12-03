using Sandbox;
using Sandbox.Animation;

namespace UnrealEngine2.Postal2.Weapons;

internal sealed record SelectFireSetup( string Mesh, ModeClips Semi, ModeClips Auto, bool StartsAutomatic, float SwitchSpeed, float ReloadSpeed, float DrawSpeed,
	string Ammo, int Magazine, int Reserve, float Damage, float Momentum, float TraceDistance, Vector3 FireOffset, string Hold, string ShotSound, AutoFireCycle Cycle )
 : WeaponSetup
{
	internal CatSilencer Silencer { get; set; }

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
		else weapon = root.AddComponent<SelectFire>();
		weapon.FireOffset = FireOffset.WithY( -FireOffset.y ) * Units.InchesPerUnit;
		weapon.StartsAutomatic = StartsAutomatic;
		weapon.SwitchTimes = new Vector2( Duration( Semi.Switch ), Duration( Auto.Switch ) ) / SwitchSpeed;
		weapon.ReloadTimes = new Vector2( Duration( Semi.Reload ), Duration( Auto.Reload ) ) / ReloadSpeed;
		weapon.ShotTimes = new( Duration( Semi.Shoot ) / Semi.FireSpeed, Cycle is null ? Duration( Auto.Shoot ) / Auto.FireSpeed : Duration( Cycle.Loop ) / Cycle.LoopSpeed );
		weapon.DrawTimes = new Vector2( Duration( Semi.Draw ), Duration( Auto.Draw ) ) / DrawSpeed;
		weapon.CanCancelReload = false;
		weapon.PrimaryAmmoType = GameResource.Load<BaseAmmoResource>( $"mount://{mount}/{Ammo}" );
		weapon.UsesClips = Magazine > 0;
		weapon.ClipMaxSize = Magazine;
		weapon.StartingAmmo = Reserve;
		weapon.AttackSound = GameResource.Load<SoundEvent>( $"mount://{mount}/{ShotSound}" );
		weapon.HoldType = Hold;
		weapon.Ballistics = new() { Damage = Damage, Force = Momentum * Units.InchesPerUnit, Range = TraceDistance * Units.InchesPerUnit, Radius = 0 };
		weapon.SpreadAngles = new( FirearmPrefab.SpreadAngle( Semi.Accuracy, TraceDistance ), FirearmPrefab.SpreadAngle( Auto.Accuracy, TraceDistance ) );
		Silencer?.Apply( weapon, mount );
		weapon.ApplyMode();
		return weapon;
	}

}
