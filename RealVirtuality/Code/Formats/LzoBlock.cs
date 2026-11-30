namespace RealVirtuality;

/// <summary>
/// Reads a lengthless LZO1X block, leaving the reader at the next WRP field.
/// </summary>
internal static class LzoBlock
{
	public static byte[] Read( BinaryReader reader, int size )
	{
		var output = new byte[size];
		ReadInto( reader, output );
		return output;
	}

	public static void ReadInto( BinaryReader reader, Span<byte> output )
	{
		int size = output.Length;
		int position = 0;

		int Length( int value, int mask )
		{
			if ( value != 0 )
				return value;
			int length = mask;
			int next;
			while ( (next = reader.ReadByte()) == 0 )
				length = checked(length + 255);
			return checked(length + next);
		}

		void Literals( Span<byte> target, int count )
		{
			if ( count > size - position )
				throw new InvalidDataException( "Invalid LZO literal length." );
			if ( count == 0 )
				return;
			reader.BaseStream.ReadExactly( target.Slice( position, count ) );
			position += count;
		}

		int token = reader.ReadByte();
		int state = 0;
		if ( token > 17 )
		{
			int count = token - 17;
			Literals( output, count );
			state = Math.Min( count, 4 );
			token = reader.ReadByte();
		}

		while ( true )
		{
			int distance, count, trailing;
			if ( token < 16 && state == 0 )
			{
				Literals( output, checked(Length( token, 15 ) + 3) );
				state = 4;
				token = reader.ReadByte();
				continue;
			}

			if ( token < 16 )
			{
				distance = 1 + (token >> 2) + (reader.ReadByte() << 2);
				count = state == 4 ? 3 : 2;
				if ( state == 4 )
					distance += 2048;
				trailing = token & 3;
			}
			else if ( token >= 64 )
			{
				distance = 1 + ((token >> 2) & 7) + (reader.ReadByte() << 3);
				count = (token >> 5) + 1;
				trailing = token & 3;
			}
			else
			{
				bool far = token < 32;
				int mask = far ? 7 : 31;
				count = checked(Length( token & mask, mask ) + 2);
				int word = reader.ReadUInt16();
				trailing = word & 3;
				distance = word >> 2;
				if ( far )
				{
					distance += (token & 8) << 11;
					if ( distance == 0 )
					{
						if ( count != 3 || position != size )
							throw new InvalidDataException( "Incomplete LZO block." );
						return;
					}
					distance += 16384;
				}
				else
					distance++;
			}

			if ( distance > position || count > size - position )
				throw new InvalidDataException( "Invalid LZO match." );
			// An overlapping match repeats bytes it has just written, so only a distant one can be copied at once.
			if ( distance >= count )
			{
				output.Slice( position - distance, count ).CopyTo( output.Slice( position, count ) );
				position += count;
			}
			else
			{
				for ( int i = 0; i < count; i++, position++ )
					output[position] = output[position - distance];
			}

			Literals( output, trailing );
			state = trailing;
			token = reader.ReadByte();
		}
	}
}
