using System.Text;

namespace RealVirtuality;

/// <summary>
/// Offsets refer to the start of the archive. The caller owns the stream.
/// </summary>
internal readonly record struct PboEntry( string Name, long Offset, uint StoredSize, uint OriginalSize, uint Method );

internal sealed class PboDirectory
{
	public string Prefix { get; }
	public IReadOnlyList<PboEntry> Entries { get; }

	PboDirectory( string prefix, List<PboEntry> entries )
	{
		Prefix = prefix;
		Entries = entries.AsReadOnly();
	}

	public static PboDirectory Read( Stream stream )
	{
		stream.Position = 0;
		using var reader = new BinaryReader( stream, Encoding.UTF8, leaveOpen: true );
		var entries = new List<PboEntry>();
		long payloadLength = 0;
		var prefix = string.Empty;
		var first = true;

		while ( true )
		{
			var name = ReadString( reader );
			var method = reader.ReadUInt32();
			var originalSize = reader.ReadUInt32();
			reader.ReadUInt32(); // Reserved
			reader.ReadUInt32(); // Timestamp
			var storedSize = reader.ReadUInt32();

			if ( first && name.Length == 0 && method == 0x56657273 ) // Vers
			{
				for ( var key = ReadString( reader ); key.Length > 0; key = ReadString( reader ) )
				{
					var value = ReadString( reader );
					if ( key.Equals( "prefix", StringComparison.OrdinalIgnoreCase ) )
						prefix = RvUtility.ForwardSlashes( value ).Trim( '/' );
				}
			}
			else if ( name.Length == 0 )
			{
				if ( method != 0 || storedSize != 0 )
					throw new InvalidDataException( "Invalid PBO directory terminator." );
				break;
			}
			else
			{
				entries.Add( new PboEntry( RvUtility.ForwardSlashes( name ), payloadLength, storedSize, originalSize, method ) );
				payloadLength = checked(payloadLength + storedSize);
			}

			first = false;
		}

		var payloadStart = stream.Position;
		if ( payloadLength > stream.Length - payloadStart )
			throw new InvalidDataException( "PBO payload extends beyond the archive." );

		for ( int i = 0; i < entries.Count; i++ )
			entries[i] = entries[i] with { Offset = payloadStart + entries[i].Offset };

		return new PboDirectory( prefix, entries );
	}

	static string ReadString( BinaryReader reader )
	{
		var value = new StringBuilder();
		for ( int i = 0; i < 4096; i++ )
		{
			var b = reader.ReadByte();
			if ( b == 0 )
				return value.ToString();
			value.Append( (char)b );
		}

		throw new InvalidDataException( "Unterminated or oversized PBO directory string." );
	}
}
