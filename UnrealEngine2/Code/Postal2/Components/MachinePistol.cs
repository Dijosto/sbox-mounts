using Sandbox;

namespace UnrealEngine2.Postal2.Weapons;

public sealed class MachinePistol : SelectFire
{
	[Property] public float[] BurstShots { get; set; }
	TimeSince burstStart;
	int nextShot = -1;

	protected override FireMode NextMode => !Networking.IsActive && Mode == FireMode.Semi ? FireMode.Burst
		: Mode == FireMode.Burst ? FireMode.Auto : base.NextMode;

	internal override void ApplyMode()
	{
		base.ApplyMode();
		WeaponModel?.Renderer?.Animation.Parameters.TrySet( "burst", Mode == FireMode.Burst );
	}

	public override void PrimaryAttack()
	{
		if ( Mode != FireMode.Burst )
		{
			base.PrimaryAttack();
			return;
		}

		burstStart = 0;
		nextShot = BurstShots is { Length: > 0 } ? 0 : -1;
		WeaponModel?.Renderer?.Animation.Parameters.TryTrigger( "b_attack" );
		if ( CatAttached ) FireCatShot();
		else PlayAttackSound();
	}

	protected override void Think()
	{
		base.Think();
		while ( nextShot >= 0 && burstStart >= BurstShots[nextShot] )
		{
			if ( TakePrimaryAmmo() ) FireVolley( Ballistics.Pellets, CatAttached );
			if ( ++nextShot == BurstShots.Length ) nextShot = -1;
		}
	}

	protected override void OnHolstered()
	{
		nextShot = -1;
		base.OnHolstered();
	}
}
