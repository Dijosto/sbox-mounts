using Sandbox;
using System;
using System.Collections.Generic;
using System.Linq;

namespace SourceEngine2;

[Hide]
public sealed class ParticleImpulseReceiver : Component
{
	[RequireComponent] public ParticleEffect Effect { get; set; }
	[Property] public bool Particles { get; set; } = true;
	[Property] public bool Explosions { get; set; } = true;
	[Property] public bool Ropes { get; set; } = true;
	[Property] public bool RopeZOnly { get; set; } = true;
	[Property] public float Scale { get; set; } = 1;

	internal static Action<GameObject> Read( Dictionary<string, object> op )
	{
		if ( op.Any( kv => kv.Key is not ("_class" or "m_flForceScale")
			&& !(kv.Value is bool && kv.Key is ("m_bRopes" or "m_bRopesZOnly" or "m_bExplosions" or "m_bParticles")) )
			|| !ParticleLiteral.Scalar( op.GetValueOrDefault( "m_flForceScale" ) ?? 1, out var scale ) || !float.IsFinite( scale ) ) return null;
		return go =>
		{
			var receiver = go.AddComponent<ParticleImpulseReceiver>();
			receiver.Scale = scale;
			receiver.Ropes = op.GetValueOrDefault( "m_bRopes" ) is not false;
			receiver.RopeZOnly = op.GetValueOrDefault( "m_bRopesZOnly" ) is not false;
			receiver.Explosions = op.GetValueOrDefault( "m_bExplosions" ) is not false;
			receiver.Particles = op.GetValueOrDefault( "m_bParticles" ) is not false;
		};
	}

	internal void Apply( ParticleImpulseSource source, Vector3 origin )
	{
		bool rope = source.Type == ParticleImpulseSource.Kind.Rope;
		if ( rope && !Ropes || source.Type == ParticleImpulseSource.Kind.Particle && !Particles
			|| source.Type == ParticleImpulseSource.Kind.Explosion && !Explosions ) return;
		float radiusSquared = source.Radius * source.Radius;
		float magnitude = source.Magnitude * Scale;
		foreach ( var particle in Effect.Particles )
		{
			var offset = particle.Position - origin;
			float squared = offset.LengthSquared;
			if ( squared <= 0 || squared > radiusSquared ) continue;
			float distance = MathF.Sqrt( squared );
			float weight = source.Attenuation == ParticleImpulseSource.Falloff.Linear ? 1 - distance / source.Radius : 1;
			if ( rope && RopeZOnly ) offset = Vector3.Up * offset.z;
			particle.Velocity += offset * (magnitude * weight / distance);
		}
	}
}
