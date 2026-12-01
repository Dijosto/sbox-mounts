using System.Buffers.Binary;

namespace Cyberpunk2077;

/// <summary>
/// Reads the audio sources a Wwise soundbank (.bnk, bank version 150) refers to from its HIRC chunk.
/// Streamed sources are the .wem files named by their source id.
/// </summary>
internal static class WwiseBank
{
	public const uint PcmPlugin = 0x00010001;
	public const uint VorbisPlugin = 0x00040001;

	const byte SoundObject = 2;
	const byte MusicTrackObject = 11;
	const int MusicTrackSourceSize = 14;

	public readonly record struct Source( uint Id, uint Plugin );

	/// <summary>
	/// The sources of every sound and music track object in the bank.
	/// </summary>
	public static List<Source> Sources( ReadOnlySpan<byte> bank )
	{
		var sources = new List<Source>();

		for ( var offset = 0; offset + 8 <= bank.Length; )
		{
			var size = (int)Math.Min( BinaryPrimitives.ReadUInt32LittleEndian( bank[(offset + 4)..] ), (uint)(bank.Length - offset - 8) );
			if ( bank.Slice( offset, 4 ).SequenceEqual( "HIRC"u8 ) )
				ReadHierarchy( bank.Slice( offset + 8, size ), sources );

			offset += 8 + size;
		}

		return sources;
	}

	/// <summary>
	/// HIRC: an object count, then objects of (type u8, size u32, id u32, body).
	/// A sound's body starts with its source (plugin u32, stream type u8, source id u32); a music track's
	/// with flags u8 and a source count u32, followed by 14-byte sources of the same shape.
	/// </summary>
	static void ReadHierarchy( ReadOnlySpan<byte> hirc, List<Source> sources )
	{
		if ( hirc.Length < 4 ) return;

		var count = BinaryPrimitives.ReadUInt32LittleEndian( hirc );
		var offset = 4;
		for ( var i = 0; i < count && offset + 5 <= hirc.Length; i++ )
		{
			var type = hirc[offset];
			var size = (int)Math.Min( BinaryPrimitives.ReadUInt32LittleEndian( hirc[(offset + 1)..] ), (uint)(hirc.Length - offset - 5) );
			var body = hirc.Slice( offset + 5, size );
			offset += 5 + size;

			if ( type == SoundObject && body.Length >= 13 )
			{
				sources.Add( ReadSource( body[4..] ) );
			}
			else if ( type == MusicTrackObject && body.Length >= 9 )
			{
				var trackSources = BinaryPrimitives.ReadUInt32LittleEndian( body[5..] );
				for ( var s = 0; s < trackSources && 9 + (s + 1) * MusicTrackSourceSize <= body.Length; s++ )
					sources.Add( ReadSource( body[(9 + s * MusicTrackSourceSize)..] ) );
			}
		}
	}

	static Source ReadSource( ReadOnlySpan<byte> source ) => new(
		BinaryPrimitives.ReadUInt32LittleEndian( source[5..] ),
		BinaryPrimitives.ReadUInt32LittleEndian( source ) );
}
