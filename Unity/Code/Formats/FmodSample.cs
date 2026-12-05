using System;
using System.IO;

namespace Unity.Formats;

/// <summary>
/// The sound in an FMOD sound bank, as Unity writes one for each audio clip.
/// </summary>
internal sealed class FmodSample
{
	public int Channels;
	public int Frequency;
	public int SampleCount;

	/// <summary>
	/// The samples a looping sound repeats between, or -1 if it doesn't loop.
	/// </summary>
	public int LoopStart = -1;
	public int LoopEnd;

	/// <summary>
	/// Which Vorbis setup header the sound was encoded with: the header's checksum.
	/// </summary>
	public uint VorbisSetup;

	/// <summary>
	/// The encoded sound. For Vorbis, packets that each follow a 16-bit length.
	/// </summary>
	public byte[] Data;

	const int Vorbis = 15;
	const int ChannelsChunk = 1, FrequencyChunk = 2, LoopChunk = 3, VorbisChunk = 11;

	static readonly int[] frequencies = [0, 8000, 11000, 11025, 16000, 22050, 24000, 32000, 44100, 48000];

	public static FmodSample Read( ReadOnlySpan<byte> bank )
	{
		var reader = new ByteReader( bank );
		if ( reader.ReadUInt32() != 0x35425346 ) throw new InvalidDataException( "Not an FMOD sound bank." );
		uint version = reader.ReadUInt32();
		int count = reader.ReadInt32(), headersSize = reader.ReadInt32(), namesSize = reader.ReadInt32(), dataSize = reader.ReadInt32();
		int mode = reader.ReadInt32();
		reader.ReadSpan( version == 0 ? 36 : 32 );
		if ( count != 1 ) throw new NotSupportedException( "Only sound banks holding one sound are supported." );
		if ( mode != Vorbis ) throw new NotSupportedException( $"Unsupported sound encoding {mode}." );
		int dataStart = reader.Position + headersSize + namesSize;

		ulong header = reader.ReadUInt64();
		bool more = (header & 1) != 0;
		int frequency = (int)((header >> 1) & 0xF);
		var sample = new FmodSample
		{
			Channels = (int)((header >> 5) & 1) + 1,
			Frequency = frequency < frequencies.Length ? frequencies[frequency] : 0,
			SampleCount = (int)((header >> 34) & 0x3FFFFFFF)
		};
		int offset = (int)((header >> 6) & 0xFFFFFFF) * 16;

		while ( more )
		{
			uint chunk = reader.ReadUInt32();
			more = (chunk & 1) != 0;
			int size = (int)((chunk >> 1) & 0xFFFFFF), type = (int)(chunk >> 25);
			var data = new ByteReader( reader.ReadSpan( size ) );
			switch ( type )
			{
				case ChannelsChunk: sample.Channels = data.ReadByte(); break;
				case FrequencyChunk: sample.Frequency = data.ReadInt32(); break;
				case LoopChunk:
					sample.LoopStart = data.ReadInt32();
					sample.LoopEnd = data.ReadInt32();
					break;
				case VorbisChunk: sample.VorbisSetup = data.ReadUInt32(); break;
			}
		}
		if ( sample.Frequency <= 0 ) throw new InvalidDataException( "Sound has no sample rate." );

		if ( dataStart + offset > bank.Length || dataSize < offset ) throw new InvalidDataException( "Sound exceeds its bank." );
		sample.Data = bank.Slice( dataStart + offset, Math.Min( dataSize - offset, bank.Length - dataStart - offset ) ).ToArray();
		return sample;
	}
}
