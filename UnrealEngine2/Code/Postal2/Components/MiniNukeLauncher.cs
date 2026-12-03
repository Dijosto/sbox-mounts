using Sandbox;

namespace UnrealEngine2.Postal2.Weapons;

public sealed class MiniNukeLauncher : RocketLauncher
{
	[Property] public GameObject Projectile { get; set; }
	[Property] public GameObject Seeker { get; set; }
	[Property] public SoundEvent SeekerSound { get; set; }
	[Property] public float ReleaseDelay { get; set; }
	[Property] public int SeekerFuelMultiplier { get; set; }

	TimeUntil nextShot;
	TimeUntil? release;
	bool seeking;

	public override bool CanSecondaryAttack() => HasPrimaryAmmo() && base.CanSecondaryAttack();
	public override void PrimaryAttack() => Fire( false );
	public override void SecondaryAttack() => Fire( true );

	void Fire( bool alternate )
	{
		SetNextFire( PrimaryDelay );
		ShootEffects();
		StartShot( alternate );
	}

	[Rpc.Host( NetFlags.OwnerOnly )]
	void StartShot( bool alternate )
	{
		if ( !IsActive || !HasPrimaryAmmo() || nextShot > 0 || release.HasValue ) return;
		seeking = alternate;
		if ( seeking ) PlaySeekerSound();
		release = ReleaseDelay;
		nextShot = PrimaryDelay;
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void PlaySeekerSound()
	{
		if ( !Application.IsDedicatedServer ) GameObject.PlaySound( SeekerSound );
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
