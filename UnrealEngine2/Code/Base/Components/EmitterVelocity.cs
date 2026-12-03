using Sandbox;
using UnrealEngine2.Formats;

namespace UnrealEngine2.Base;

/// <summary>Applies the emitter's orientation at birth while particles continue in world space.</summary>
public sealed class EmitterVelocity : Component
{
	[RequireComponent] public ParticleEffect Effect { get; set; }
	[Property] public bool RotateVelocity { get; set; }
	[Property] public float ForwardSpeed { get; set; }

	internal static void Apply( ParticleEffect effect, UnrealParticleEmitter layer, float units, float forwardSpeed = 0 )
	{
		var min = layer.Velocity.Mins * units;
		var max = layer.Velocity.Maxs * units;
		effect.InitialVelocity = new() { X = new( min.x, max.x ), Y = new( min.y, max.y ), Z = new( min.z, max.z ) };
		bool rotate = layer.CoordinateSystem == 0 && layer.RotationSource == 1 && layer.Velocity != default;
		if ( !rotate && forwardSpeed == 0 ) return;
		var launch = effect.GameObject.AddComponent<EmitterVelocity>();
		launch.RotateVelocity = rotate;
		launch.ForwardSpeed = forwardSpeed * units;
	}

	protected override void OnEnabled() => Effect.OnParticleCreated += OrientVelocity;
	protected override void OnDisabled() => Effect.OnParticleCreated -= OrientVelocity;

	void OrientVelocity( Particle particle )
	{
		var rotation = WorldRotation;
		if ( RotateVelocity ) particle.Velocity = rotation * particle.Velocity;
		particle.Velocity += rotation.Forward * ForwardSpeed;
	}
}
