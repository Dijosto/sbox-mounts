using Sandbox;
using System;
using System.Collections.Generic;

namespace SourceEngine2;

internal static class ParticleLiteral
{
	public static bool Color24( object value, out Color color )
	{
		color = Color.White;
		if ( value is null ) return true;
		// Some compiled colors pad RGB with an unused fourth lane.
		if ( value is not Array { Length: 3 or 4 } lanes ) return false;
		color = new Color( Convert.ToSingle( lanes.GetValue( 0 ) ) / 255, Convert.ToSingle( lanes.GetValue( 1 ) ) / 255,
			Convert.ToSingle( lanes.GetValue( 2 ) ) / 255 );
		return true;
	}

	public static bool ColorScale( Dictionary<string, object> renderer, out Color color )
	{
		color = Color.White;
		return !renderer.TryGetValue( "m_vecColorScale", out var value )
			|| value is Dictionary<string, object> input && input.GetValueOrDefault( "m_nType" ) is "PVEC_TYPE_LITERAL_COLOR"
			&& Color24( input.GetValueOrDefault( "m_LiteralColor" ), out color );
	}

	public static bool Scalar( object value, out float number )
	{
		number = 0;
		if ( value is Dictionary<string, object> input )
		{
			if ( input.GetValueOrDefault( "m_nType" ) is not "PF_TYPE_LITERAL"
				|| input.GetValueOrDefault( "m_nMapType" ) is not (null or "PF_MAP_TYPE_DIRECT") ) return false;
			value = input.GetValueOrDefault( "m_flLiteralValue" ) ?? 0;
		}
		if ( value is not (int or long or float or double) ) return false;
		number = Convert.ToSingle( value );
		return true;
	}

	internal static bool RemappedScalar( object value, int? attribute, out ParticleFloat result, bool speed = false )
	{
		result = 0;
		if ( Scalar( value, out float constant ) )
		{
			result = constant;
			return true;
		}
		if ( value is not Dictionary<string, object> input || input.GetValueOrDefault( "m_nInputMode" ) is not (null or "PF_INPUT_MODE_CLAMPED")
			|| input.GetValueOrDefault( "m_nMapType" ) is not ("PF_MAP_TYPE_REMAP" or "PF_MAP_TYPE_REMAP_BIASED") ) return false;
		bool literal = input.GetValueOrDefault( "m_nType" ) is "PF_TYPE_LITERAL";
		if ( !literal && (attribute.HasValue
			? input.GetValueOrDefault( "m_nType" ) is not "PF_TYPE_PARTICLE_FLOAT" || Number( "m_nScalarAttribute", 3 ) != attribute
			: !Equals( input.GetValueOrDefault( "m_nType" ), speed ? "PF_TYPE_PARTICLE_SPEED" : "PF_TYPE_PARTICLE_AGE_NORMALIZED" )) ) return false;
		float low = Number( "m_flInput0", 0 ), high = Number( "m_flInput1", 1 );
		if ( !(low < high) ) return false;
		float start = Number( "m_flOutput0", 0 ), end = Number( "m_flOutput1", 1 );
		float bias = 0.5f;
		if ( input.GetValueOrDefault( "m_nMapType" ) is "PF_MAP_TYPE_REMAP_BIASED" )
		{
			if ( input.GetValueOrDefault( "m_nBiasType" ) is not (null or "PF_BIAS_TYPE_STANDARD") ) return false;
			bias = (Number( "m_flBiasParameter", 0 ) + 1) * 0.5f;
		}
		if ( bias <= 0 || bias >= 1 || start == end ) result = bias >= 1 ? end : start;
		else
		{
			var curve = bias == 0.5f ? new Curve( new Curve.Frame( 0, start ) { Mode = Curve.HandleMode.Linear },
				new Curve.Frame( 1, end ) { Mode = Curve.HandleMode.Linear } ) : ParticleRadius.BiasedCurve( start, end, bias );
			curve.TimeRange = new( low, high );
			result = literal ? curve.Evaluate( Number( "m_flLiteralValue", 0 ) ) : new ParticleFloat { Type = ParticleFloat.ValueType.Curve, CurveA = curve };
		}
		return true;

		float Number( string key, float fallback ) => Convert.ToSingle( input.GetValueOrDefault( key ) ?? fallback );
	}

	public static bool Vector( object value, out Vector3 vector )
	{
		vector = default;
		if ( value is Dictionary<string, object> input )
		{
			if ( input.GetValueOrDefault( "m_nType" ) is not "PVEC_TYPE_LITERAL" ) return false;
			value = input.GetValueOrDefault( "m_vLiteralValue" );
		}
		if ( value is not Array { Length: 3 } lanes ) return false;
		vector = new( Convert.ToSingle( lanes.GetValue( 0 ) ), Convert.ToSingle( lanes.GetValue( 1 ) ), Convert.ToSingle( lanes.GetValue( 2 ) ) );
		return true;
	}
}
