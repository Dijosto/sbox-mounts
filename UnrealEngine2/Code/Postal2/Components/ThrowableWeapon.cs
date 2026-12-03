using Sandbox;

namespace UnrealEngine2.Postal2.Weapons;

public abstract class ThrowableWeapon : Weapon
{
	public record struct ThrowMode( GameObject Projectile, SoundFile Sound, float Release, float Duration, float MultiplayerSpeedScale = 1 );
	[Property] public ThrowMode PrimaryThrow { get; set; }
	[Property] public ThrowMode AlternateThrow { get; set; }
	[Property] public float RedrawDuration { get; set; }
	[Property] public Vector3 Offset { get; set; }
	[Property] public SoundPointComponent IdleLoop { get; set; }
	[Property] public bool HolsterWhenEmpty { get; set; }
	[Sync( SyncFlags.FromHost )] TimeUntil redraw { get; set; }
	TimeUntil? release;
	TimeUntil? holster;
	bool alternateThrow;
	float speedScale;

	public override bool CanSecondaryAttack() => HasPrimaryAmmo() && base.CanSecondaryAttack();
	public override void PrimaryAttack() => StartThrow( false );
	public override void SecondaryAttack() => StartThrow( true );

	void StartThrow( bool alternate )
	{
		alternateThrow = alternate;
		var mode = alternate ? AlternateThrow : PrimaryThrow;
		speedScale = SpeedScale( mode, alternate );
		SetNextFire( mode.Duration / speedScale + RedrawDuration );
		PlayThrow( alternate, speedScale );
		if ( ReleaseImmediately ) Launch( AimRay.Forward, alternate, speedScale );
		else release = mode.Release / speedScale;
	}

	protected virtual float SpeedScale( ThrowMode mode, bool alternate ) => Networking.IsActive ? mode.MultiplayerSpeedScale : 1;
	protected virtual bool ReleaseImmediately => Networking.IsActive;
	protected virtual bool CanReleaseAt( Vector3 position ) => true;
	protected abstract void LaunchProjectile( GameObject projectile, Vector3 direction, bool alternate );

	[Rpc.Broadcast( NetFlags.OwnerOnly )]
	void PlayThrow( bool alternate, float scale )
	{
		PostWeaponEvent( WeaponEvents.Attack );
		if ( Application.IsDedicatedServer ) return;
		var mode = alternate ? AlternateThrow : PrimaryThrow;
		if ( IdleLoop.IsValid() )
		{
			IdleLoop.Enabled = false;
			if ( IsProxy ) SetNextFire( mode.Duration / scale + RedrawDuration );
		}
		var renderer = WeaponModel?.Renderer;
		if ( renderer.IsValid() )
		{
			renderer.Animation.Parameters.TrySet( "throw_speed_extra", scale - 1 );
			renderer.Animation.Parameters.TryTrigger( alternate ? "b_attack2" : "b_attack" );
		}
		if ( mode.Sound is not null && Sound.PlayFile( mode.Sound ) is { } sound && sound.IsValid() ) sound.Position = Attacker.WorldPosition;
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( holster is { } delay && delay <= 0 )
		{
			holster = null;
			if ( IsActive && !HasPrimaryAmmo() ) Inventory.Switch( null, true );
		}
		if ( IdleLoop.IsValid() ) IdleLoop.Enabled = !Application.IsDedicatedServer && IsActive && NextPrimaryFire <= 0 && redraw <= 0;
		if ( WorldModel.IsValid() ) WorldModel.Enabled = redraw <= 0;
		if ( release is not { } remaining || remaining > 0 ) return;
		release = null;
		if ( IsActive ) Launch( AimRay.Forward, alternateThrow, speedScale );
	}

	[Rpc.Host( NetFlags.OwnerOnly )]
	void Launch( Vector3 direction, bool alternate, float scale )
	{
		if ( !IsActive || !(direction.LengthSquared is > 0.99f and < 1.01f) || !(scale is > 0 and < 16) ) return;
		var mode = alternate ? AlternateThrow : PrimaryThrow;
		redraw = (mode.Duration - (ReleaseImmediately ? 0 : mode.Release)) / scale + RedrawDuration;
		var position = AimRay.Position + Rotation.LookAt( direction ) * Offset;
		if ( !CanReleaseAt( position ) || !TakePrimaryAmmo() ) return;
		var projectile = mode.Projectile.Clone( position );
		LaunchProjectile( projectile, direction, alternate );
		projectile.NetworkSpawn();
		if ( HolsterWhenEmpty && !HasPrimaryAmmo() ) holster = (mode.Duration - (ReleaseImmediately ? 0 : mode.Release)) / scale;
	}

	protected override bool OnAdding( BaseInventoryComponent inventory )
	{
		if ( !base.OnAdding( inventory ) ) return false;
		if ( GetComponent<Rigidbody>() is { } body ) body.MotionEnabled = true;
		return true;
	}

	protected override void OnHolstered()
	{
		release = holster = null;
		if ( Networking.IsHost ) redraw = 0;
		if ( IdleLoop.IsValid() ) IdleLoop.Enabled = false;
		base.OnHolstered();
	}
}
