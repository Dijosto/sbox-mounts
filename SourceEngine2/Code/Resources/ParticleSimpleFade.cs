using Sandbox;
using System;

namespace SourceEngine2;

[Hide]
public class ParticleSimpleFade : Component
{
	[RequireComponent] public ParticleEffect Effect { get; set; }
	[Property] public float Duration { get; set; }
	[Property] public float FadeInDuration { get; set; }
	[Property] public bool FadeInLast { get; set; }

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

	protected float InitialAlpha( Particle p ) => Effect.Alpha.Evaluate( p, 8525 );

	void Initialize( Particle p ) => p.Alpha = InitialAlpha( p );

	protected virtual void Fade( Particle p, float life )
	{
		float remaining = 1 - life;
		float lifetime = p.DeathTime - p.BornTime;
		float age = life * lifetime;
		float step = p.Age - age;
		bool fadeIn = FadeInDuration > 0 && Math.Max( 0, age - step ) < FadeInDuration * lifetime;
		bool fadeOut = Duration > 0 && remaining < Duration;
		if ( !fadeIn && !fadeOut ) return;

		float initial = InitialAlpha( p );
		if ( fadeIn ) p.Alpha = initial * Smooth( life / FadeInDuration );
		if ( fadeOut && !(fadeIn && FadeInLast) )
			p.Alpha = Math.Min( p.Alpha, initial * Smooth( remaining / Duration ) );
	}

	static float Smooth( float t )
	{
		t = Math.Clamp( t, 0, 1 );
		return t * t * (3 - 2 * t);
	}
}
