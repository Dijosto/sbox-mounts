using Sandbox;

namespace UnrealEngine2.Postal2.Weapons;

public sealed class MiniNukeLauncher : RocketLauncher
{
	[Property] public GameObject Projectile { get; set; }
	[Property] public GameObject Seeker { get; set; }

	[Property] public float SpeedVariation { get; set; }
	[Property] public float ReleaseDelay { get; set; }
	[Property] public int SeekerFuelMultiplier { get; set; }

	TimeUntil nextShot;
	TimeUntil? release;
	bool seeking;

	public override bool CanSecondaryAttack() => HasPrimaryAmmo() && base.CanSecondaryAttack();
	public override void PrimaryAttack() => Fire( false );
	public override void SecondaryAttack() => Fire( true );

	void Fire( bool alternate ) => StartShot( alternate, StartTimedShot( SpeedVariation ) );

	[Rpc.Host( NetFlags.OwnerOnly )]
	void StartShot( bool alternate, float extra )
	{
		if ( !IsActive || !HasPrimaryAmmo() || nextShot > 0 || release.HasValue || !float.IsFinite( extra ) || extra < 0 || extra > SpeedVariation ) return;
		seeking = alternate;
		if ( seeking ) PlaySeekerSound();
		release = FireTweenDuration + ReleaseDelay / (1 + extra);
		nextShot = FireTweenDuration + PrimaryDelay / (1 + extra);
	}


	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( !Networking.IsHost || !IsActive ) return;
		if ( release is not { } delay )
		{
			if ( nextShot <= 0 ) Track( AimRay.Forward );
			return;
		}
		if ( delay > 0 ) return;
		release = null;
		if ( !HasPrimaryAmmo() ) return;
		var aim = AimRay;
		if ( seeking ) Track( aim.Forward );
		if ( LaunchRocket( seeking ? Seeker : Projectile, aim.Forward, seeking ? 30 * SeekerFuelMultiplier : 30 ) )
			TakePrimaryAmmo();
		ClearTarget();
	}

	protected override void OnHolstered()
	{
		release = null;
		base.OnHolstered();
	}
}
