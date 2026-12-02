namespace Cyberpunk2077.Red;

/// <summary>
/// REDengine's variable length integer: the first byte holds the sign (bit 7), a continuation flag (bit 6) and
/// 6 value bits; following bytes hold a continuation flag (bit 7) and 7 value bits.
/// </summary>
internal static class RedVlq
{
	/// <summary>
	/// Read the integer at <paramref name="offset"/>, which moves past it.
	/// </summary>
	public static int Read( ReadOnlySpan<byte> data, ref int offset )
	{
		if ( offset < 0 || offset >= data.Length ) throw new InvalidDataException( "Truncated variable length integer." );

		int b = data[offset++];
		var negative = (b & 0x80) != 0;
		long value = b & 0x3F;
		var more = (b & 0x40) != 0;

		for ( var shift = 6; more; shift += 7 )
		{
			if ( offset >= data.Length ) throw new InvalidDataException( "Truncated variable length integer." );
			if ( shift > 27 ) throw new InvalidDataException( "Variable length integer is too long." );

			b = data[offset++];
			value |= (long)(b & 0x7F) << shift;
			more = (b & 0x80) != 0;
		}

		if ( value > int.MaxValue ) throw new InvalidDataException( "Variable length integer is out of range." );
		return negative ? -(int)value : (int)value;
	}
}
