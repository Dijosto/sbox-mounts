using System.Globalization;

namespace RealVirtuality;

/// <summary>
/// Evaluates the arithmetic a config can leave in a number's place, such as "cos(15)*2.4".
/// The binarizer stores anything it didn't fold into a constant as text.
/// </summary>
internal static class RvArithmetic
{
	const int MaxDepth = 32;

	/// <summary>
	/// The value of an expression, or the fallback when the text isn't one.
	/// </summary>
	/// <param name="leading">Accept an expression followed by other text, so that "0.7.0" is 0.7.</param>
	public static float Evaluate( string text, float fallback = 0, bool leading = false )
	{
		int pos = 0;
		bool valid = true;

		float result = Sum( 0 );
		Skip();
		if ( !leading && pos != text.Length )
			return fallback;

		return valid && float.IsFinite( result ) ? result : fallback;

		void Skip()
		{
			while ( pos < text.Length && char.IsWhiteSpace( text[pos] ) )
				pos++;
		}

		bool Take( char symbol )
		{
			Skip();
			if ( pos == text.Length || text[pos] != symbol )
				return false;

			pos++;
			return true;
		}

		float Sum( int depth )
		{
			float value = Product( depth );
			while ( valid )
			{
				if ( Take( '+' ) )
					value += Product( depth );
				else if ( Take( '-' ) )
					value -= Product( depth );
				else
					break;
			}

			return value;
		}

		float Product( int depth )
		{
			float value = Unary( depth );
			while ( valid )
			{
				if ( Take( '*' ) )
					value *= Unary( depth );
				else if ( Take( '/' ) )
					value /= Unary( depth );
				else
					break;
			}

			return value;
		}

		// A loop, since a long run of signs would otherwise recurse without bound.
		float Unary( int depth )
		{
			bool negate = false;
			while ( true )
			{
				if ( Take( '-' ) )
					negate = !negate;
				else if ( !Take( '+' ) )
					break;
			}

			float value = Atom( depth );
			if ( Take( '^' ) )
			{
				if ( depth >= MaxDepth )
				{
					valid = false;
					return 0;
				}
				value = MathF.Pow( value, Unary( depth + 1 ) );
			}
			return negate ? -value : value;
		}

		float Group( int depth )
		{
			if ( depth >= MaxDepth )
			{
				valid = false;
				return 0;
			}

			float value = Sum( depth + 1 );
			valid &= Take( ')' );
			return value;
		}

		float Atom( int depth )
		{
			if ( Take( '(' ) )
				return Group( depth );

			int start = pos;
			if ( pos < text.Length && char.IsLetter( text[pos] ) )
			{
				while ( pos < text.Length && char.IsLetterOrDigit( text[pos] ) )
					pos++;

				string name = text[start..pos];
				if ( !Take( '(' ) )
				{
					valid = false;
					return 0;
				}

				return Call( name, Group( depth ) );
			}

			return Number();
		}

		float Number()
		{
			int start = pos;
			while ( pos < text.Length && char.IsAsciiDigit( text[pos] ) )
				pos++;

			if ( pos < text.Length && text[pos] == '.' )
			{
				pos++;
				while ( pos < text.Length && char.IsAsciiDigit( text[pos] ) )
					pos++;
			}

			int mantissa = pos;
			if ( pos < text.Length && text[pos] is 'e' or 'E' )
			{
				pos++;
				if ( pos < text.Length && text[pos] is '+' or '-' )
					pos++;

				int digits = pos;
				while ( pos < text.Length && char.IsAsciiDigit( text[pos] ) )
					pos++;

				if ( pos == digits )
					pos = mantissa;
			}

			if ( !float.TryParse( text.AsSpan( start, pos - start ), NumberStyles.Float, CultureInfo.InvariantCulture, out float value ) )
				valid = false;

			return value;
		}

		// Angles are in degrees, as they are in the game's scripting.
		float Call( string name, float argument )
		{
			switch ( name.ToLowerInvariant() )
			{
				case "sin":
					return MathF.Sin( argument * MathF.PI / 180 );
				case "cos":
					return MathF.Cos( argument * MathF.PI / 180 );
				case "tan":
					return MathF.Tan( argument * MathF.PI / 180 );
				case "sqrt":
					return MathF.Sqrt( argument );
				case "abs":
					return MathF.Abs( argument );
				default:
					valid = false;
					return 0;
			}
		}
	}
}
