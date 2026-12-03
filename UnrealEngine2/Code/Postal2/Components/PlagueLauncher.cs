using Sandbox;

namespace UnrealEngine2.Postal2.Weapons;

public sealed class PlagueLauncher : CanisterLauncher
{
	protected override void Launch( GameObject round, Vector3 direction, Vector3 ownerVelocity, bool secondary )
	{
		var rocket = round.GetComponent<Rocket>();
		rocket.Attacker = Attacker;
		rocket.Launch( ownerVelocity, 30, powered: true );
	}
}
