using Sandbox;

namespace SourceEngine2;

[Hide]
public sealed class ParticleGroundPlacement : Component
{
	[RequireComponent] public ParticleEffect Effect { get; set; }
	[Property] public float TraceLength { get; set; }

	protected override void OnEnabled() => Effect.OnParticleCreated += Place;
	protected override void OnDisabled() => Effect.OnParticleCreated -= Place;

	void Place( Particle particle )
	{
		var end = particle.Position + Vector3.Down * TraceLength;
		var hit = Scene.Trace.Ray( particle.Position, end ).IgnoreDynamic().IgnoreKeyframed().Run();
		particle.Position = particle.StartPosition = hit.Hit ? hit.EndPosition : end;
	}
}
