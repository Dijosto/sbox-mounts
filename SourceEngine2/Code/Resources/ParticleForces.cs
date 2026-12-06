using Sandbox;
using System;
using System.Collections.Generic;
using System.Linq;
using BitOperations = System.Numerics.BitOperations;

namespace SourceEngine2;

[Hide]
public sealed class ParticleForces : Component
{
	[RequireComponent] public ParticleEffect Effect { get; set; }
	[Property] public Vector3 Gravity { get; set; }
	[Property] public float Drag { get; set; }
	[Property] public Vector3 Frequency { get; set; }
	[Property] public Vector3 Scale { get; set; }
	[Property] public float MaximumSpeed { get; set; } = -1;

	internal static bool ReadNoise( Dictionary<string, object> op, out Vector3 frequency, out Vector3 scale )
	{
		frequency = new Vector3( 0.02f );
		scale = new Vector3( 1000 );
		if ( op.GetValueOrDefault( "_class" ) is not "C_OP_CurlNoiseForce"
			|| op.Keys.Any( k => k is not ("_class" or "m_vecNoiseFreq" or "m_vecNoiseScale" or "m_flOpStrength") ) ) return false;
		if ( op.TryGetValue( "m_vecNoiseFreq", out var freq ) && !ParticleLiteral.Vector( freq, out frequency ) ) return false;
		if ( op.TryGetValue( "m_vecNoiseScale", out var amplitude ) && !ParticleLiteral.Vector( amplitude, out scale ) ) return false;
		if ( !ParticleLiteral.Scalar( op.GetValueOrDefault( "m_flOpStrength" ) ?? 1, out var strength ) ) return false;
		scale *= strength;
		return true;
	}

	float step, retention;
	protected override void OnEnabled()
	{
		Effect.OnPreStep += Prepare;
		Effect.OnStep += Apply;
	}
	protected override void OnDisabled()
	{
		Effect.OnPreStep -= Prepare;
		Effect.OnStep -= Apply;
	}
	void Prepare( float dt )
	{
		step = dt;
		retention = MathF.Pow( 1 - Drag, 30 * dt );
	}

	void Apply( Particle particle, float life )
	{
		var acceleration = Gravity;
		if ( Scale != Vector3.Zero ) acceleration += Sample( particle.Position * Frequency ) * Scale;
		var velocity = particle.Velocity * retention + acceleration * (step * particle.TimeScale);
		particle.Velocity = MaximumSpeed >= 0 ? velocity.ClampLength( MaximumSpeed ) : velocity;
	}

	// The default direction-noise mode interpolates correlated XYZ values from eight lattice corners.
	static Vector3 Sample( Vector3 p )
	{
		var floor = new Vector3( MathF.Floor( p.x ), MathF.Floor( p.y ), MathF.Floor( p.z ) );
		var f = p - floor;
		int cell = unchecked((int)floor.x + ((int)floor.y << 10) + ((int)floor.z << 20));
		Vector3 Row( int index ) => Vector3.Lerp( Corner( index ), Corner( unchecked(index + 1) ), f.x );
		Vector3 Plane( int index ) => Vector3.Lerp( Row( index ), Row( unchecked(index + 1024) ), f.y );
		return Vector3.Lerp( Plane( cell ), Plane( unchecked(cell + (1 << 20)) ), f.z );
	}

	static Vector3 Corner( int cell )
	{
		unchecked
		{
			uint k = (uint)cell * 0xcc9e2d51u & 0x7fffffffu;
			k = BitOperations.RotateLeft( k, 15 ) * 0x1b873593u & 0x7fffffffu;
			int h = (int)(BitOperations.RotateLeft( k, 13 ) & 0x7fffffffu) * 0x04b2ae35;
			h ^= h >> 16;
			return new Vector3( h & 255, (h >> 8) & 255, (h >> 16) & 255 ) * (2f / 255) - Vector3.One;
		}
	}
}
