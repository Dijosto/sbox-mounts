using System;
using System.Buffers.Binary;
using System.IO;
using System.Text;

namespace Unity.Formats;

/// <summary>
/// Reads little-endian values from a block of memory.
/// </summary>
internal ref struct ByteReader( ReadOnlySpan<byte> data )
{
	readonly ReadOnlySpan<byte> data = data;
	public int Position;

	public readonly int Remaining => data.Length - Position;

	public ReadOnlySpan<byte> ReadSpan( int count )
	{
		if ( count < 0 || count > Remaining ) throw new EndOfStreamException();
		var span = data.Slice( Position, count );
		Position += count;
		return span;
	}

	public byte ReadByte() => ReadSpan( 1 )[0];
	public bool ReadBoolean() => ReadByte() != 0;
	public short ReadInt16() => BinaryPrimitives.ReadInt16LittleEndian( ReadSpan( 2 ) );
	public ushort ReadUInt16() => BinaryPrimitives.ReadUInt16LittleEndian( ReadSpan( 2 ) );
	public int ReadInt32() => BinaryPrimitives.ReadInt32LittleEndian( ReadSpan( 4 ) );
	public uint ReadUInt32() => BinaryPrimitives.ReadUInt32LittleEndian( ReadSpan( 4 ) );
	public long ReadInt64() => BinaryPrimitives.ReadInt64LittleEndian( ReadSpan( 8 ) );
	public ulong ReadUInt64() => BinaryPrimitives.ReadUInt64LittleEndian( ReadSpan( 8 ) );
	public float ReadSingle() => BinaryPrimitives.ReadSingleLittleEndian( ReadSpan( 4 ) );
	public double ReadDouble() => BinaryPrimitives.ReadDoubleLittleEndian( ReadSpan( 8 ) );

	public T[] ReadArray<T>( int count ) where T : unmanaged
	{
		var values = new T[count];
		var bytes = ReadSpan( Buffer.ByteLength( values ) ).ToArray();
		Buffer.BlockCopy( bytes, 0, values, 0, bytes.Length );
		return values;
	}

	public string ReadCString()
	{
		var rest = data[Position..];
		int length = rest.IndexOf( (byte)0 );
		if ( length < 0 ) throw new EndOfStreamException();
		Position += length + 1;
		return Encoding.UTF8.GetString( rest[..length] );
	}

	public void Align( int alignment = 4 ) => Position = (Position + alignment - 1) / alignment * alignment;
}
