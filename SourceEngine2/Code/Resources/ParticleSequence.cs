using Sandbox;

namespace SourceEngine2;

[Hide]
public sealed class ParticleSequence : Component
{
	[RequireComponent] public ParticleEffect Effect { get; set; }
	[Property] public int Min { get; set; }
	[Property] public int Max { get; set; }

	protected override void OnEnabled() => Effect.OnParticleCreated += Initialize;
	protected override void OnDisabled() => Effect.OnParticleCreated -= Initialize;

	void Initialize( Particle particle ) => particle.Sequence = Game.Random.Int( Min, Max );
}
