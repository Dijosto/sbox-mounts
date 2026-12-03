using Sandbox;

namespace UnrealEngine2.Postal2.Weapons;

public sealed class NapalmLauncher : Weapon
{
	[Property] public GameObject Canister { get; set; }
	[Property] public Vector3 Offset { get; set; }
	[Property] public Vector2 ReleaseTimes { get; set; }
	[Property] public Vector2 ShotTimes { get; set; }
	[Property] public float ReloadTime { get; set; }
	TimeUntil? release;
	TimeUntil nextShot;
	bool alternate;
	Vector3 direction;

	public override bool CanSecondaryAttack() => HasPrimaryAmmo() && base.CanSecondaryAttack();
	public override void PrimaryAttack() => FireCanister( false );
	public override void SecondaryAttack() => FireCanister( true );

	void FireCanister( bool secondary )
	{
		SetNextFire( Cycle( secondary ) );
		WeaponModel?.Renderer?.Animation.Parameters.TrySet( "last_round", Ammo1 == 1 );
		WeaponModel?.Renderer?.Animation.Parameters.TryTrigger( secondary ? "b_attack2" : "b_attack" );
		QueueShot( AimRay.Forward, secondary );
	}

	float Cycle( bool secondary ) => (secondary ? ShotTimes.y : ShotTimes.x) + (Ammo1 > 1 ? ReloadTime : 0);

	[Rpc.Host( NetFlags.OwnerOnly )]
	void QueueShot( Vector3 aim, bool secondary )
	{
		if ( !IsActive || release.HasValue || nextShot > 0 || !HasPrimaryAmmo() || !(aim.LengthSquared is > 0.99f and < 1.01f) ) return;
		alternate = secondary;
		direction = aim;
		nextShot = Cycle( secondary );
		release = secondary ? ReleaseTimes.y : ReleaseTimes.x;
		PlayShot();
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void PlayShot()
	{
		if ( !Application.IsDedicatedServer ) GameObject.PlaySound( AttackSound );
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
		var round = Canister.Clone( muzzle, rotation );
		round.GetComponent<NapalmCanister>().Launch( Attacker, direction, player?.Velocity ?? Vector3.Zero, !alternate );
		round.NetworkSpawn();
	}
}
