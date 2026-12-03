using Sandbox;

namespace UnrealEngine2.Postal2.Weapons;

public sealed class CowHeadWeapon : ThrowableWeapon
{
	[Property] public float LaunchSpeed { get; set; }
	[Property] public float Spin { get; set; }
	[Property] public float ThrowVariation { get; set; }

	protected override bool ReleaseImmediately => false;
	protected override float SpeedScale( ThrowMode mode, bool alternate ) => alternate ? 1 : 1 + Game.Random.Float( 0, ThrowVariation );

	protected override bool CanReleaseAt( Vector3 position )
	{
		var center = Holder is PlayerController player
			? player.WorldTransform.PointToWorld( Vector3.Up * (player.CurrentHeight * 0.5f) )
			: Attacker.WorldPosition;
		var trace = Scene.Trace.Ray( center, position ).IgnoreGameObjectHierarchy( Attacker ).WithoutTags( "trigger" ).Run();
		return !(trace.Hit || trace.StartedSolid) || trace.Body is { BodyType: not PhysicsBodyType.Static };
	}

	protected override void LaunchProjectile( GameObject projectile, Vector3 direction, bool alternate )
	{
		projectile.GetComponent<ThrownCowHead>().Thrower = Attacker;
		var body = projectile.GetComponent<Rigidbody>();
		var speed = LaunchSpeed * (alternate ? 0.15f : 1);
		var motion = Holder is PlayerController player ? player.Velocity : Vector3.Zero;
		body.Velocity = direction * (speed + Vector3.Dot( direction, motion )) + Vector3.Up * (speed * 0.5f);
		float SpinRate() => Game.Random.Float( -Spin, Spin );
		body.AngularVelocity = new( SpinRate(), SpinRate(), SpinRate() );
	}
}
