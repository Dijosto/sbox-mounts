using Sandbox;
using System;

namespace Unity.Base;

/// <summary>
/// Moves an effect's particles the ways Unity does and the engine's effect doesn't: round the effect's middle,
/// straight out from it, and adrift on noise.
/// </summary>
[Title( "Unity Particle Drift" )]
[Category( "Effects" )]
[Icon( "air" )]
public sealed class UnityParticleDrift : ParticleController
{
	/// <summary>
	/// How fast a particle goes round each of the effect's axes, in degrees a second: anything between the two.
	/// </summary>
	[Property] public Vector3 OrbitLow { get; set; }
	[Property] public Vector3 OrbitHigh { get; set; }

	/// <summary>
	/// The point particles go round and move out from, in the effect's space.
	/// </summary>
	[Property] public Vector3 Centre { get; set; }

	/// <summary>
	/// How fast a particle moves away from the centre, in inches a second.
	/// </summary>
	[Property] public ParticleFloat Radial { get; set; } = 0;

	/// <summary>
	/// How far noise moves a particle a second along each of the world's axes, how many times it varies across
	/// an inch, and how fast it moves through the effect.
	/// </summary>
	[Property] public Vector3 Noise { get; set; }
	[Property] public float NoiseFrequency { get; set; }
	[Property] public float NoiseScroll { get; set; }

	// Noise for each axis is read from the same field, this far apart, so that the three don't move together.
	const float Apart = 37.3f;

	// The engine's noise runs from nothing to one: its middle is no movement.
	const float Middle = 0.5f;

	// What each of a particle's own random numbers is drawn by.
	const int OrbitSeed = 4101, RadialSeed = 4102, NoiseSeed = 4103;

	Transform frame;
	float step, time;

	protected override void OnBeforeStep( float delta )
	{
		step = delta;
		time += delta;
		frame = WorldTransform;
	}

	protected override void OnParticleStep( Particle particle, float life )
	{
		if ( step <= 0 || life < 0 ) return;

		var centre = frame.PointToWorld( Centre );
		var offset = particle.Position - centre;
		var turn = Vector3.Lerp( OrbitLow, OrbitHigh, particle.Rand( OrbitSeed ) ) * step;
		if ( !turn.IsNearlyZero() )
		{
			var spin = Rotation.Identity;
			if ( turn.x != 0 ) spin = Rotation.FromAxis( frame.Rotation.Forward, turn.x ) * spin;
			if ( turn.y != 0 ) spin = Rotation.FromAxis( frame.Rotation.Left, turn.y ) * spin;
			if ( turn.z != 0 ) spin = Rotation.FromAxis( frame.Rotation.Up, turn.z ) * spin;
			offset = spin * offset;
			particle.Velocity = spin * particle.Velocity;
		}

		float outward = Radial.Evaluate( life, particle.Rand( RadialSeed ) ) * step;
		if ( outward != 0 ) offset += offset.Normal * outward;
		particle.Position = centre + offset;

		if ( Noise.IsNearlyZero() ) return;
		var at = particle.Position * NoiseFrequency;
		float along = time * NoiseScroll + particle.Rand( NoiseSeed ) * Apart;
		particle.Position += new Vector3(
			Noise.x * (Sandbox.Utility.Noise.Perlin( at.x, at.y, at.z + along ) - Middle),
			Noise.y * (Sandbox.Utility.Noise.Perlin( at.x + Apart, at.y, at.z + along ) - Middle),
			Noise.z * (Sandbox.Utility.Noise.Perlin( at.x, at.y + Apart, at.z + along ) - Middle) ) * (2 * step);
	}
}

/// <summary>
/// Has another effect make particles where this one's are: as each is born, while it lives, or as it dies.
/// Unity calls the other effect a sub-emitter.
/// </summary>
[Title( "Unity Particle Sub-Emitter" )]
[Category( "Effects" )]
[Icon( "call_split" )]
public sealed class UnityParticleSubEmitter : ParticleController
{
	/// <summary>
	/// The effect that makes the particles. It has no emitters of its own.
	/// </summary>
	[Property] public ParticleEffect Target { get; set; }

	/// <summary>
	/// Whether the particles are made as one of this effect's dies, instead of as it is born and while it lives.
	/// </summary>
	[Property] public bool AtDeath { get; set; }

	/// <summary>
	/// How many are made at once for each particle, how many a second while it lives, and the chance a particle
	/// has any made for it.
	/// </summary>
	[Property] public RangedFloat Burst { get; set; }
	[Property] public float Rate { get; set; }
	[Property] public float Chance { get; set; } = 1;

	// Particles are born and die while the effect is stepped, which isn't when another effect can be added to:
	// where they were is kept until the next update.
	readonly System.Collections.Generic.List<Vector3> waiting = [];
	float owed;

	protected override void OnParticleCreated( Particle particle )
	{
		if ( !AtDeath ) Wait( particle.Position );
	}

	protected override void OnParticleDestroyed( Particle particle )
	{
		if ( AtDeath ) Wait( particle.Position );
	}

	void Wait( Vector3 position )
	{
		if ( Burst.Max <= 0 || Random.Shared.NextSingle() > Chance ) return;
		lock ( waiting ) waiting.Add( position );
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( !Target.IsValid() || !ParticleEffect.IsValid() ) return;

		lock ( waiting )
		{
			foreach ( var position in waiting )
			{
				int count = (int)MathF.Round( Burst.GetValue() );
				for ( int i = 0; i < count && !Target.IsFull; i++ ) Target.Emit( position, 0 );
			}
			waiting.Clear();
		}

		if ( AtDeath || Rate <= 0 ) return;
		owed += Rate * Time.Delta * ParticleEffect.TimeScale;
		int each = (int)owed;
		if ( each == 0 ) return;
		owed -= each;
		var live = ParticleEffect.Particles;
		for ( int p = 0; p < live.Count; p++ )
		{
			for ( int i = 0; i < each && !Target.IsFull; i++ ) Target.Emit( live[p].Position, 0 );
		}
	}
}
