namespace Source1;

/// <summary>Expires particles at their authored lifetime on the current simulation step.</summary>
[Category( "Source 1" )]
public sealed class SourceParticleLifespanDecay : ParticleController
{
	protected override void OnParticleStep( Particle particle, float life )
	{
		if ( particle.BornTime + particle.Age >= particle.DeathTime )
			particle.Kill();
	}
}
