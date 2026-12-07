using Sandbox;

namespace SourceEngine2;

[Hide]
public sealed class ParticleVelocityNoise : Component
{
	[RequireComponent] public ParticleEffect Effect { get; set; }
	[Property] public Vector3 Minimum { get; set; }
	[Property] public Vector3 Maximum { get; set; }
	[Property] public float SpatialFrequency { get; set; }
	[Property] public float TemporalFrequency { get; set; }

	float started;

	protected override void OnEnabled()
	{
		started = Time.Now;
		Effect.OnParticleCreated += Initialize;
	}

	protected override void OnDisabled() => Effect.OnParticleCreated -= Initialize;

	void Initialize( Particle particle )
	{
		var position = particle.Position * SpatialFrequency + Vector3.One * ((particle.BornTime - started) * TemporalFrequency);
		var span = Maximum - Minimum;
		var velocity = Minimum;
		if ( span.x != 0 ) velocity.x += span.x * ParticleValueNoise.Sample( position );
		if ( span.y != 0 ) velocity.y += span.y * ParticleValueNoise.Sample( position + ParticleValueNoise.SecondOffset );
		if ( span.z != 0 ) velocity.z += span.z * ParticleValueNoise.Sample( position + ParticleValueNoise.ThirdOffset );
		particle.Velocity += velocity;
	}
}
