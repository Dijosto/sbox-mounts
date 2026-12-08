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
