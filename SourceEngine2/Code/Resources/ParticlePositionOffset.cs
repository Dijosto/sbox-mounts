using Sandbox;

namespace SourceEngine2;

[Hide]
public sealed class ParticlePositionOffset : Component
{
	[RequireComponent] public ParticleEffect Effect { get; set; }
	[Property] public ParticleVector3 Offset { get; set; }

	protected override void OnEnabled() => Effect.OnParticleCreated += Initialize;
	protected override void OnDisabled() => Effect.OnParticleCreated -= Initialize;

	void Initialize( Particle particle )
	{
		var offset = Offset.Evaluate( particle, 2731 );
		particle.Position += offset;
		particle.StartPosition += offset;
	}
}
