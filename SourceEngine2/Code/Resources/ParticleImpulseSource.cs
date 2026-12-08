using Sandbox;
using System;
using System.Collections.Generic;
using System.Linq;

namespace SourceEngine2;

[Hide]
public sealed class ParticleImpulseSource : Component
{
	public enum Kind { Particle, Explosion, Rope }
	public enum Falloff { Linear, Constant }

	[RequireComponent] public ParticleEffect Effect { get; set; }
	[Property] public float Radius { get; set; }
	[Property] public float Magnitude { get; set; }
	[Property] public Kind Type { get; set; }
	[Property] public Falloff Attenuation { get; set; }

	internal static Action<GameObject> Read( Dictionary<string, object> op )
	{
		if ( op.Keys.Any( k => k is not ("_class" or "m_InputRadius" or "m_InputMagnitude" or "m_nImpulseType" or "m_nFalloffFunction" or "m_InputFalloffExp") )
			|| !ParticleLiteral.Scalar( op.GetValueOrDefault( "m_InputRadius" ) ?? 0, out var radius ) || !float.IsFinite( radius ) || radius < 0
			|| !ParticleLiteral.Scalar( op.GetValueOrDefault( "m_InputMagnitude" ) ?? 0, out var magnitude ) || !float.IsFinite( magnitude ) ) return null;

		Kind? type = op.GetValueOrDefault( "m_nImpulseType" ) switch
		{
			null or "IMPULSE_TYPE_PARTICLE_SYSTEM" => Kind.Particle,
			"IMPULSE_TYPE_EXPLOSION" => Kind.Explosion,
			"IMPULSE_TYPE_ROPE" => Kind.Rope,
			_ => null
		};
		Falloff? falloff = op.GetValueOrDefault( "m_nFalloffFunction" ) switch
		{
			null or "PARTICLE_FALLOFF_LINEAR" => Falloff.Linear,
			"PARTICLE_FALLOFF_CONSTANT" => Falloff.Constant,
			_ => null
		};
		if ( type is null || falloff is null ) return null;
		return go =>
		{
			var source = go.AddComponent<ParticleImpulseSource>();
			source.Radius = radius;
			source.Magnitude = magnitude;
			source.Type = type.Value;
			source.Attenuation = falloff.Value;
		};
	}

	protected override void OnEnabled() => Effect.OnParticleCreated += Emit;
	protected override void OnDisabled() => Effect.OnParticleCreated -= Emit;

	void Emit( Particle particle )
	{
		if ( Radius <= 0 || Magnitude == 0 ) return;
		foreach ( var receiver in Scene.GetAllComponents<ParticleImpulseReceiver>() )
			receiver.Apply( this, particle.Position );
	}
}
