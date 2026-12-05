using System;
using System.IO;
using System.Text;

namespace Unity.Formats;

/// <summary>
/// A UnityFS asset bundle: a directory of files stored in a run of compressed blocks.
/// Only the directory is read up front. Files are decompressed a block at a time as they are read.
/// </summary>
internal sealed class UnityArchive
{
	public readonly record struct Node( long Offset, long Size, uint Flags, string Path );
	readonly record struct Block( long Offset, long Start, int Size, int PackedSize, int Compression );

	readonly Func<Stream> open;
	readonly Block[] blocks;
	public Node[] Nodes { get; }
	public string UnityVersion { get; }

	public UnityArchive( Func<Stream> open )
	{
		this.open = open;
		using var stream = open();
		var reader = new BigEndianReader( stream );
		if ( reader.ReadCString() != "UnityFS" ) throw new InvalidDataException( "Not a UnityFS bundle." );
		var version = reader.ReadUInt32();
		if ( version < 6 || version > 8 ) throw new InvalidDataException( $"Unsupported UnityFS version {version}." );
		reader.ReadCString();
		UnityVersion = reader.ReadCString();
		reader.ReadInt64();
		int packedInfoSize = reader.ReadInt32();
		int infoSize = reader.ReadInt32();
		uint flags = reader.ReadUInt32();
		if ( version >= 7 ) reader.Align( 16 );

		long dataStart;
		byte[] packedInfo;
		if ( (flags & 0x80) != 0 )
		{
			// The directory follows the data.
			dataStart = stream.Position;
			stream.Position = stream.Length - packedInfoSize;
			packedInfo = reader.ReadBytes( packedInfoSize );
		}
		else
		{
			packedInfo = reader.ReadBytes( packedInfoSize );
			dataStart = stream.Position;
		}
		if ( (flags & 0x200) != 0 ) dataStart = (dataStart + 15) & ~15L;

		var info = Decompress( packedInfo, infoSize, (int)(flags & 0x3F) );
		var infoReader = new BigEndianReader( new MemoryStream( info ) );
		infoReader.ReadBytes( 16 );

		blocks = new Block[infoReader.ReadInt32()];
		long offset = dataStart, start = 0;
		for ( int i = 0; i < blocks.Length; i++ )
		{
			int size = infoReader.ReadInt32();
			int packed = infoReader.ReadInt32();
			int blockFlags = infoReader.ReadUInt16();
			blocks[i] = new Block( offset, start, size, packed, blockFlags & 0x3F );
			offset += packed;
			start += size;
		}

		Nodes = new Node[infoReader.ReadInt32()];
		for ( int i = 0; i < Nodes.Length; i++ )
			Nodes[i] = new Node( infoReader.ReadInt64(), infoReader.ReadInt64(), infoReader.ReadUInt32(), infoReader.ReadCString() );
	}

	public bool TryFind( string path, out Node node )
	{
		foreach ( var candidate in Nodes )
		{
			if ( !candidate.Path.Equals( path, StringComparison.OrdinalIgnoreCase ) ) continue;
			node = candidate;
			return true;
		}
		node = default;
		return false;
	}

	/// <summary>
	/// A seekable read-only view of one file in the bundle.
	/// </summary>
	public Stream Open( Node node ) => new NodeStream( this, node );

	public byte[] ReadAll( Node node )
	{
		using var stream = Open( node );
		var data = new byte[node.Size];
		stream.ReadExactly( data );
		return data;
	}

	static byte[] Decompress( byte[] packed, int size, int compression )
	{
		switch ( compression )
		{
			case 0:
				return packed;
			case 2:
			case 3:
				var data = new byte[size];
				if ( Sandbox.Compression.LZ4.DecompressBlock( packed, data ) != size ) throw new InvalidDataException( "Corrupt LZ4 block." );
				return data;
			case 1:
				throw new NotSupportedException( "LZMA bundles are not supported." );
			default:
				throw new InvalidDataException( $"Unknown bundle compression {compression}." );
		}
	}

