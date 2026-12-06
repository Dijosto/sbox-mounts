using Sandbox;
using System;

namespace SourceEngine2;

[Hide]
public sealed class ParticleFadeOut : Component
{
	[RequireComponent] public ParticleEffect Effect { get; set; }
	[Property] public Vector2 Duration { get; set; }
	[Property] public bool Ease { get; set; }
	[Property] public bool Proportional { get; set; }

	protected override void OnEnabled() => Effect.OnStep += Apply;
	protected override void OnDisabled() => Effect.OnStep -= Apply;

	void Apply( Particle particle, float life )
	{
		float duration = Duration.x;
		if ( duration != Duration.y ) duration += (Duration.y - duration) * particle.Rand();
		float remaining = 1 - life;
		if ( !Proportional ) remaining *= particle.DeathTime - particle.BornTime;
		float alpha = Effect.Alpha.IsConstant ? Effect.Alpha.ConstantValue : Effect.Alpha.Evaluate( particle, 8525 );
		if ( remaining < duration && duration > 0 )
		{
			float t = Math.Max( remaining, 0 ) / duration;
			alpha *= Ease ? t * t * (3 - 2 * t) : t;
		}
		particle.Alpha = alpha;
	}
}
