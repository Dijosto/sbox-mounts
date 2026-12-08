using Sandbox;
using System;
using System.Collections.Generic;

namespace SourceEngine2;

internal static class ParticleRadius
{
	public static bool TryRead( Dictionary<string, object> op, out ParticleFloat scale )
	{
		scale = 1;
		foreach ( var (key, value) in op )
		{
			if ( key is "_class" or "m_bEaseInAndOut" ) continue;
			if ( key is not ("m_flStartScale" or "m_flEndScale" or "m_flStartTime" or "m_flEndTime" or "m_flBias")
				|| value is not (float or double or int or long) ) return false;
		}
		float startTime = Number( "m_flStartTime", 0 ), endTime = Number( "m_flEndTime", 1 );
		float start = Number( "m_flStartScale", 1 ), end = Number( "m_flEndScale", 1 );
		float bias = Number( "m_flBias", 0.5f );
		bool ease = op.GetValueOrDefault( "m_bEaseInAndOut" ) is true;
		if ( !(startTime >= 0 && startTime < endTime && endTime <= 1) ) return false;
		// Outside its range the curve holds its endpoint. Before a delayed operator starts the radius is unscaled.
		if ( startTime > 0 && (start != 1 || bias >= 1) || endTime < 1 && ease ) return false;
		if ( start == end || (!ease && bias is < 0 or >= 1) )
		{
			scale = !ease && bias >= 1 ? end : start;
			return true;
		}

		Curve curve;
		if ( ease || bias is 0 or 0.5f )
		{
			var mode = ease ? Curve.HandleMode.Flat : Curve.HandleMode.Linear;
			curve = new Curve( new Curve.Frame( 0, start ) { Mode = mode }, new Curve.Frame( 1, end ) { Mode = mode } );
		}
		else curve = BiasedCurve( start, end, bias );
		curve.TimeRange = new( startTime, endTime );
		scale = new ParticleFloat { Type = ParticleFloat.ValueType.Curve, Evaluation = ParticleFloat.EvaluationType.Life, CurveA = curve };
		return true;

		float Number( string key, float fallback ) => Convert.ToSingle( op.GetValueOrDefault( key ) ?? fallback );
	}

	internal static Curve BiasedCurve( float start, float end, float bias )
	{
		// The native bias is t / (k + (1-k)t). Space Hermite knots geometrically
		// in its denominator so steep biases retain precision at either endpoint.
		double k = (1.0 - bias) / bias;
		int segments = Math.Max( 1, (int)Math.Ceiling( Math.Abs( Math.Log( k ) ) / Math.Log( 1.25 ) ) );
		var frames = new Curve.Frame[segments + 1];
		for ( int i = 0; i <= segments; i++ )
		{
			double den = Math.Pow( k, 1.0 - (double)i / segments );
			double t = (den - k) / (1 - k);
			float slope = (float)((end - start) * k / (den * den));
			frames[i] = new Curve.Frame( (float)t, (float)(start + (end - start) * t / den), -slope, slope );
		}
		return new Curve( frames );
	}
}
