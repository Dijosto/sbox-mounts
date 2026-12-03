using Sandbox;

namespace UnrealEngine2.Postal2.Weapons;

public abstract class RocketLauncher : Weapon
{
	[Property] public Vector3 Offset { get; set; }

	protected bool LaunchRocket( GameObject prefab, Vector3 direction, GameObject target, Vector3 projected, float charge )
	{
		var rotation = Rotation.LookAt( direction );
		var position = AimRay.Position + rotation * Offset;
		var center = Holder is PlayerController player ? player.WorldTransform.PointToWorld( Vector3.Up * player.CurrentHeight * 0.5f ) : Attacker.WorldPosition;
		var hit = Scene.Trace.Ray( center, position ).IgnoreGameObjectHierarchy( Attacker ).WithoutTags( "trigger" ).Run();
		if ( (hit.Hit || hit.StartedSolid) && (hit.Body is null || hit.Body.BodyType == PhysicsBodyType.Static) ) return false;

		var rocket = prefab.Clone( position, rotation );
		var flight = rocket.GetComponent<Rocket>();
		flight.Attacker = Attacker;
		if ( flight is SeekingRocket seeker ) seeker.Acquire( target, projected );
		flight.Launch( Holder is PlayerController owner ? owner.Velocity : Vector3.Zero, charge );
		rocket.NetworkSpawn();
		return true;
	}
}
