using Sandbox;
using System;

namespace SourceEngine2;

[Hide]
public sealed class ParticleFade : Component
{
	[RequireComponent] public ParticleEffect Effect { get; set; }
	[Property] public Vector2 FadeIn { get; set; }
	[Property] public Vector2 FadeOut { get; set; }
	[Property] public bool ProportionalIn { get; set; }
	[Property] public bool ProportionalOut { get; set; }
	[Property] public float FadeBias { get; set; } = 0.5f;
	[Property] public bool EaseOut { get; set; }
	[Property] public bool SimpleFadeIn { get; set; }
	[Property] public bool FadeInLast { get; set; }

	protected override void OnEnabled() => Effect.OnStep += Apply;
	protected override void OnDisabled() => Effect.OnStep -= Apply;

	void Apply( Particle particle, float life )
	{
		float lifetime = particle.DeathTime - particle.BornTime;
		float age = life * lifetime;
		float remaining = ProportionalOut ? 1 - life : lifetime - age;
		float draw = FadeIn.x != FadeIn.y || FadeOut.x != FadeOut.y ? particle.Rand() : 0;
		float start = FadeIn.x + (FadeIn.y - FadeIn.x) * draw;
		float end = FadeOut.x + (FadeOut.y - FadeOut.x) * draw;

		// The incoming operator stops writing once the previous step's age in seconds
		// reaches its duration, even when it evaluates the ramp in normalized time.
		float step = particle.Age - age;
		float duration = SimpleFadeIn ? start * lifetime : start;
		bool fadingIn = start > 0 && Math.Max( 0, age - step ) < duration;
		bool fadingOut = end > 0 && remaining < end;
		float scale;
		if ( fadingIn && (!fadingOut || FadeInLast) )
			scale = Smooth( Math.Clamp( (ProportionalIn ? life : age) / start, 0, 1 ) );
		else if ( fadingOut )
		{
			scale = Math.Max( remaining, 0 ) / end;
			if ( EaseOut ) scale = Smooth( scale );
			else if ( FadeBias is > 0 and < 1 && FadeBias != 0.5f )
				scale = scale * (1 - FadeBias) / (FadeBias + (1 - 2 * FadeBias) * scale);
		}
		else if ( particle.Frame <= 1 ) scale = 1;
		else return;

		float initial = Effect.Alpha.IsConstant ? Effect.Alpha.ConstantValue : Effect.Alpha.Evaluate( particle, 8525 );
		particle.Alpha = initial * scale;
	}

	static float Smooth( float t ) => t * t * (3 - 2 * t);
}
