namespace RealVirtuality;

/// <summary>
/// A buffered view of one PBO entry. Model offsets are relative to the entry,
/// and a reader must never run on into the next file.
/// </summary>
internal sealed class PboEntryStream : Stream
{
	readonly Stream archive;
	readonly long start;
	readonly byte[] buffer = new byte[8192];
	long position, bufferStart;
	int buffered;
	public override long Length { get; }

	internal PboEntryStream( Stream archive, PboEntry entry )
	{
		this.archive = archive;
		start = entry.Offset;
		Length = entry.StoredSize;
		if ( start < 0 || start > archive.Length - Length )
			throw new EndOfStreamException();
		archive.Position = start;
	}

	public override bool CanRead => archive.CanRead;
	public override bool CanSeek => archive.CanSeek;
	public override bool CanWrite => false;
	public override long Position
	{
		get => position;
		set
		{
			if ( value < 0 || value > Length )
				throw new IOException( "Seek outside PBO entry." );
			position = value;
		}
	}

	public override int Read( byte[] target, int offset, int count ) => Read( target.AsSpan( offset, count ) );

	public override int Read( Span<byte> target )
	{
		int count = (int)Math.Min( target.Length, Length - position );
		if ( count == 0 )
			return 0;
		if ( !InBuffer() && count >= buffer.Length )
		{
			archive.Position = start + position;
			int read = archive.Read( target[..count] );
			position += read;
			return read;
		}
		if ( !InBuffer() && !Fill() )
			return 0;
		int offset = (int)(position - bufferStart);
		count = Math.Min( count, buffered - offset );
		buffer.AsSpan( offset, count ).CopyTo( target );
		position += count;
		return count;
	}

	public override int ReadByte()
	{
		if ( position == Length || (!InBuffer() && !Fill()) )
			return -1;
		return buffer[(int)(position++ - bufferStart)];
	}

	bool InBuffer() => position >= bufferStart && position - bufferStart < buffered;

	bool Fill()
	{
		archive.Position = start + position;
		bufferStart = position;
		buffered = archive.Read( buffer, 0, (int)Math.Min( buffer.Length, Length - position ) );
		return buffered > 0;
	}

	public override long Seek( long offset, SeekOrigin origin )
	{
		long basis = origin switch
		{
			SeekOrigin.Begin => 0,
			SeekOrigin.Current => Position,
			SeekOrigin.End => Length,
			_ => throw new ArgumentOutOfRangeException( nameof( origin ) )
		};
		return Position = checked(basis + offset);
	}

	protected override void Dispose( bool disposing )
	{
		if ( disposing )
			archive.Dispose();
		base.Dispose( disposing );
	}

	public override void Flush() { }
	public override void SetLength( long value ) => throw new NotSupportedException();
	public override void Write( byte[] buffer, int offset, int count ) => throw new NotSupportedException();
}
