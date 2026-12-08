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
	[Property] public int AccelerationControlPoint { get; set; } = -1;
	[Property] public Vector3 AccelerationScale { get; set; } = Vector3.One;
	[Property] public float RadialPull { get; set; }
	[Property] public Vector3 TwistAxis { get; set; }
	[Property] public float TwistAmount { get; set; }
	[Property] public bool LocalTwistAxis { get; set; }
	[Property] public float Drag { get; set; }
	[Property] public Vector3 Frequency { get; set; }
	[Property] public Vector3 Scale { get; set; }
	[Property] public float MaximumSpeed { get; set; } = -1;

	internal static bool ReadAcceleration( Dictionary<string, object> op, out int point, out Vector3 scale )
	{
		point = -1;
		scale = Vector3.One;
		return op.Keys.All( k => k is "_class" or "m_nCP" or "m_vecAccel" )
			&& int.TryParse( op.GetValueOrDefault( "m_nCP" )?.ToString(), out var axes ) && axes == -1
			&& op.GetValueOrDefault( "m_vecAccel" ) is Dictionary<string, object> input
			&& input.GetValueOrDefault( "m_nType" ) is "PVEC_TYPE_CP_VALUE"
			&& int.TryParse( (input.GetValueOrDefault( "m_nControlPoint" ) ?? 0).ToString(), out point ) && point >= 0
			&& (!input.TryGetValue( "m_vCPValueScale", out var value ) || ParticleLiteral.Vector( value, out scale ));
	}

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

	// A zero-falloff pull applies the same acceleration at every distance from control point zero.
	internal static bool ReadRadialPull( Dictionary<string, object> op, out float amount )
	{
		amount = 0;
		return op.GetValueOrDefault( "_class" ) is "C_OP_AttractToControlPoint"
			&& op.Keys.All( key => key is "_class" or "m_fForceAmount" or "m_fFalloffPower" )
			&& ParticleLiteral.Scalar( op.GetValueOrDefault( "m_fFalloffPower" ), out var power ) && power == 0
			&& ParticleLiteral.Scalar( op.GetValueOrDefault( "m_fForceAmount" ) ?? 100, out amount ) && float.IsFinite( amount );
	}

	internal static bool ReadTwist( Dictionary<string, object> op, out Vector3 axis, out float amount, out bool local )
	{
		axis = Vector3.Up;
		amount = 0;
		local = op.GetValueOrDefault( "m_bLocalSpace" ) is true;
		return op.GetValueOrDefault( "_class" ) is "C_OP_TwistAroundAxis"
			&& op.Keys.All( key => key is "_class" or "m_TwistAxis" or "m_fForceAmount" or "m_bLocalSpace" or "m_nControlPointNumber" )
			&& Convert.ToInt32( op.GetValueOrDefault( "m_nControlPointNumber" ) ) == 0
			&& (!op.TryGetValue( "m_TwistAxis", out var direction ) || ParticleLiteral.Vector( direction, out axis ))
			&& ParticleLiteral.Scalar( op.GetValueOrDefault( "m_fForceAmount" ) ?? 0, out amount ) && float.IsFinite( amount );
	}

	ParticleControlPoints inputs;
	Vector3 origin, twistAxis, stepGravity;
	float step, retention;
	protected override void OnEnabled()
	{
		if ( AccelerationControlPoint >= 0 ) inputs = Components.GetInAncestorsOrSelf<ParticleControlPoints>();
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
		stepGravity = Gravity;
		if ( AccelerationControlPoint >= 0 ) stepGravity += ParticleControlPoints.Value( inputs, AccelerationControlPoint, WorldPosition ) * AccelerationScale;
		if ( RadialPull != 0 || TwistAmount != 0 ) origin = WorldPosition;
		if ( TwistAmount != 0 ) twistAxis = (LocalTwistAxis ? WorldRotation * TwistAxis : TwistAxis).Normal;
		retention = MathF.Pow( 1 - Drag, 30 * dt );
	}

	void Apply( Particle particle, float life )
	{
		var acceleration = stepGravity;
		if ( RadialPull != 0 ) acceleration += (origin - particle.Position).Normal * RadialPull;
		if ( TwistAmount != 0 )
		{
			const float epsilon = 1.1920929e-7f;
			var offset = particle.Position - origin;
			if ( offset.LengthSquared > epsilon )
			{
				var direction = offset.Normal;
				float alignment = 1 - Vector3.Dot( direction, twistAxis );
				if ( alignment * alignment > epsilon )
					acceleration += Vector3.Cross( direction, twistAxis ) * TwistAmount;
			}
		}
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
