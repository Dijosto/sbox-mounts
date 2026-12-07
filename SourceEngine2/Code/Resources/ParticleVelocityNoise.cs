using Sandbox;
using System;
using System.Numerics;

namespace SourceEngine2;

[Hide]
public sealed class ParticleVelocityNoise : Component
{
	[RequireComponent] public ParticleEffect Effect { get; set; }
	[Property] public Vector3 Minimum { get; set; }
	[Property] public Vector3 Maximum { get; set; }
	[Property] public float SpatialFrequency { get; set; }
	[Property] public float TemporalFrequency { get; set; }

	float started;

	protected override void OnEnabled()
	{
		started = Time.Now;
		Effect.OnParticleCreated += Initialize;
	}

	protected override void OnDisabled() => Effect.OnParticleCreated -= Initialize;

	void Initialize( Particle particle )
	{
		var position = particle.Position * SpatialFrequency + Vector3.One * ((particle.BornTime - started) * TemporalFrequency);
		var span = Maximum - Minimum;
		var velocity = Minimum;
		if ( span.x != 0 ) velocity.x += span.x * Sample( position );
		if ( span.y != 0 ) velocity.y += span.y * Sample( position + new Vector3( 100000.5f, 300000.25f, 9000001f ) );
		if ( span.z != 0 ) velocity.z += span.z * Sample( position + new Vector3( 110000.25f, 310000.75f, 9100000f ) );
		particle.Velocity += velocity;
	}

	// Unsigned value noise maps directly onto the authored velocity interval.
	static float Sample( Vector3 p )
	{
		var floor = new Vector3( MathF.Floor( p.x ), MathF.Floor( p.y ), MathF.Floor( p.z ) );
		var f = p - floor;
		int cell = unchecked((int)floor.x + ((int)floor.y << 10) + ((int)floor.z << 20));
		float Row( int i ) => float.Lerp( Corner( i ), Corner( unchecked(i + 1) ), f.x );
		float Plane( int i ) => float.Lerp( Row( i ), Row( unchecked(i + 1024) ), f.y );
		return float.Lerp( Plane( cell ), Plane( unchecked(cell + (1 << 20)) ), f.z );
	}

	static float Corner( int cell )
	{
		unchecked
		{
			uint k = (uint)cell * 0xcc9e2d51u & 0x7fffffffu;
			k = BitOperations.RotateLeft( k, 15 ) * 0x1b873593u & 0x7fffffffu;
			int h = (int)(BitOperations.RotateLeft( k, 13 ) * 5u + 0xe6546b64u);
			h = ((h ^ (h >> 16)) & int.MaxValue) * 0x04b2ae35;
			return ((h ^ (h >> 16)) & 65535) / 65535f;
		}
	}
}
