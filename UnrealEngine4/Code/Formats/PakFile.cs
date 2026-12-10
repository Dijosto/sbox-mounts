using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;

namespace UnrealEngine4.Formats;

/// <summary>
/// A .pak archive: the game's cooked files packed together, each split into zlib blocks.
/// </summary>
internal sealed class PakFile
{
	const uint Magic = 0x5A6F12E1;
	const int FooterSize = 44;

	internal sealed record Entry( PakFile Pak, long Offset, long Size, long UncompressedSize, int Compression, long[] Blocks, int BlockSize );

	readonly Func<Stream> open;

	/// <summary>
	/// Every file in the archive by its path from the game's root, such as Falcon/Content/Maps/Title.umap.
	/// </summary>
	public Dictionary<string, Entry> Entries { get; } = new( StringComparer.OrdinalIgnoreCase );

	public PakFile( Func<Stream> open )
	{
		this.open = open;
		using var stream = open();
		Span<byte> footer = stackalloc byte[FooterSize];
		stream.Position = stream.Length - FooterSize;
		stream.ReadExactly( footer );
		if ( BinaryPrimitives.ReadUInt32LittleEndian( footer ) != Magic ) throw new InvalidDataException( "Invalid pak signature." );
		int version = BinaryPrimitives.ReadInt32LittleEndian( footer[4..] );
		// Version 4 added the encrypted-index flag just ahead of the footer; later versions change the entry layout.
		if ( version is < 3 or > 4 ) throw new InvalidDataException( $"Unsupported pak version {version}." );
		if ( version == 4 )
		{
			stream.Position = stream.Length - FooterSize - 1;
			if ( stream.ReadByte() != 0 ) throw new InvalidDataException( "The pak index is encrypted." );
		}
		long indexOffset = BinaryPrimitives.ReadInt64LittleEndian( footer[8..] );
		long indexSize = BinaryPrimitives.ReadInt64LittleEndian( footer[16..] );

		var index = new byte[indexSize];
		stream.Position = indexOffset;
		stream.ReadExactly( index );
		var reader = new UnrealReader( index );
		// Paths are relative to a mount point three folders below the game's root.
		string mount = reader.ReadString().Replace( "../../../", "" );
		int count = reader.ReadInt32();
		for ( int i = 0; i < count; i++ )
		{
			string name = mount + reader.ReadString();
			long offset = reader.ReadInt64();
			long size = reader.ReadInt64();
			long uncompressed = reader.ReadInt64();
			int compression = reader.ReadInt32();
			reader.Skip( 20 ); // SHA-1
			long[] blocks = null;
			if ( compression != 0 ) blocks = reader.ReadArray<long>( reader.ReadInt32() * 2 );
			bool encrypted = reader.ReadByte() != 0;
			int blockSize = reader.ReadInt32();
			if ( encrypted ) continue;
			// The same header is repeated ahead of the file's data.
			long header = 8 + 8 + 8 + 4 + 20 + (blocks is null ? 0 : 4 + blocks.Length * 8) + 1 + 4;
			Entries[name] = new Entry( this, offset + header, size, uncompressed, compression, blocks, blockSize );
		}
	}

	/// <summary>
	/// Reads a part of a file without reading the rest: a sound bank's index sits ahead of megabytes of sound.
	/// </summary>
	public byte[] Read( Entry entry, long from, int count )
	{
		count = (int)Math.Max( Math.Min( count, entry.UncompressedSize - from ), 0 );
		var data = new byte[count];
		if ( count == 0 ) return data;
		using var stream = open();
		if ( entry.Compression == 0 )
		{
			stream.Position = entry.Offset + from;
			stream.ReadExactly( data );
			return data;
		}

		if ( entry.Compression != 1 ) throw new InvalidDataException( $"Unsupported pak compression {entry.Compression}." );
		for ( int i = (int)(from / entry.BlockSize) * 2; i < entry.Blocks.Length; i += 2 )
		{
			long start = (long)(i / 2) * entry.BlockSize;
			if ( start >= from + count ) break;
			var block = new byte[entry.Blocks[i + 1] - entry.Blocks[i]];
			stream.Position = entry.Blocks[i];
			stream.ReadExactly( block );
			var whole = new byte[(int)Math.Min( entry.BlockSize, entry.UncompressedSize - start )];
			using var zlib = new DeflateStream( new MemoryStream( block, 2, block.Length - 2 ), CompressionMode.Decompress );
			zlib.ReadExactly( whole );
			long first = Math.Max( from, start ), last = Math.Min( from + count, start + whole.Length );
			Array.Copy( whole, first - start, data, first - from, last - first );
		}
		return data;
	}

	public byte[] Read( Entry entry )
	{
		var data = new byte[entry.UncompressedSize];
		using var stream = open();
		if ( entry.Compression == 0 )
		{
			stream.Position = entry.Offset;
			stream.ReadExactly( data );
			return data;
		}

		if ( entry.Compression != 1 ) throw new InvalidDataException( $"Unsupported pak compression {entry.Compression}." );
		int written = 0;
		for ( int i = 0; i < entry.Blocks.Length; i += 2 )
		{
			var block = new byte[entry.Blocks[i + 1] - entry.Blocks[i]];
			stream.Position = entry.Blocks[i];
			stream.ReadExactly( block );
			int length = (int)Math.Min( entry.BlockSize, entry.UncompressedSize - written );
			// A zlib block: two header bytes, then the deflated data.
			using var zlib = new DeflateStream( new MemoryStream( block, 2, block.Length - 2 ), CompressionMode.Decompress );
			zlib.ReadExactly( data, written, length );
			written += length;
		}
		return data;
	}
}
