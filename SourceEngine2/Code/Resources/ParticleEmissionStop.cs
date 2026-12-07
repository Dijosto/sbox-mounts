using Sandbox;
using System.Collections.Generic;

namespace SourceEngine2;

[Hide]
public sealed class ParticleEmissionStop : Component
{
	[RequireComponent] public ParticleEffect Effect { get; set; }
	[Property] public float Duration { get; set; }
	[Property] public bool DestroyParticles { get; set; }

	readonly List<ParticleEmitter> stopped = new();
	float age;

	protected override void OnEnabled()
	{
		age = 0;
		Effect.OnPreStep += Step;
	}

	protected override void OnDisabled()
	{
		Effect.OnPreStep -= Step;
		foreach ( var emitter in stopped )
			if ( emitter.IsValid() ) emitter.Enabled = true;
		stopped.Clear();
	}

	void Step( float delta )
	{
		age += delta;
		if ( age <= Duration ) return;
		Effect.OnPreStep -= Step;
		foreach ( var emitter in GameObject.GetComponentsInChildren<ParticleEmitter>( true ) )
		{
			if ( !emitter.Enabled ) continue;
			stopped.Add( emitter );
			emitter.Enabled = false;
		}

		if ( DestroyParticles )
			foreach ( var effect in GameObject.GetComponentsInChildren<ParticleEffect>( true ) ) effect.Clear();
	}
}
