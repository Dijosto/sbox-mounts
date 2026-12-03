using Sandbox;

namespace UnrealEngine2.Base;

/// <summary>Orients a world-space particle's launch velocity once, so it can drift independently of its emitter.</summary>
public sealed class EmitterVelocity : Component
{
	[RequireComponent] public ParticleEffect Effect { get; set; }

	protected override void OnEnabled() => Effect.OnParticleCreated += OrientVelocity;
	protected override void OnDisabled() => Effect.OnParticleCreated -= OrientVelocity;

	void OrientVelocity( Particle particle ) => particle.Velocity = WorldRotation * particle.Velocity;
}
