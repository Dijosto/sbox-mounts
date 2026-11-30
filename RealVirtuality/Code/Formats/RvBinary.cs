using System.Text;
using Vec3 = System.Numerics.Vector3;

namespace RealVirtuality;

/// <summary>
/// Reader helpers for the conventions the binary formats share: bounded counts, zero-terminated strings and compressed blocks.
/// </summary>
internal static class RvBinary
{
	/// <param name="minElementBytes">The smallest an element can be on disk, for counts of elements read one by one.
	/// Rejects a count the rest of the stream can't hold before anything is allocated for it.</param>
	public static int Count( this BinaryReader reader, int maximum = 1_000_000, int minElementBytes = 0 )
	{
		int count = reader.ReadInt32();
		if ( (uint)count > maximum || (minElementBytes > 0 && (long)count * minElementBytes > reader.BaseStream.Length - reader.BaseStream.Position) )
			throw new InvalidDataException( $"Invalid count {count} at {reader.BaseStream.Position - 4}." );
		return count;
	}

	public static void Skip( this BinaryReader reader, long size )
	{
		if ( size < 0 || size > reader.BaseStream.Length - reader.BaseStream.Position )
			throw new EndOfStreamException();
		reader.BaseStream.Position += size;
	}

	public static string CString( this BinaryReader reader )
	{
		var value = new StringBuilder();
		while ( value.Length < 4096 )
		{
			byte b = reader.ReadByte();
			if ( b == 0 )
				return value.ToString();
			value.Append( (char)b );
		}
		throw new InvalidDataException( "Oversized Real Virtuality string." );
	}

	public static Vec3 Triple( this BinaryReader reader ) => new( reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle() );

	public static byte[] Block( this BinaryReader reader, int bytes, bool legacy = false, bool compressionFlag = false )
	{
		if ( bytes > 32 * 1024 * 1024 || bytes < 0 )
			throw new InvalidDataException( "Oversized model array." );
		bool compressed = compressionFlag ? bytes > 0 && reader.ReadBoolean() : bytes >= 1024;
		if ( compressed )
			return legacy ? reader.Lzss( bytes, signedChecksum: false ) : LzoBlock.Read( reader, bytes );
		var data = reader.ReadBytes( bytes );
		if ( data.Length != bytes )
			throw new EndOfStreamException();
		return data;
	}

	public static byte[] Lzss( this BinaryReader reader, int size, bool signedChecksum )
	{
		var raw = new byte[size];
		int cursor = 0;
		while ( cursor < raw.Length )
		{
			int flags = reader.ReadByte();
			for ( int bit = 0; bit < 8 && cursor < raw.Length; bit++, flags >>= 1 )
			{
				if ( (flags & 1) != 0 )
				{
					raw[cursor++] = reader.ReadByte();
					continue;
				}
				int distance = reader.ReadByte();
				int token = reader.ReadByte();
				distance |= (token & 0xf0) << 4;
				int length = (token & 15) + 3;
				if ( distance == 0 || length > raw.Length - cursor )
					throw new InvalidDataException( "Invalid LZSS reference." );
				for ( int i = 0; i < length; i++, cursor++ )
					raw[cursor] = cursor < distance ? (byte)0x20 : raw[cursor - distance];
			}
		}
		int checksum = 0;
		foreach ( byte value in raw )
			checksum += signedChecksum ? unchecked((sbyte)value) : (int)value;
		if ( checksum != reader.ReadInt32() )
			throw new InvalidDataException( "Invalid LZSS checksum." );
		return raw;
	}
}
