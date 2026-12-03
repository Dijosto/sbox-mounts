using System;
using System.Buffers.Binary;
using System.IO;

namespace UnrealEngine2.Formats;

internal static class UnrealSound
{
	public static Span<byte> Read( Stream stream, UnrealPackage package, UnrealPackage.Export export )
	{
		stream.Position = export.Offset;
		long end = (long)export.Offset + export.Size;
		using var reader = new BinaryReader( stream, System.Text.Encoding.UTF8, leaveOpen: true );
		while ( PropertyTag.Read( reader, package.Names, end, out var tag ) ) stream.Position = tag.End;
		int format = reader.ReadIndex();
		if ( (uint)format >= package.Names.Length ) throw new InvalidDataException( "Invalid sound format." );
		int next = reader.ReadInt32(); // Absolute end offset of the lazily serialized sample.
		int bytes = reader.ReadIndex();
		if ( bytes < 0 || stream.Position + bytes != next || next > end ) throw new InvalidDataException( "Invalid sound payload." );
		var data = reader.ReadBytes( bytes );
		if ( data.Length != bytes ) throw new EndOfStreamException();
		// Some exports append editor metadata after the complete RIFF container.
		if ( data.Length >= 12 && data.AsSpan( 0, 4 ).SequenceEqual( "RIFF"u8 ) )
		{
			uint length = BinaryPrimitives.ReadUInt32LittleEndian( data.AsSpan( 4 ) );
			if ( length >= 4 && length < data.Length - 8 ) return data.AsSpan( 0, (int)length + 8 );
		}
		return data;
	}
	internal readonly record struct Pcm( int Offset, int Length, int Channels, uint Rate, int Bits );

	// WAV cue points are editor markers. The actor playing a UE2 sample selects whether it loops.
	public static bool TryGetPcm( ReadOnlySpan<byte> wave, out Pcm pcm )
	{
		pcm = default;
		if ( wave.Length < 12 || !wave[..4].SequenceEqual( "RIFF"u8 ) || !wave.Slice( 8, 4 ).SequenceEqual( "WAVE"u8 ) ) return false;
		long end = BinaryPrimitives.ReadUInt32LittleEndian( wave[4..] ) + 8L;
		if ( end != wave.Length && end != wave.Length + 1L ) return false;
		int channels = 0, bits = 0, offset = 0, length = 0;
		uint rate = 0;
		for ( int pos = 12; wave.Length - pos >= 8; )
		{
			var tag = wave.Slice( pos, 4 );
			int size = BinaryPrimitives.ReadInt32LittleEndian( wave[(pos + 4)..] );
			pos += 8;
			if ( (uint)size > wave.Length - pos ) return false;
			if ( tag.SequenceEqual( "fmt "u8 ) )
			{
				var fmt = wave.Slice( pos, size );
				if ( size < 16 || BinaryPrimitives.ReadUInt16LittleEndian( fmt ) != 1 ) return false;
				channels = BinaryPrimitives.ReadUInt16LittleEndian( fmt[2..] );
				rate = BinaryPrimitives.ReadUInt32LittleEndian( fmt[4..] );
				bits = BinaryPrimitives.ReadUInt16LittleEndian( fmt[14..] );
			}
			else if ( tag.SequenceEqual( "data"u8 ) ) (offset, length) = (pos, size);
			pos += size;
			if ( pos == wave.Length ) break;
			pos += size & 1;
		}
		if ( channels is not (1 or 2) || bits is not (8 or 16) || rate == 0 || length == 0 || length % (channels * (bits / 8)) != 0 ) return false;
		pcm = new( offset, length, channels, rate, bits );
		return true;
	}

}
