using Sandbox;

namespace UnrealEngine2.Postal2.Weapons;

public sealed class GrenadeLauncher : CatWeapon
{
	[Property] public GameObject Round { get; set; }
	[Property] public GameObject CatRound { get; set; }
	[Property] public GameObject BouncingCatRound { get; set; }
	[Property] public Vector3 Offset { get; set; }
	[Property] public float Speed { get; set; }
	[Property] public float TossZ { get; set; }
	[Property] public float OwnerVelocityScale { get; set; }
	[Property] public float EmptyCycle { get; set; }
	TimeUntil nextLaunch;
	TimeUntil? reloadGesture;

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( reloadGesture is not { } due || due > 0 ) return;
		reloadGesture = null;
		if ( IsActive && HasPrimaryAmmo() ) PlayReloadGesture();
	}

	protected override void OnHolstered()
	{
		reloadGesture = null;
		base.OnHolstered();
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void PlayReloadGesture() => PostWeaponEvent( WeaponEvents.Reload );

	public override bool CanSecondaryAttack() => HasPrimaryAmmo() && base.CanSecondaryAttack();
	public override void PrimaryAttack() => FireRound( true );
	public override void SecondaryAttack() => FireRound( false );

	void FireRound( bool impact )
	{
		SetNextFire( Ammo1 == 1 ? EmptyCycle : PrimaryDelay );
		WeaponModel?.Renderer?.Animation.Parameters.TrySet( "last_round", Ammo1 == 1 );
		ShootEffects();
		Launch( AimRay.Forward, impact );
	}

	[Rpc.Host( NetFlags.OwnerOnly )]
	void Launch( Vector3 aim, bool impact )
	{
		if ( !IsActive || nextLaunch > 0 || !(aim.LengthSquared is > 0.99f and < 1.01f) ) return;
		// Shoot1's skip-reload notify cues the holder when another shell is available.
		reloadGesture = EmptyCycle;
		var rotation = Rotation.LookAt( aim );
		var origin = AimRay.Position + rotation * Offset;
		var center = Holder is PlayerController player ? player.WorldTransform.PointToWorld( Vector3.Up * player.CurrentHeight * 0.5f ) : Attacker.WorldPosition;
		var hit = Scene.Trace.Ray( center, origin ).IgnoreGameObjectHierarchy( Attacker ).WithoutTags( "trigger" ).Run();
		bool cat = CatAttached;
		if ( cat ) CatShotsLeft = 0;
		if ( (hit.Hit || hit.StartedSolid) && (hit.Body is null || hit.Body.BodyType == PhysicsBodyType.Static) ) return;
		if ( !TakePrimaryAmmo() ) return;
		nextLaunch = Ammo1 == 0 ? EmptyCycle : PrimaryDelay;
		if ( cat )
		{
			var projectile = (impact ? CatRound : BouncingCatRound).Clone( origin, rotation );
			if ( impact ) projectile.GetComponent<GrenadeCat>().Launch( Attacker );
			else projectile.GetComponent<CatProjectile>().Launch( Attacker, (Holder as PlayerController)?.Velocity ?? Vector3.Zero, CatLauncher.FireMode.BouncyGrenade );
			projectile.NetworkSpawn();
			return;
		}
		var round = Round.Clone( origin, rotation );
		float speed = Holder is PlayerController owner ? Speed + System.MathF.Max( 0, Vector3.Dot( owner.Velocity, aim ) ) * OwnerVelocityScale : Speed * 0.5f;
		round.GetComponent<Grenade>().FireRound( Attacker, aim * speed + Vector3.Up * TossZ, impact );
		round.NetworkSpawn();
	}
}
