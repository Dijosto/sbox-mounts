using Sandbox;

namespace UnrealEngine2.Postal2.Weapons;

public abstract class CanisterLauncher : Weapon
{
	[Property] public GameObject Canister { get; set; }
	[Property] public GameObject AlternateCanister { get; set; }
	[Property] public SoundEvent AlternateSound { get; set; }
	[Property] public Vector3 Offset { get; set; }
	[Property] public Vector2 ReleaseTimes { get; set; }
	[Property] public float SpeedVariation { get; set; }
	[Property] public Vector2 ShotTimes { get; set; }
	[Property] public Vector2 ReloadTimes { get; set; }
	TimeUntil? release;
	TimeUntil nextShot;
	bool alternate;
	Vector3 direction;

	public override bool CanSecondaryAttack() => HasPrimaryAmmo() && base.CanSecondaryAttack();
	public override void PrimaryAttack() => FireCanister( false );
	public override void SecondaryAttack() => FireCanister( true );

	void FireCanister( bool secondary )
	{
		float extra = secondary ? 0 : Game.Random.Float( 0, SpeedVariation );
		SetNextFire( Cycle( secondary, extra ) );
		WeaponModel?.Renderer?.Animation.Parameters.TrySet( "fire_speed_extra", extra );
		WeaponModel?.Renderer?.Animation.Parameters.TrySet( "last_round", Ammo1 == 1 );
		WeaponModel?.Renderer?.Animation.Parameters.TryTrigger( secondary ? "b_attack2" : "b_attack" );
		QueueShot( AimRay.Forward, secondary, extra );
	}

	float Cycle( bool secondary, float extra ) => FireTweenDuration + (secondary ? ShotTimes.y : ShotTimes.x / (1 + extra)) + (Ammo1 > 1 ? ReloadTimes[secondary ? 1 : 0] : 0);

	[Rpc.Host( NetFlags.OwnerOnly )]
	void QueueShot( Vector3 aim, bool secondary, float extra )
	{
		if ( !IsActive || release.HasValue || nextShot > 0 || !HasPrimaryAmmo() || !(aim.LengthSquared is > 0.99f and < 1.01f) ) return;
		if ( !float.IsFinite( extra ) || extra < 0 || extra > (secondary ? 0 : SpeedVariation) ) return;
		alternate = secondary;
		direction = aim;
		nextShot = Cycle( secondary, extra );
		release = FireTweenDuration + (secondary ? ReleaseTimes.y : ReleaseTimes.x / (1 + extra));
		PlayShot( secondary );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void PlayShot( bool secondary )
	{
		if ( !Application.IsDedicatedServer ) GameObject.PlaySound( secondary ? AlternateSound ?? AttackSound : AttackSound );
	}

	protected override void OnHolstered()
	{
		release = null;
		base.OnHolstered();
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( !Networking.IsHost || !IsActive || release is not { } time || time > 0 ) return;
		release = null;
		var rotation = Rotation.LookAt( direction );
		var muzzle = AimRay.Position + rotation * Offset;
		var player = Holder as PlayerController;
		var center = player is null ? Attacker.WorldPosition : player.WorldTransform.PointToWorld( Vector3.Up * player.CurrentHeight * 0.5f );
		var hit = Scene.Trace.Ray( center, muzzle ).IgnoreGameObjectHierarchy( Attacker ).WithoutTags( "trigger" ).Run();
		if ( (hit.Hit || hit.StartedSolid) && (hit.Body is null || hit.Body.BodyType == PhysicsBodyType.Static) ) return;
		if ( !TakePrimaryAmmo() ) return;
		var round = (alternate ? AlternateCanister ?? Canister : Canister).Clone( muzzle, rotation );
		Launch( round, direction, player?.Velocity ?? Vector3.Zero, alternate );
		round.NetworkSpawn();
	}

	protected abstract void Launch( GameObject round, Vector3 direction, Vector3 ownerVelocity, bool secondary );
}
