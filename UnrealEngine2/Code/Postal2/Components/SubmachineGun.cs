using Sandbox;

namespace UnrealEngine2.Postal2.Weapons;

public sealed class SubmachineGun : SelectFire
{
	[Property] public float PrepTime { get; set; }
	[Property] public float EndTime { get; set; }
	enum Stage { Idle, Prepare, Firing }
	Stage stage;

	public override void PrimaryAttack()
	{
		if ( !PrimaryAutomatic || Holder is not PlayerController )
		{
			base.PrimaryAttack();
			return;
		}
		stage = Stage.Prepare;
		SetNextFire( PrepTime );
		WeaponModel?.Renderer?.Animation.Parameters.TrySet( "cycling", true );
	}

	protected override void Think()
	{
		base.Think();
		if ( stage == Stage.Idle || NextPrimaryFire > 0 ) return;
		// Even a tap completes preparation and fires the first round.
		if ( HasPrimaryAmmo() && (stage == Stage.Prepare || WantsPrimaryAttack()) )
		{
			stage = Stage.Firing;
			SetNextFire( PrimaryDelay );
			base.PrimaryAttack();
			return;
		}
		stage = Stage.Idle;
		SetNextFire( EndTime );
		WeaponModel?.Renderer?.Animation.Parameters.TrySet( "cycling", false );
	}

	public override bool CanPrimaryAttack() => stage == Stage.Idle && base.CanPrimaryAttack();
	public override bool CanSecondaryAttack() => stage == Stage.Idle && base.CanSecondaryAttack();
	public override bool CanReload() => stage == Stage.Idle && base.CanReload();

	protected override void OnHolstered()
	{
		stage = Stage.Idle;
		base.OnHolstered();
	}
}