	sealed class NodeStream( UnityArchive archive, Node node ) : Stream
	{
		readonly Stream file = archive.open();
		long position;
		int cachedIndex = -1;
		byte[] cached;

		public override bool CanRead => true;
		public override bool CanSeek => true;
		public override bool CanWrite => false;
		public override long Length => node.Size;

		public override long Position
		{
			get => position;
			set => position = value;
		}

		public override int Read( byte[] buffer, int offset, int count ) => Read( buffer.AsSpan( offset, count ) );

		public override int Read( Span<byte> buffer )
		{
			int total = 0;
			while ( buffer.Length > 0 && position < node.Size )
			{
				long absolute = node.Offset + position;
				var data = Load( absolute, out long blockStart );
				int within = (int)(absolute - blockStart);
				int count = (int)Math.Min( Math.Min( data.Length - within, buffer.Length ), node.Size - position );
				data.AsSpan( within, count ).CopyTo( buffer );
				buffer = buffer[count..];
				position += count;
				total += count;
			}
			return total;
		}

		byte[] Load( long absolute, out long blockStart )
		{
			var blocks = archive.blocks;
			if ( cachedIndex >= 0 && absolute >= blocks[cachedIndex].Start && absolute < blocks[cachedIndex].Start + blocks[cachedIndex].Size )
			{
				blockStart = blocks[cachedIndex].Start;
				return cached;
			}

			int low = 0, high = blocks.Length - 1;
			while ( low < high )
			{
				int mid = (low + high + 1) / 2;
				if ( blocks[mid].Start <= absolute ) low = mid;
				else high = mid - 1;
			}

			var block = blocks[low];
			if ( absolute < block.Start || absolute >= block.Start + block.Size ) throw new EndOfStreamException( "Read past the bundle's blocks." );
			var packed = new byte[block.PackedSize];
			file.Position = block.Offset;
			file.ReadExactly( packed );
			cached = Decompress( packed, block.Size, block.Compression );
			cachedIndex = low;
			blockStart = block.Start;
			return cached;
		}

		public override long Seek( long offset, SeekOrigin origin )
		{
			position = origin switch
			{
				SeekOrigin.Begin => offset,
				SeekOrigin.Current => position + offset,
				_ => node.Size + offset
			};
			return position;
		}

		public override void Flush() { }
		public override void SetLength( long value ) => throw new NotSupportedException();
		public override void Write( byte[] buffer, int offset, int count ) => throw new NotSupportedException();

		protected override void Dispose( bool disposing )
		{
			if ( disposing ) file.Dispose();
			base.Dispose( disposing );
		}
	}
}

/// <summary>
/// Reads the big-endian headers of bundles and serialized files.
/// </summary>
internal sealed class BigEndianReader( Stream stream )
{
	readonly byte[] buffer = new byte[8];

	public Stream BaseStream => stream;

	Span<byte> Fill( int count )
	{
		stream.ReadExactly( buffer, 0, count );
		return buffer.AsSpan( 0, count );
	}

	public ushort ReadUInt16() => System.Buffers.Binary.BinaryPrimitives.ReadUInt16BigEndian( Fill( 2 ) );
	public int ReadInt32() => System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian( Fill( 4 ) );
	public uint ReadUInt32() => System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian( Fill( 4 ) );
	public long ReadInt64() => System.Buffers.Binary.BinaryPrimitives.ReadInt64BigEndian( Fill( 8 ) );

	public byte[] ReadBytes( int count )
	{
		var data = new byte[count];
		stream.ReadExactly( data );
		return data;
	}

	public string ReadCString()
	{
		var bytes = new MemoryStream();
		int value;
		while ( (value = stream.ReadByte()) > 0 ) bytes.WriteByte( (byte)value );
		if ( value < 0 ) throw new EndOfStreamException();
		return Encoding.UTF8.GetString( bytes.GetBuffer(), 0, (int)bytes.Length );
	}

	public void Align( int alignment ) => stream.Position = (stream.Position + alignment - 1) / alignment * alignment;
}
