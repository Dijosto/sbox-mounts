using Sandbox;

namespace SourceEngine2;

[Hide]
public sealed class ParticleSpriteNormal : Component
{
	[RequireComponent] public ParticleEffect Effect { get; set; }
	[Property] public Vector3 DefaultNormal { get; set; } = Vector3.Up;

	protected override void OnEnabled() => Effect.OnParticleCreated += Initialize;
	protected override void OnDisabled() => Effect.OnParticleCreated -= Initialize;

	void Initialize( Particle particle )
	{
		var normal = particle.Get<Vector3>( "SourceEngine2.Normal" );
		Align( particle, normal.LengthSquared > 0 ? normal : DefaultNormal );
	}

	internal static void Align( Particle particle, Vector3 normal )
	{
		// Particle-aligned sprites lie in the local YZ plane. Keep their authored roll around its normal.
		var angles = normal.EulerAngles;
		particle.StartAngles.pitch = particle.Angles.pitch = angles.pitch;
		particle.StartAngles.yaw = particle.Angles.yaw = angles.yaw;
	}
}
