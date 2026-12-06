using Sandbox;
using System;

namespace SourceEngine2;

[Hide]
public sealed class ParticleDrag : Component
{
	[RequireComponent] public ParticleEffect Effect { get; set; }
	[Property] public float Drag { get; set; }

	float retention;

	protected override void OnEnabled()
	{
		Effect.OnPreStep += Prepare;
		Effect.OnStep += Apply;
	}

	protected override void OnDisabled()
	{
		Effect.OnPreStep -= Prepare;
		Effect.OnStep -= Apply;
	}

	// Drag is the fraction lost in 1/30 second, applied before gravity and integration.
	void Prepare( float dt ) => retention = MathF.Pow( 1 - Drag, 30 * dt );
	void Apply( Particle particle, float life ) => particle.Velocity *= retention;
}
