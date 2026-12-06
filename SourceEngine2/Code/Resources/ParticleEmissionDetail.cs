using Sandbox;
using System;

namespace SourceEngine2;

[Hide]
public sealed class ParticleEmissionDetail : Component
{
	[ConVar( "source2.particle_detail", Min = 0, Max = 3, Help = "Particle detail for newly enabled mounted effects, from low (0) to ultra (3)." )]
	public static int DetailLevel { get; set; } = 2;

	[Property] public Vector4 Amounts { get; set; }
	[Property] public bool IsBurst { get; set; }

	protected override void OnEnabled()
	{
		var emitter = GetComponent<ParticleEmitter>();
		var amount = Amounts[Math.Clamp( DetailLevel, 0, 3 )];
		if ( IsBurst )
		{
			if ( emitter.Burst.ConstantValue == amount ) return;
			emitter.Burst = amount;
			// An enabled emitter has already sampled its initial burst.
			if ( emitter.Active ) emitter.ResetEmitter();
		}
		else emitter.Rate = amount;
	}
}
