using Sandbox;

namespace UnrealEngine2.Postal2.Weapons;

public abstract class MatchWeapon : Weapon
{
	[Property] public GameObject Projectile { get; set; }
	[Property] public Vector3 Offset { get; set; }
	[Property] public float StrikeDuration { get; set; }
	[Property] public float Release { get; set; }
	TimeUntil? release;

	protected void StrikeMatch( bool primary )
	{
		SetNextFire( StrikeDuration );
		release = Release;
		if ( primary ) ShootEffects();
		else WeaponModel?.Renderer?.Animation.Parameters.TryTrigger( "Shoot2" );
	}


	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( release is not { } remaining || remaining > 0 ) return;
		release = null;
		if ( IsActive ) Toss( AimRay.Forward );
	}

	[Rpc.Host( NetFlags.OwnerOnly )]
	void Toss( Vector3 direction )
	{
		if ( !IsActive || !(direction.LengthSquared is > 0.99f and < 1.01f) ) return;
		var rotation = Rotation.LookAt( direction );
		var origin = AimRay.Position + rotation * Offset;
		var hit = Scene.Trace.Ray( Attacker.WorldPosition, origin ).IgnoreGameObjectHierarchy( Attacker ).WithoutTags( "trigger" ).Run();
		if ( hit.Hit && (hit.Body is null || hit.Body.BodyType == PhysicsBodyType.Static) ) return;
		var match = Projectile.Clone( origin, rotation );
		match.GetComponent<ThrownMatch>().Launch( Attacker );
		match.NetworkSpawn();
	}

	protected override void OnHolstered()
	{
		release = null;
		base.OnHolstered();
	}
}
