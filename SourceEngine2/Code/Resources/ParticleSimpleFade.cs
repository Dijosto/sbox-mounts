using Sandbox;
using System;

namespace SourceEngine2;

[Hide]
public sealed class ParticleSimpleFade : Component
{
	[RequireComponent] public ParticleEffect Effect { get; set; }
	[Property] public float Duration { get; set; }

	protected override void OnEnabled()
	{
		Effect.OnParticleCreated += Initialize;
		Effect.OnStep += Fade;
	}

	protected override void OnDisabled()
	{
		Effect.OnParticleCreated -= Initialize;
		Effect.OnStep -= Fade;
	}

	float InitialAlpha( Particle p ) => Effect.Alpha.Evaluate( p, 8525 );

	void Initialize( Particle p ) => p.Alpha = InitialAlpha( p );

	void Fade( Particle p, float life )
	{
		float remaining = 1 - life;
		if ( Duration <= 0 || remaining >= Duration ) return;
		float t = Math.Clamp( remaining / Duration, 0, 1 );
		p.Alpha = Math.Min( p.Alpha, InitialAlpha( p ) * t * t * (3 - 2 * t) );
	}
}
