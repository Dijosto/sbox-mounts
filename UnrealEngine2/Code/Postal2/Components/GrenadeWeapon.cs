using Sandbox;

namespace UnrealEngine2.Postal2.Weapons;

public sealed class GrenadeWeapon : Weapon
{
	public record struct ThrowMode( GameObject Projectile, Vector3 Offset, float Release, float Duration );
	[Property] public ThrowMode Throw { get; set; }
	[Property] public ThrowMode DropMode { get; set; }
	[Property] public float Preparation { get; set; }
	[Property] public SoundPointComponent ChargeSound { get; set; }
	[Property] public float FuseTime { get; set; }
	[Property] public float ChargeDuration { get; set; }
	[Property] public float ChargeModifier { get; set; }
	[Sync( SyncFlags.FromHost )] TimeUntil redraw { get; set; }
	[Sync] bool chargingSound { get; set; }
	TimeUntil? windup, release;
	float chargeTime;
	bool dropping;

	// Stock ignores charge-animation completion in the first 0.8 seconds. Short clips keep charging until release.
	float ChargeLimit => ChargeDuration > 0.8f ? ChargeDuration : float.PositiveInfinity;

	public override bool CanPrimaryAttack() => windup is null && release is null && base.CanPrimaryAttack();
	public override bool CanSecondaryAttack() => windup is null && release is null && !Networking.IsActive && HasPrimaryAmmo() && base.CanSecondaryAttack();

	public override void PrimaryAttack()
	{
		windup = Preparation;
		WeaponModel?.Renderer?.Animation.Parameters.TryTrigger( "prep_throw" );
	}

	protected override void Think()
	{
		if ( windup is not { } remaining || remaining > 0 ) return;
		bool holding = Holder is PlayerController && Input.Down( "attack1" );
		chargingSound = ChargeSound.IsValid() && holding && -(float)remaining < ChargeLimit;
		if ( FuseTime > 0 && -(float)remaining > FuseTime )
		{
			windup = null;
			chargingSound = false;
			SetNextFire( ReloadTime );
			WeaponModel?.Renderer?.Animation.Parameters.TryTrigger( "b_reload" );
			Launch( AimRay.Forward, false, -(float)remaining );
			return;
		}
		if ( holding ) return;
		chargeTime = -(float)remaining;
		windup = null;
		StartThrow( false );
	}

	public override void SecondaryAttack()
	{
		chargeTime = 0;
		StartThrow( true );
	}

	void StartThrow( bool drop )
	{
		dropping = drop;
		var mode = drop ? DropMode : Throw;
		release = mode.Release;
		SetNextFire( mode.Duration );
		if ( drop )
		{
			WeaponModel?.Renderer?.Animation.Parameters.TryTrigger( "b_attack2" );
			PostWeaponEvent( WeaponEvents.Attack );
		}
		else ShootEffects();
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( ChargeSound.IsValid() ) ChargeSound.Enabled = IsActive && chargingSound;
		if ( WorldModel.IsValid() ) WorldModel.Enabled = redraw <= 0;
		if ( release is not { } remaining || remaining > 0 ) return;
		release = null;
		if ( IsActive ) Launch( AimRay.Forward, dropping, chargeTime );
	}

	[Rpc.Host( NetFlags.OwnerOnly )]
	void Launch( Vector3 direction, bool drop, float heldTime )
	{
		if ( !IsActive || drop && Networking.IsActive || !(direction.LengthSquared is > 0.99f and < 1.01f) || !float.IsFinite( heldTime ) || heldTime < 0 ) return;
		var mode = drop ? DropMode : Throw;
		if ( !drop && FuseTime > 0 && heldTime > FuseTime )
		{
			if ( !TakePrimaryAmmo() ) return;
			redraw = ReloadTime;
			var blast = mode.Projectile.GetComponent<Grenade>().ExplosionPrefab.Clone( Attacker.WorldPosition );
			blast.GetComponent<Explosion>().Ignite( Attacker, false, false );
			blast.NetworkSpawn();
			return;
		}
		redraw = mode.Duration - mode.Release;
		var position = AimRay.Position + Rotation.LookAt( direction ) * mode.Offset;
		var hit = Scene.Trace.Ray( Attacker.WorldPosition, position ).IgnoreGameObjectHierarchy( Attacker ).WithoutTags( "trigger" ).Run();
		if ( hit.Hit && (hit.Body is null || hit.Body.BodyType == PhysicsBodyType.Static) || !TakePrimaryAmmo() ) return;
		var projectile = mode.Projectile.Clone( position, Rotation.LookAt( direction ) );
		var grenade = projectile.GetComponent<Grenade>();
		grenade.Launch( direction, Holder is PlayerController player ? player.Velocity : Vector3.Zero,
			drop ? 0 : System.MathF.Min( heldTime, ChargeLimit ) * ChargeModifier, Attacker, FuseTime > 0 && !drop ? heldTime : 0 );
		projectile.NetworkSpawn();
	}

	protected override void OnHolstered()
	{
		windup = release = null;
		if ( !IsProxy ) chargingSound = false;
		if ( ChargeSound.IsValid() ) ChargeSound.Enabled = false;
		if ( Networking.IsHost ) redraw = 0;
		base.OnHolstered();
	}
}
