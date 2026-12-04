using Sandbox;

namespace UnrealEngine2.Postal2.Weapons;

public sealed class MachinePistol : SelectFire
{
	[Property] public float RefireWait { get; set; }
	[Property] public float[] BurstShots { get; set; }
	TimeSince burstStart;
	int nextShot = -1;
	TimeUntil semiRecoil;
	float accuracyPenalty;

	protected override float TraceAccuracy => Mode == FireMode.Semi && semiRecoil > 0
		? System.Math.Min( ModeAccuracy.x + accuracyPenalty, ModeAccuracy.z ) : base.TraceAccuracy;
	public override bool CanReload() => semiRecoil <= 0 && base.CanReload();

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
			bool rapidClick = semiRecoil > 0;
			base.PrimaryAttack();
			if ( Mode == FireMode.Semi && Holder is PlayerController )
			{
				// Rapid clicks interrupt recoil. The accuracy penalty applies to the following shot.
				accuracyPenalty = rapidClick ? accuracyPenalty + 0.05f : 0;
				semiRecoil = FireTweenDuration + ShotTimes.x;
				SetNextSecondaryFire( semiRecoil );
				SetNextPrimaryFire( RefireWait );
			}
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
		semiRecoil = 0;
		accuracyPenalty = 0;
		base.OnHolstered();
	}
}
