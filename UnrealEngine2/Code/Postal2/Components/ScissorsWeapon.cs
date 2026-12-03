using Sandbox;

namespace UnrealEngine2.Postal2.Weapons;

public sealed class ScissorsWeapon : ThrowableWeapon
{
	protected override void LaunchProjectile( GameObject projectile, Vector3 direction, bool alternate )
	{
		var scissors = projectile.GetComponent<ThrownScissors>();
		if ( !Networking.IsActive && GameObject.PrefabInstanceSource is { Length: > 0 } source ) scissors.Pickup = GameObject.GetPrefab( source );
		scissors.Launch( Attacker, direction, Holder is PlayerController player ? player.Velocity : Vector3.Zero );
	}
}
