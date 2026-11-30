using System.Buffers.Binary;

namespace RealVirtuality;

/// <summary>
/// A WSS sample decoded to PCM: 16-bit integer, or 32-bit float for 24-bit sources.
/// </summary>
internal sealed record WssSound( byte[] Pcm, int Channels, uint Rate, int Bits )
{
	const int HeaderSize = 26;

	static readonly int[] ByteDelta = CreateDeltaTable();
	static readonly short[] NibbleDelta = [-8192, -4096, -2048, -1024, -512, -256, -64, 0, 64, 256, 512, 1024, 2048, 4096, 8192];

	static int[] CreateDeltaTable()
	{
		var table = new int[256];

		// WAVToWSS builds the deltas by successive single-precision multiplies.
		// Both 0x00 and 0x80 leave the predictor unchanged.
		float ratio = MathF.Pow( 2, 15f / 127 );
		float magnitude = 1;
		for ( int i = 1; i < 128; i++ )
		{
			magnitude *= ratio;
			table[i] = (int)MathF.Round( magnitude );
			table[256 - i] = -table[i];
		}

		return table;
	}

	/// <param name="name">Names the file in error messages.</param>
	public static WssSound Decode( ReadOnlySpan<byte> file, string name )
	{
		if ( file.Length <= HeaderSize || !file[..4].SequenceEqual( "WSS0"u8 ) || BinaryPrimitives.ReadUInt16LittleEndian( file[8..] ) != 1 )
			throw new InvalidDataException( $"Invalid WSS header in {name}." );

		uint encoding = BinaryPrimitives.ReadUInt32LittleEndian( file[4..] );
		int channels = BinaryPrimitives.ReadUInt16LittleEndian( file[10..] );
		uint rate = BinaryPrimitives.ReadUInt32LittleEndian( file[12..] );
		int bits = BinaryPrimitives.ReadUInt16LittleEndian( file[22..] );
		var data = file[HeaderSize..];

		if ( channels is < 1 or > 2 || rate == 0 || bits is not (8 or 16 or 24) )
			throw new InvalidDataException( $"Invalid WSS sample format in {name}." );

		if ( encoding == 0 && data.Length % (channels * bits / 8) == 0 )
		{
			return bits switch
			{
				8 => new( WidenUnsigned8( data ), channels, rate, 16 ),
				24 => new( Signed24ToFloat( data ), channels, rate, 32 ),
				_ => new( data.ToArray(), channels, rate, bits )
			};
		}

		if ( encoding == 4 && channels == 1 && bits == 16 )
			return new( DecodeNibbleDelta( data, name ), channels, rate, bits );

		if ( encoding != 8 || bits != 16 || data.Length % channels != 0 )
			throw new InvalidDataException( $"Unsupported WSS encoding or sample layout in {name}." );

		return new( DecodeByteDelta( data, channels ), channels, rate, bits );
	}

	static byte[] WidenUnsigned8( ReadOnlySpan<byte> data )
	{
		var pcm = new byte[checked(data.Length * 2)];
		for ( int i = 0; i < data.Length; i++ )
			BinaryPrimitives.WriteInt16LittleEndian( pcm.AsSpan( i * 2 ), (short)((data[i] - 128) << 8) );

		return pcm;
	}

	/// <summary>
	/// The engine accepts float32 PCM, which represents every signed 24-bit sample exactly.
	/// </summary>
	static byte[] Signed24ToFloat( ReadOnlySpan<byte> data )
	{
		var pcm = new byte[checked(data.Length / 3 * 4)];
		for ( int i = 0, j = 0; i < data.Length; i += 3, j += 4 )
		{
			int value = data[i] | data[i + 1] << 8 | unchecked((sbyte)data[i + 2]) << 16;
			BinaryPrimitives.WriteSingleLittleEndian( pcm.AsSpan( j ), value / 8388608f );
		}

		return pcm;
	}

	/// <summary>
	/// Delta4: two samples per byte, each nibble an index into a fixed step table.
	/// </summary>
	static byte[] DecodeNibbleDelta( ReadOnlySpan<byte> data, string name )
	{
		var pcm = new byte[checked(data.Length * 4)];
		long predictor = 0;

		for ( int i = 0; i < data.Length; i++ )
		{
			int high = data[i] >> 4, low = data[i] & 15;
			if ( high >= NibbleDelta.Length || low >= NibbleDelta.Length )
				throw new InvalidDataException( $"Invalid Delta4 code in {name}." );

			// Saturate the output sample while retaining the full predictor for the next delta.
			predictor += NibbleDelta[high];
			BinaryPrimitives.WriteInt16LittleEndian( pcm.AsSpan( 4 * i ), (short)Math.Clamp( predictor, short.MinValue, short.MaxValue ) );
			predictor += NibbleDelta[low];
			BinaryPrimitives.WriteInt16LittleEndian( pcm.AsSpan( 4 * i + 2 ), (short)Math.Clamp( predictor, short.MinValue, short.MaxValue ) );
		}

		return pcm;
	}

	/// <summary>
	/// Delta8: one sample per byte, each an index into an exponential step table.
	/// </summary>
	static byte[] DecodeByteDelta( ReadOnlySpan<byte> data, int channels )
	{
		var pcm = new byte[checked(data.Length * 2)];
		var predictors = new int[channels];

		for ( int i = 0; i < data.Length; i++ )
		{
			ref int predictor = ref predictors[i % channels];
			predictor = unchecked(predictor + ByteDelta[data[i]]);
			int sample = Math.Clamp( predictor, short.MinValue, short.MaxValue );
			BinaryPrimitives.WriteInt16LittleEndian( pcm.AsSpan( i * 2 ), (short)sample );
		}

		return pcm;
	}
}
