using Sandbox;

namespace UnrealEngine2.Postal2.Weapons;

public sealed class MolotovFireColumn : Component
{
	[Property] public GameObject Pillar { get; set; }
	[Property] public GameObject Ball { get; set; }
	[Property] public float BallHeight { get; set; }
	[Property] public GameObject GroundFire { get; set; }

	protected override void OnStart()
	{
		if ( Application.IsDedicatedServer ) return;
		var origin = WorldPosition + WorldRotation.Up * (2 * Units.InchesPerUnit);
		var pillar = Pillar.Clone( origin );
		const float radius = 100 * Units.InchesPerUnit;
		var ceiling = Scene.Trace.Ray( origin, origin + Vector3.Up * (BallHeight + radius) ).WithoutTags( "trigger" ).Run();
		float height = BallHeight;
		if ( ceiling.Hit )
		{
			height = System.MathF.Max( radius, ceiling.EndPosition.z - origin.z - radius );
			var particles = pillar.GetComponent<ParticleEffect>();
			var velocity = particles.InitialVelocity;
			var vertical = velocity.Z;
			vertical.Constants *= height / BallHeight;
			velocity.Z = vertical;
			particles.InitialVelocity = velocity;
		}
		Ball.Clone( origin + Vector3.Up * height );
	}

	internal void IgniteGround( GameObject attacker )
	{
		var fire = GroundFire.Clone( WorldPosition + WorldRotation.Up * (2 * Units.InchesPerUnit) );
		fire.GetComponent<GroundFire>().Ignite( attacker );
		fire.NetworkSpawn();
	}
}
