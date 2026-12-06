using Sandbox;
using System;
using System.Collections.Generic;
using System.Linq;

namespace SourceEngine2;

[Hide]
public sealed class ParticleAlphaCurve : Component
{
	[RequireComponent] public ParticleEffect Effect { get; set; }
	[Property] public Curve Scale { get; set; }
	[Property] public Vector2 Limits { get; set; }

	protected override void OnEnabled() => Effect.OnStep += Apply;
	protected override void OnDisabled() => Effect.OnStep -= Apply;

	void Apply( Particle particle, float life )
	{
		float initial = Effect.Alpha.IsConstant ? Effect.Alpha.ConstantValue : Effect.Alpha.Evaluate( particle, 8525 );
		particle.Alpha = initial * Math.Clamp( Scale.Evaluate( life ), Limits.x, Limits.y );
	}

	internal static bool TryRead( Dictionary<string, object> op, out Curve scale, out Vector2 limits )
	{
		scale = default;
		limits = default;
		if ( op.Keys.Any( key => key is not ("_class" or "m_nOutputField" or "m_nSetMethod" or "m_InputValue") )
			|| Convert.ToInt32( op.GetValueOrDefault( "m_nOutputField" ) ) != 7
			|| op.GetValueOrDefault( "m_nSetMethod" ) is not "PARTICLE_SET_SCALE_INITIAL_VALUE"
			|| op.GetValueOrDefault( "m_InputValue" ) is not Dictionary<string, object> input
			|| input.GetValueOrDefault( "m_nType" ) is not "PF_TYPE_PARTICLE_AGE_NORMALIZED"
			|| input.GetValueOrDefault( "m_nInputMode" ) is not (null or "PF_INPUT_MODE_CLAMPED")
			|| input.GetValueOrDefault( "m_nMapType" ) is not "PF_MAP_TYPE_CURVE"
			|| input.GetValueOrDefault( "m_Curve" ) is not Dictionary<string, object> curve
			|| curve.GetValueOrDefault( "m_spline" ) is not object[] { Length: >= 2 } keys
			|| curve.GetValueOrDefault( "m_tangents" ) is not object[] tangents || tangents.Length != keys.Length
			|| curve.GetValueOrDefault( "m_vDomainMins" ) is not Array { Length: 2 } min
			|| curve.GetValueOrDefault( "m_vDomainMaxs" ) is not Array { Length: 2 } max ) return false;

		limits = new( Convert.ToSingle( min.GetValue( 1 ) ), Convert.ToSingle( max.GetValue( 1 ) ) );
		if ( limits.y < limits.x ) return false;
		var frames = new Curve.Frame[keys.Length];
		for ( int i = 0; i < frames.Length; i++ )
		{
			if ( keys[i] is not Dictionary<string, object> key || tangents[i] is not Dictionary<string, object> tangent
				|| tangent.GetValueOrDefault( "m_nIncomingTangent" ) is not "CURVE_TANGENT_SPLINE"
				|| tangent.GetValueOrDefault( "m_nOutgoingTangent" ) is not "CURVE_TANGENT_SPLINE" ) return false;
			float time = Convert.ToSingle( key.GetValueOrDefault( "x" ) );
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
		scale = new Curve( frames );
		return true;
	}
}
