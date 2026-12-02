using System;
using System.IO;

namespace Cyberpunk2077;

/// <summary>
/// Every archive the game loads, looked up by depot path hash. Later archives replace earlier entries.
/// Reads are thread safe, and don't wait for each other: an archive is opened once more for every read that finds
/// its streams all busy.
/// </summary>
internal sealed class ArchiveSet : IDisposable
{
	sealed class Source
	{
		public required string Path;
		public required RedArchive Index;

		/// <summary>
		/// The archive's place in the set.
		/// </summary>
		public required int Number;

		/// <summary>
		/// Streams on the archive that no read is using. Locked to take or return one, not while reading.
		/// </summary>
		public readonly Stack<Stream> Idle = [];
	}

	readonly record struct Location( Source Source, int Entry );

	/// <summary>
	/// Where one segment of a file is stored, for <see cref="Read"/>: the archive, by its place in the set, the
	/// segment's position and stored size there, and its size once decompressed.
	/// </summary>
	public readonly record struct StoredSegment( int Archive, long Offset, int StoredSize, int Size );

	readonly BaseFileSystem _fileSystem;
	readonly List<Source> _sources = [];
	readonly Dictionary<ulong, Location> _files = [];
	bool _disposed;

	ArchiveSet( BaseFileSystem fileSystem ) => _fileSystem = fileSystem;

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
		var set = new ArchiveSet( fileSystem );

		foreach ( var path in paths )
		{
			Stream stream = null;
			try
			{
				stream = fileSystem.OpenRead( path );
				var source = new Source { Path = path, Index = RedArchive.Read( stream ), Number = set._sources.Count };
				source.Idle.Push( stream );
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

		var segment = Stored( location.Source, location.Source.Index.Segments[segmentIndex] );
		var data = new byte[segment.Size];
		Read( segment, data );
		return data;
	}

	/// <summary>
	/// The segment a file keeps at <paramref name="offset"/> of the layout <see cref="ReadFile(ulong)"/> returns,
	/// if one starts there holding <paramref name="storedSize"/> bytes: a CR2W buffer, which can then be read on its
	/// own. Null otherwise.
	/// </summary>
	public StoredSegment? FindSegment( ulong hash, long offset, long storedSize )
	{
		if ( !_files.TryGetValue( hash, out var location ) ) return null;

		var index = location.Source.Index;
		var entry = index.Entries[location.Entry];
		if ( entry.SegmentStart == entry.SegmentEnd ) return null;

		long start = index.Segments[entry.SegmentStart].Size;
		for ( var i = entry.SegmentStart + 1; i < entry.SegmentEnd && start <= offset; i++ )
		{
			var segment = index.Segments[i];
			if ( start == offset && segment.CompressedSize == storedSize ) return Stored( location.Source, segment );

			start += segment.CompressedSize;
		}

		return null;
	}

	/// <summary>
	/// Read a segment, decompressed, into <paramref name="destination"/>, whose length is its <see cref="StoredSegment.Size"/>.
	/// </summary>
	public void Read( in StoredSegment segment, Span<byte> destination )
	{
		var scratch = Scratch.Rent( segment.StoredSize );
		try
		{
			var stored = scratch.AsSpan( 0, segment.StoredSize );
			ReadRaw( _sources[segment.Archive], segment.Offset, stored );
			Kark.Decompress( stored, destination );
		}
		finally
		{
			Scratch.Return( scratch );
		}
	}

	static StoredSegment Stored( Source source, RedArchive.Segment segment ) =>
		new( source.Number, (long)segment.Offset, (int)segment.CompressedSize, (int)segment.Size );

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
		if ( segment.Size <= maxBytes ) return ReadSegment( hash, 0 );

		var scratch = Scratch.Rent( (int)segment.CompressedSize );
		try
		{
			var stored = scratch.AsSpan( 0, (int)segment.CompressedSize );
			ReadRaw( location.Source, (long)segment.Offset, stored );

			var head = new byte[maxBytes];
			Kark.DecompressPrefix( stored, (int)segment.Size, head );
			return head;
		}
		finally
		{
			Scratch.Return( scratch );
		}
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
		Read( Stored( location.Source, first ), file.AsSpan( 0, (int)first.Size ) );

		var offset = (int)first.Size;
		for ( var i = entry.SegmentStart + 1; i < entry.SegmentEnd; i++ )
		{
			var segment = index.Segments[i];
			ReadRaw( location.Source, (long)segment.Offset, file.AsSpan( offset, (int)segment.CompressedSize ) );
			offset += (int)segment.CompressedSize;
		}

		return file;
	}

	/// <inheritdoc cref="ReadFile(ulong)"/>
	public byte[] ReadFile( string depotPath ) => ReadFile( ResourcePath.Hash( depotPath ) );

	/// <summary>
	/// Read bytes as stored, on a stream of the archive no other read is using.
	/// </summary>
	void ReadRaw( Source source, long offset, Span<byte> destination )
	{
		var stream = Take( source );
		try
		{
			stream.Position = offset;
			stream.ReadExactly( destination );
		}
		finally
		{
			Return( source, stream );
		}
	}

	Stream Take( Source source )
	{
		lock ( source.Idle )
		{
			if ( _disposed ) throw new ObjectDisposedException( nameof( ArchiveSet ) );
			if ( source.Idle.TryPop( out var idle ) ) return idle;
		}

		return _fileSystem.OpenRead( source.Path );
	}

	void Return( Source source, Stream stream )
	{
		lock ( source.Idle )
		{
			if ( !_disposed )
			{
				source.Idle.Push( stream );
				return;
			}
		}

		stream.Dispose();
	}

	/// <summary>
	/// Close the archives. Reads still in flight finish first; later reads throw <see cref="ObjectDisposedException"/>.
	/// </summary>
	public void Dispose()
	{
		foreach ( var source in _sources )
		{
			lock ( source.Idle )
			{
				_disposed = true;
				while ( source.Idle.TryPop( out var stream ) )
					stream.Dispose();
			}
		}
	}
}
