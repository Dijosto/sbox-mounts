using Sandbox;

namespace SourceEngine2;

[Hide]
public sealed class ParticleLocalVelocity : Component
{
	[RequireComponent] public ParticleEffect Effect { get; set; }
	[Property] public Vector3 Minimum { get; set; }
	[Property] public Vector3 Maximum { get; set; }

	protected override void OnEnabled() => Effect.OnParticleCreated += Initialize;
	protected override void OnDisabled() => Effect.OnParticleCreated -= Initialize;

	void Initialize( Particle particle )
	{
		var sample = new Vector3( Game.Random.Float(), Game.Random.Float(), Game.Random.Float() );
		particle.Velocity += WorldRotation * (Minimum + (Maximum - Minimum) * sample);
	}
}
