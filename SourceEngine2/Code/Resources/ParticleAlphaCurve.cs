using Sandbox;
using System;
using System.Collections.Generic;

namespace SourceEngine2;

[Hide]
public sealed class ParticleAlphaCurve : Component
{
	public record struct ControlPointInput( int Point, int Axis, Curve Curve, Vector2 Limits );
	const string InitialAlpha = "SourceEngine2.InitialAlpha";

	[Property] public ControlPointInput? Initial { get; set; }
	ParticleControlPoints inputs;

	[RequireComponent] public ParticleEffect Effect { get; set; }
	[Property] public Curve Scale { get; set; }
	[Property] public Vector2 Limits { get; set; }

	protected override void OnEnabled()
	{
		if ( Initial.HasValue )
		{
			inputs = Components.GetInAncestorsOrSelf<ParticleControlPoints>();
			Effect.OnParticleCreated += Initialize;
		}
		Effect.OnStep += Apply;
	}

	protected override void OnDisabled()
	{
		Effect.OnParticleCreated -= Initialize;
		Effect.OnStep -= Apply;
	}

	void Initialize( Particle particle )
	{
		var input = Initial.Value;
		float value = ParticleControlPoints.Value( inputs, input.Point, WorldPosition )[input.Axis];
		particle.Alpha = Math.Clamp( input.Curve.Evaluate( value ), input.Limits.x, input.Limits.y );
		particle.Set( InitialAlpha, particle.Alpha );
	}

	void Apply( Particle particle, float life )
	{
		float initial = Initial.HasValue ? particle.Get<float>( InitialAlpha ) : Effect.Alpha.IsConstant ? Effect.Alpha.ConstantValue : Effect.Alpha.Evaluate( particle, 8525 );
		particle.Alpha = initial * Math.Clamp( Scale.Evaluate( life ), Limits.x, Limits.y );
	}

	internal static bool TryRead( Dictionary<string, object> input, out Curve scale, out Vector2 limits )
	{
		scale = default;
		limits = default;
		if ( input.GetValueOrDefault( "m_nInputMode" ) is not (null or "PF_INPUT_MODE_CLAMPED")
			|| input.GetValueOrDefault( "m_nMapType" ) is not "PF_MAP_TYPE_CURVE"
			|| input.GetValueOrDefault( "m_Curve" ) is not Dictionary<string, object> curve
			|| curve.GetValueOrDefault( "m_spline" ) is not object[] { Length: >= 2 } keys
			|| curve.GetValueOrDefault( "m_tangents" ) is not object[] tangents || tangents.Length != keys.Length
			|| curve.GetValueOrDefault( "m_vDomainMins" ) is not Array { Length: 2 } min
			|| curve.GetValueOrDefault( "m_vDomainMaxs" ) is not Array { Length: 2 } max ) return false;

		limits = new( Convert.ToSingle( min.GetValue( 1 ) ), Convert.ToSingle( max.GetValue( 1 ) ) );
		if ( limits.y < limits.x ) return false;
		float start = Convert.ToSingle( min.GetValue( 0 ) ), end = Convert.ToSingle( max.GetValue( 0 ) );
		if ( !(end > start) ) return false;
		var frames = new Curve.Frame[keys.Length];
		for ( int i = 0; i < frames.Length; i++ )
		{
			if ( keys[i] is not Dictionary<string, object> key || tangents[i] is not Dictionary<string, object> tangent
				|| tangent.GetValueOrDefault( "m_nIncomingTangent" ) is not "CURVE_TANGENT_SPLINE"
				|| tangent.GetValueOrDefault( "m_nOutgoingTangent" ) is not "CURVE_TANGENT_SPLINE" ) return false;
			float time = (Convert.ToSingle( key.GetValueOrDefault( "x" ) ) - start) / (end - start);
			if ( i > 0 ) time = Math.Max( time, frames[i - 1].Time + 0.0001f );
			frames[i] = new( time, Convert.ToSingle( key.GetValueOrDefault( "y" ) ) );
		}
		for ( int i = 0; i < frames.Length; i++ )
		{
			var previous = frames[Math.Max( i - 1, 0 )];
			var next = frames[Math.Min( i + 1, frames.Length - 1 )];
			float slope = (next.Value - previous.Value) / (next.Time - previous.Time);
			frames[i].In = -slope;
			frames[i].Out = slope;
		}
		scale = new Curve( frames ) { TimeRange = new( start, end ) };
		return true;
	}
}
