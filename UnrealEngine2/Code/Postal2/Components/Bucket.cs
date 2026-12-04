using Sandbox;

namespace UnrealEngine2.Postal2.Weapons;

public sealed class Bucket : Weapon
{
	[Property] public float PrepareTime { get; set; }
	TimeUntil? preparing;

	public override bool CanPrimaryAttack() => preparing is null && Holder is PlayerController { Velocity.LengthSquared: 0 } && base.CanPrimaryAttack();
	public override bool CanSecondaryAttack() => false;

	public override void PrimaryAttack()
	{
		preparing = PrepareTime;
		WeaponModel?.Renderer?.Animation.Parameters.TryTrigger( "b_attack" );
		PostWeaponEvent( WeaponEvents.Attack );
	}

	protected override void Think()
	{
		if ( preparing is not { } remaining || remaining > 0 || Input.Down( "attack1" ) ) return;
		preparing = null;
		WeaponModel?.Renderer?.Animation.Parameters.TryTrigger( "end_cut" );
		SetNextFire( PrimaryDelay );
	}

	protected override void OnHolstered()
	{
		preparing = null;
		base.OnHolstered();
	}
}
