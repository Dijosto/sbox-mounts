using System.Globalization;

namespace RealVirtuality;

/// <summary>
/// Evaluates an island's wildlife probability expressions. The result has one component each
/// for open ground, meadow and forest.
/// </summary>
internal static class HabitatProbability
{
	internal static Vector3 Read( RvConfig rule, bool nearBody )
	{
		string text = rule.Text( "probability" );
		if ( text is null )
			return Vector3.One * rule.Number( "probability", 0 );
		return Evaluate( text, nearBody );
	}

	// Evaluate clear-weather A3 population rules for the sampled terrain and time of day.
	internal static Vector3 Evaluate( string text, bool nearBody = false, float waterDepth = 0, bool night = false )
	{
		int pos = 0;
		bool valid = true;
		void Skip()
		{
			while ( pos < text.Length && char.IsWhiteSpace( text[pos] ) )
				pos++;
		}

		Vector3 Atom( int depth )
		{
			Skip();
			if ( pos < text.Length && text[pos] == '(' && depth < 32 )
			{
				pos++;
				var value = Sum( depth + 1 );
				Skip();
				if ( pos == text.Length || text[pos++] != ')' )
					valid = false;
				return value;
			}
			int start = pos;
			while ( pos < text.Length && (char.IsLetterOrDigit( text[pos] ) || text[pos] == '.') )
				pos++;
			string token = text[start..pos];
			if ( float.TryParse( token, NumberStyles.Float, CultureInfo.InvariantCulture, out float number ) )
				return Vector3.One * number;
			switch ( token.ToLowerInvariant() )
			{
				case "sea":
					return Vector3.One * (waterDepth > 0 ? 1 : 0);
				case "night":
					return Vector3.One * (night ? 1 : 0);
				case "houses":
				case "rain":
				case "windy":
				case "hills":
					return Vector3.Zero;
				case "trees":
				case "forest":
					return new Vector3( 0, 0, 1 );
				case "meadow":
					return new Vector3( 0, 1, 0 );
				case "deadbody":
					return nearBody ? Vector3.One : Vector3.Zero;
				default:
					valid = false;
					return default;
			}
		}

		Vector3 Interpolate( int depth )
		{
			Skip();
			if ( !text.AsSpan( pos ).StartsWith( "waterDepth", StringComparison.OrdinalIgnoreCase ) )
				return Atom( depth );
			pos += 10;
			Skip();
			if ( !text.AsSpan( pos ).StartsWith( "interpolate", StringComparison.OrdinalIgnoreCase ) )
				return Vector3.One * waterDepth;
			pos += 11;
			Skip();
			int end = text.IndexOf( ']', pos );
			if ( end < 0 || text[pos] != '[' )
			{
				valid = false;
				return default;
			}
			var args = text[(pos + 1)..end].Split( ',' );
			pos = end + 1;
			Span<float> values = stackalloc float[4];
			if ( args.Length != 4 )
			{
				valid = false;
				return default;
			}
			for ( int i = 0; i < 4; i++ )
				if ( !float.TryParse( args[i], NumberStyles.Float, CultureInfo.InvariantCulture, out values[i] ) )
					valid = false;
			if ( !valid || values[0] == values[1] )
				return default;
			float t = Math.Clamp( (waterDepth - values[0]) / (values[1] - values[0]), 0, 1 );
			return Vector3.One * (values[2] + t * (values[3] - values[2]));
		}

		Vector3 Product( int depth )
		{
			var value = Interpolate( depth );
			Skip();
			while ( valid && pos < text.Length && text[pos] == '*' )
			{
				pos++;
				value *= Interpolate( depth );
				Skip();
			}
			return value;
		}

		Vector3 Sum( int depth )
		{
			var value = Product( depth );
			while ( valid && pos < text.Length && text[pos] is '+' or '-' )
			{
				bool add = text[pos++] == '+';
				var term = Product( depth );
				value += add ? term : -term;
			}
			return value;
		}

		var result = Sum( 0 );
		return valid && pos == text.Length ? result : Vector3.Zero;
	}
}
