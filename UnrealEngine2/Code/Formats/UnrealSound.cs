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
}
