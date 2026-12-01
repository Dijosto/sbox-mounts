using System;
using System.IO;

namespace Cyberpunk2077;

/// <summary>
/// Every archive the game loads, looked up by depot path hash. Later archives replace earlier entries.
/// Reads are thread safe: each archive's stream is used under its own lock.
/// </summary>
internal sealed class ArchiveSet : IDisposable
{
	sealed class Source
	{
		public required string Path;
		public required Stream Stream;
		public required RedArchive Index;
		public readonly object Lock = new();
	}

	readonly record struct Location( Source Source, int Entry );

	readonly List<Source> _sources = [];
	readonly Dictionary<ulong, Location> _files = [];

	/// <summary>
	/// The hash of every file in the set.
	/// </summary>
	public IEnumerable<ulong> Hashes => _files.Keys;

	public int Count => _files.Count;

	/// <summary>
	/// Open the archives in load order. Archives that can't be read are skipped and reported through <paramref name="error"/>.
	/// </summary>
	public static ArchiveSet Open( BaseFileSystem fileSystem, IEnumerable<string> paths, Action<string> error )
	{
		var set = new ArchiveSet();

		foreach ( var path in paths )
		{
			Stream stream = null;
			try
			{
				stream = fileSystem.OpenRead( path );
				var source = new Source { Path = path, Stream = stream, Index = RedArchive.Read( stream ) };
				set._sources.Add( source );

				var entries = source.Index.Entries;
				for ( var i = 0; i < entries.Length; i++ )
					set._files[entries[i].NameHash] = new Location( source, i );
			}
			catch ( Exception e ) when ( e is IOException or InvalidDataException or ArgumentException or UnauthorizedAccessException )
			{
				stream?.Dispose();
				error?.Invoke( $"Couldn't read {path}: {e.Message}" );
			}
		}

		return set;
	}

	public bool Contains( ulong hash ) => _files.ContainsKey( hash );

	public bool Contains( string depotPath ) => _files.ContainsKey( ResourcePath.Hash( depotPath ) );

	/// <summary>
	/// The number of segments stored for a file, or 0 if it isn't in the set. Segment 0 is the file itself;
	/// for CR2W resources the rest are its buffers, in buffer table order.
	/// </summary>
	public int SegmentCount( ulong hash )
	{
		if ( !_files.TryGetValue( hash, out var location ) ) return 0;

		var entry = location.Source.Index.Entries[location.Entry];
		return (int)(entry.SegmentEnd - entry.SegmentStart);
	}

	/// <summary>
	/// One segment of a file, decompressed. Null if the file or segment doesn't exist.
	/// </summary>
	public byte[] ReadSegment( ulong hash, int index )
	{
		if ( !_files.TryGetValue( hash, out var location ) ) return null;

		var entry = location.Source.Index.Entries[location.Entry];
		var segmentIndex = entry.SegmentStart + (uint)index;
		if ( index < 0 || segmentIndex >= entry.SegmentEnd ) return null;

		var segment = location.Source.Index.Segments[segmentIndex];
		return Kark.Decompress( ReadRaw( location.Source, segment ), (int)segment.Size );
	}

	/// <summary>
	/// The start of a file's first segment, decompressed: at most <paramref name="maxBytes"/>, which must be a
	/// multiple of Oodle's 256 KiB block size. Enough for CR2W headers and import tables without decoding the
	/// whole file. Null if the file doesn't exist.
	/// </summary>
	public byte[] ReadHead( ulong hash, int maxBytes = Kark.BlockSize )
	{
		if ( !_files.TryGetValue( hash, out var location ) ) return null;

		var entry = location.Source.Index.Entries[location.Entry];
		if ( entry.SegmentStart == entry.SegmentEnd ) return [];

		var segment = location.Source.Index.Segments[entry.SegmentStart];
		if ( segment.Size <= maxBytes ) return Kark.Decompress( ReadRaw( location.Source, segment ), (int)segment.Size );

		var head = new byte[maxBytes];
		Kark.DecompressPrefix( ReadRaw( location.Source, segment ), (int)segment.Size, head );
		return head;
	}

	/// <summary>
	/// A file as the game's tools extract it: the first segment decompressed, followed by the remaining
	/// segments exactly as stored. CR2W buffer tables address that layout, and say themselves whether a buffer
	/// is still compressed. Null if the file isn't in the set.
	/// </summary>
	public byte[] ReadFile( ulong hash )
	{
		if ( !_files.TryGetValue( hash, out var location ) ) return null;

		var index = location.Source.Index;
		var entry = index.Entries[location.Entry];
		if ( entry.SegmentStart == entry.SegmentEnd ) return [];

		var first = index.Segments[entry.SegmentStart];
		long length = first.Size;
		for ( var i = entry.SegmentStart + 1; i < entry.SegmentEnd; i++ )
			length += index.Segments[i].CompressedSize;

		if ( length > Array.MaxLength ) throw new InvalidDataException( "Archive file is too large." );

		var file = new byte[length];
		Kark.Decompress( ReadRaw( location.Source, first ), file.AsSpan( 0, (int)first.Size ) );

		var offset = (int)first.Size;
		for ( var i = entry.SegmentStart + 1; i < entry.SegmentEnd; i++ )
		{
			var segment = index.Segments[i];
			ReadRaw( location.Source, segment, file.AsSpan( offset, (int)segment.CompressedSize ) );
			offset += (int)segment.CompressedSize;
		}

		return file;
	}

	/// <inheritdoc cref="ReadFile(ulong)"/>
	public byte[] ReadFile( string depotPath ) => ReadFile( ResourcePath.Hash( depotPath ) );

	static byte[] ReadRaw( Source source, RedArchive.Segment segment )
	{
		var data = new byte[segment.CompressedSize];
		ReadRaw( source, segment, data );
		return data;
	}

	static void ReadRaw( Source source, RedArchive.Segment segment, Span<byte> destination )
	{
		lock ( source.Lock )
		{
			source.Stream.Position = (long)segment.Offset;
			source.Stream.ReadExactly( destination );
		}
	}

	/// <summary>
	/// Close the archives. Reads still in flight finish first; later reads throw <see cref="ObjectDisposedException"/>.
	/// </summary>
	public void Dispose()
	{
		foreach ( var source in _sources )
		{
			lock ( source.Lock )
				source.Stream.Dispose();
		}
	}
}
