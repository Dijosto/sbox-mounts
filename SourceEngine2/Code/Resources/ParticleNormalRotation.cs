using Sandbox;
using System;
using System.Collections.Generic;
using System.Linq;

namespace SourceEngine2;

[Hide]
public sealed class ParticleNormalRotation : ParticleController
{
	[Property] public Vector3 AxisMin { get; set; }
	[Property] public Vector3 AxisMax { get; set; }
	[Property] public Vector2 Rate { get; set; }
	[Property] public ParticleFloat SpeedScale { get; set; }
	[Property] public bool Normalize { get; set; }

	float step;

	internal static Func<GameObject, ParticleNormalRotation> Read( Dictionary<string, object> op )
	{
		if ( op.Keys.Any( k => k is not ("_class" or "m_nFieldOutput" or "m_vecRotAxisMin" or "m_vecRotAxisMax"
			or "m_flRotRateMin" or "m_flRotRateMax" or "m_flScale" or "m_bNormalize") )
			|| Convert.ToInt32( op.GetValueOrDefault( "m_nFieldOutput" ) ?? 21 ) != 21 ) return null;

		Vector3 low = Vector3.Up, high = Vector3.Up;
		if ( op.TryGetValue( "m_vecRotAxisMin", out var min ) && !ParticleLiteral.Vector( min, out low )
			|| op.TryGetValue( "m_vecRotAxisMax", out var max ) && !ParticleLiteral.Vector( max, out high )
			|| !ParticleLiteral.Scalar( op.GetValueOrDefault( "m_flRotRateMin" ) ?? 180, out var slow )
			|| !ParticleLiteral.Scalar( op.GetValueOrDefault( "m_flRotRateMax" ) ?? 180, out var fast )
			|| !ParticleLiteral.RemappedScalar( op.GetValueOrDefault( "m_flScale" ) ?? 1, null, out var scale, speed: true ) ) return null;
		bool normalize = op.GetValueOrDefault( "m_bNormalize" ) is true;
		return go =>
		{
			var rotation = go.AddComponent<ParticleNormalRotation>();
			rotation.AxisMin = low;
			rotation.AxisMax = high;
			rotation.Rate = new( slow, fast );
			rotation.SpeedScale = scale;
			rotation.Normalize = normalize;
			return rotation;
		};
	}

	protected override void OnBeforeStep( float delta ) => step = delta;

	protected override void OnEnabled()
	{
		base.OnEnabled();
		if ( ParticleEffect is not null ) ParticleEffect.OnParticleCreated += Initialize;
	}

	protected override void OnDisabled()
	{
		if ( ParticleEffect is not null ) ParticleEffect.OnParticleCreated -= Initialize;
		base.OnDisabled();
	}

	void Initialize( Particle p )
	{
		float choice = p.Rand( 8261 );
		p.AddListener( new RotationStep( this, AxisMin.LerpTo( AxisMax, choice ).Normal, float.Lerp( Rate.x, Rate.y, choice ) ), this );
	}

	sealed class RotationStep( ParticleNormalRotation source, Vector3 axis, float rate ) : Particle.BaseListener
	{
		public override void OnEnabled( Particle p ) { }
		public override void OnDisabled( Particle p ) { }
		public override void OnUpdate( Particle p, float delta )
		{
			float angle = rate * source.step * p.TimeScale * source.SpeedScale.Evaluate( p.Velocity.Length, 0 );
			var normal = p.Get<Vector3>( "SourceEngine2.Normal" );
			if ( angle != 0 && axis != Vector3.Zero ) normal = Rotation.FromAxis( axis, angle ) * normal;
			p.Set( "SourceEngine2.Normal", source.Normalize ? normal.Normal : normal );
		}
	}
}
