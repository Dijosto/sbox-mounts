using System.Text;

namespace RealVirtuality;

/// <summary>
/// Block-compressed PAA mips. Stored bytes can go straight to the GPU after removing optional LZO packing.
/// </summary>
internal sealed class PaaTexture
{
	readonly byte[] data;
	readonly ushort encoding;
	public bool IsRgba => BlockBytes == 0;
	readonly Dictionary<int, (int Offset, int Size, bool Packed)> levels = new();
	public System.Numerics.Vector3 MeanSrgb { get; } = new( 0.5f );
	public bool AlphaTest => (flags & 2) != 0;
	public bool Translucent => (flags & 1) != 0;
	readonly uint flags;
	public int BlockBytes { get; }
	public bool InvertedRedInAlpha => (Swizzle & 0xff) == 5;
	uint Swizzle { get; }
	public int Width { get; }
	public int Height { get; }

	public PaaTexture( byte[] data ) : this( new MemoryStream( data, writable: false ), data, int.MaxValue ) { }

	// Satellite arrays have a shared mip budget. Seek past the finer levels in the archive.
	internal PaaTexture( Stream source, int maxLevel ) : this( source, null, maxLevel ) { }

	PaaTexture( Stream source, byte[] original, int maxLevel )
	{
		using var reader = new BinaryReader( source, Encoding.ASCII, leaveOpen: original is null );
		using var retained = original is null ? new MemoryStream() : null;
		encoding = reader.ReadUInt16();
		BlockBytes = encoding switch
		{
			0xff01 => 8, // BC1
			0xff05 => 16, // BC3
			0x8080 or 0x4444 or 0x1555 => 0,
			_ => throw new InvalidDataException( "Unsupported PAA encoding." )
		};

		var stream = reader.BaseStream;
		while ( reader.ReadUInt32() == 0x54414747 ) // GGAT
		{
			var tag = reader.ReadUInt32();
			var length = reader.ReadUInt32();
			if ( tag == 0x41564743 && length == 4 ) // CGVA stores the average pixel as BGRA.
			{
				byte b = reader.ReadByte(), g = reader.ReadByte(), r = reader.ReadByte();
				reader.ReadByte();
				MeanSrgb = new System.Numerics.Vector3( r, g, b ) / 255f;
			}
			else if ( tag == 0x5357495a && length == 4 ) // ZIWS, packed ARGB channel selectors
				Swizzle = reader.ReadUInt32();
			else if ( tag == 0x464c4147 && length == 4 ) // GALF stores transparency flags.
				flags = reader.ReadUInt32();
			else
				reader.Skip( length );
		}
		stream.Position -= 4;
		if ( reader.ReadUInt16() != 0 )
			throw new InvalidDataException( "Unexpected PAA palette." );

		while ( stream.Length - stream.Position >= 7 )
		{
			int flags = reader.ReadUInt16();
			int height = reader.ReadUInt16();
			int width = flags & 0x7fff;
			if ( width == 0 )
				break;
			if ( height < 1 || Math.Max( width, height ) > 8192 || (height & (height - 1)) != 0 || (width & (width - 1)) != 0 )
				throw new InvalidDataException( "Unexpected PAA dimensions." );
			int size = reader.ReadUInt16() | (reader.ReadByte() << 16);
			if ( size == 0 || size > stream.Length - stream.Position )
				throw new InvalidDataException( "Invalid PAA mip length." );
			if ( Width == 0 )
			{
				Width = width;
				Height = height;
			}
			int level = Math.Max( width, height );
			if ( retained is not null && level > maxLevel )
			{
				stream.Position += size;
				continue;
			}
			int offset = checked((int)(retained?.Length ?? stream.Position));
			if ( !levels.TryAdd( level, (offset, size, (flags & 0x8000) != 0) ) )
				throw new InvalidDataException( "Duplicate PAA mip size." );
			if ( retained is null )
				stream.Position += size;
			else
			{
				retained.SetLength( checked(offset + size) );
				stream.ReadExactly( retained.GetBuffer().AsSpan( offset, size ) );
			}
		}
		// Trim the stream's grown capacity rather than keep it for the texture's lifetime.
		data = original ?? (retained.GetBuffer().Length == retained.Length ? retained.GetBuffer() : retained.ToArray());
	}

	// No level is larger than the first, and doubling past it could overflow.
	int ClampTop( int top ) => Math.Min( top, Math.Max( Width, Height ) );

	public bool HasLevel( int size ) => levels.ContainsKey( size );

	/// <summary>
	/// The average colour of a BC3 texture, taken from its smallest level.
	/// DayZ's ground textures store a grey or empty average in their header.
	/// </summary>
	public System.Numerics.Vector3 CoarseMeanSrgb()
	{
		if ( BlockBytes != 16 || Width != Height || !HasLevel( 4 ) )
			return MeanSrgb;

		var block = ReadLevel( 4 ).AsSpan( 8 );
		var first = Rgb565( BitConverter.ToUInt16( block ) );
		var second = Rgb565( BitConverter.ToUInt16( block[2..] ) );
		uint selectors = BitConverter.ToUInt32( block[4..] );
		var sum = System.Numerics.Vector3.Zero;

		for ( int texel = 0; texel < 16; texel++, selectors >>= 2 )
		{
			sum += (selectors & 3) switch
			{
				0 => first,
				1 => second,
				2 => (2 * first + second) / 3,
				_ => (first + 2 * second) / 3
			};
		}

		return sum / 16;

		static System.Numerics.Vector3 Rgb565( ushort colour ) =>
			new( (colour >> 11) / 31f, ((colour >> 5) & 63) / 63f, (colour & 31) / 31f );
	}

	/// <summary>
	/// BC1 blocks as BC3, each prefixed with a fully opaque alpha block.
	/// </summary>
	internal static byte[] OpaqueBc3( byte[] blocks )
	{
		var result = new byte[blocks.Length * 2];
		for ( int i = 0; i < blocks.Length; i += 8 )
		{
			result[2 * i] = result[2 * i + 1] = 255;
			Array.Copy( blocks, i, result, 2 * i + 8, 8 );
		}

		return result;
	}

	// BC3 has a separate alpha block and always uses four-colour RGB interpolation.
	internal static byte[] OpaqueBc1( byte[] chain )
	{
		for ( int i = 0; i < chain.Length; i += 16 )
		{
			ulong bits = BitConverter.ToUInt64( chain, i );
			int a = (byte)bits, b = (byte)(bits >> 8);
			ulong indices = bits >> 16;
			if ( a == 255 && indices == 0 )
				continue;
			if ( a <= b && indices == 0xffffffffffffUL )
				continue;
			for ( int pixel = 0; pixel < 16; pixel++, indices >>= 3 )
			{
				int selector = (int)(indices & 7);
				bool opaque = selector switch
				{
					0 => a == 255,
					1 => b == 255,
					7 => a <= b,
					6 => false,
					_ => a == 255 && b == 255
				};
				if ( !opaque )
					return null;
			}
		}

		return Bc3Color( chain );
	}

	/// <summary>
	/// The colour of BC3 blocks as BC1, without their alpha.
	/// </summary>
	internal static byte[] Bc3Color( byte[] chain )
	{
		var rgb = new byte[chain.Length / 2];
		for ( int src = 8, dst = 0; dst < rgb.Length; src += 16, dst += 8 )
		{
			var block = chain.AsSpan( src, 8 );
			var output = rgb.AsSpan( dst, 8 );
			block.CopyTo( output );
			ushort a = BitConverter.ToUInt16( block ), b = BitConverter.ToUInt16( block[2..] );
			if ( a == b )
				output[4..].Clear();
			else if ( a < b )
			{
				block[2..4].CopyTo( output );
				block[..2].CopyTo( output[2..] );
				// Swap both endpoints and their two interpolants.
				BitConverter.TryWriteBytes( output[4..], BitConverter.ToUInt32( block[4..] ) ^ 0x55555555u );
			}
		}
		return rgb;
	}

	/// <summary>
	/// Raises the alpha of a BC3 mip chain until as much of every level passes the shader's cutoff as passes
	/// the authored one at full size. DayZ's foliage mips average their alpha away, so a distant crown would vanish.
	/// </summary>
	/// <param name="chain">Levels as <see cref="ReadMipChain"/> returns them, smallest first.</param>
	/// <param name="authored">The cutoff the game draws the texture with.</param>
	public void RestoreCoverage( byte[] chain, int top, float cutoff, float authored )
	{
		if ( BlockBytes != 16 )
			return;

		var sizes = new List<int>();
		top = ClampTop( top );
		for ( int w = 4; w <= top; w *= 2 )
			if ( HasLevel( w ) )
				sizes.Add( LevelBytes( w ) );
		if ( sizes.Count == 0 )
			return;

		Span<int> histogram = stackalloc int[256];
		int offset = chain.Length - sizes[^1];
		float target = Coverage( chain.AsSpan( offset, sizes[^1] ), histogram, authored * 255 );
		if ( target <= 0 )
			return;

		offset = 0;
		for ( int level = 0; level < sizes.Count; offset += sizes[level++] )
		{
			var blocks = chain.AsSpan( offset, sizes[level] );
			if ( Coverage( blocks, histogram, cutoff * 255 ) >= target )
				continue;

			// The alpha above which the target share of this level lies.
			int texels = blocks.Length, passed = 0, threshold = 255;
			while ( threshold > 1 && passed + histogram[threshold] <= target * texels )
				passed += histogram[threshold--];

			float gain = Math.Min( cutoff * 255 / threshold, 8 );
			for ( int i = 0; i < blocks.Length; i += 16 )
			{
				int first = blocks[i], second = blocks[i + 1];
				int a = Math.Min( 255, (int)MathF.Round( first * gain ) ), b = Math.Min( 255, (int)MathF.Round( second * gain ) );

				// Equal endpoints would switch an eight-step block to the six-step encoding.
				if ( first > second && a <= b )
					b = a - 1;

				blocks[i] = (byte)a;
				blocks[i + 1] = (byte)Math.Max( b, 0 );
			}
		}
	}

	/// <summary>
	/// The share of BC3 texels whose alpha is above a cutoff. Fills a histogram of their alpha.
	/// </summary>
	static float Coverage( ReadOnlySpan<byte> blocks, Span<int> histogram, float cutoff )
	{
		histogram.Clear();
		int above = 0;

		for ( int i = 0; i < blocks.Length; i += 16 )
		{
			int a = blocks[i], b = blocks[i + 1];
			ulong selectors = BitConverter.ToUInt64( blocks.Slice( i, 8 ) ) >> 16;

			for ( int texel = 0; texel < 16; texel++, selectors >>= 3 )
			{
				int k = (int)(selectors & 7);
				int alpha = k switch
				{
					0 => a,
					1 => b,
					_ when a > b => ((8 - k) * a + (k - 1) * b) / 7,
					6 => 0,
					7 => 255,
					_ => ((6 - k) * a + (k - 1) * b) / 5
				};

				histogram[alpha]++;
				if ( alpha > cutoff )
					above++;
			}
		}

		return above / (float)blocks.Length;
	}

	// Runtime textures expect the smallest available mip first. Copy stored BC
	// blocks directly into the final upload, decoding only packed or legacy mips.
	public byte[] ReadMipChain( int top, out int count, out int finestOffset )
	{
		int length = 0;
		count = 0;
		finestOffset = 0;
		top = ClampTop( top );
		for ( int w = IsRgba ? 1 : 4; w <= top; w *= 2 )
		{
			if ( !HasLevel( w ) )
				continue;
			finestOffset = length;
			length = checked(length + LevelBytes( w ));
			count++;
		}
		var result = new byte[length];
		int offset = 0;
		for ( int w = IsRgba ? 1 : 4; w <= top; w *= 2 )
		{
			if ( !HasLevel( w ) )
				continue;
			int size = LevelBytes( w );
			ReadLevelInto( w, result.AsSpan( offset, size ) );
			offset += size;
		}
		return result;
	}

	int LevelBytes( int width )
	{
		int ratio = width > 0 ? Math.Max( Width, Height ) / width : 0;
		if ( ratio == 0 )
			throw new InvalidDataException( "PAA level larger than its first." );
		if ( IsRgba )
			return checked(Math.Max( Width / ratio, 1 ) * Math.Max( Height / ratio, 1 ) * 4);
		return Math.Max( Width / ratio / 4, 1 ) * Math.Max( Height / ratio / 4, 1 ) * BlockBytes;
	}

	// A small filler tile can share a satellite array with aerial photographs.
	// Enlarge its encoded pixels exactly, including BC1's transparent selector.
	public byte[] ExpandBc1Level( int size )
	{
		if ( BlockBytes != 8 || Width != Height || Width < 4 || size <= Width || size % Width != 0 )
			throw new InvalidDataException( "Expected a square BC1 tile and an integral enlargement." );
		var source = ReadLevel( Width );
		var result = new byte[checked(size * size / 2)];
		int scale = size / Width;
		for ( int y = 0; y < size; y += 4 )
			for ( int x = 0; x < size; x += 4 )
			{
				int src = 8 * ((y / scale / 4) * (Width / 4) + x / scale / 4);
				int dst = 8 * ((y / 4) * (size / 4) + x / 4);
				Array.Copy( source, src, result, dst, 4 );
				for ( int row = 0; row < 4; row++ )
				{
					int selectors = source[src + 4 + ((y + row) / scale & 3)];
					for ( int col = 0; col < 4; col++ )
					{
						int shift = 2 * ((x + col) / scale & 3);
						result[dst + 4 + row] |= (byte)(((selectors >> shift) & 3) << (2 * col));
					}
				}
			}
		return result;
	}

	public byte[] ReadLevel( int width )
	{
		var result = new byte[LevelBytes( width )];
		ReadLevelInto( width, result );
		return result;
	}

	internal void ReadLevelInto( int width, Span<byte> target )
	{
		var (offset, size, packed) = levels[width];
		if ( target.Length != LevelBytes( width ) )
			throw new InvalidDataException( "Incorrect PAA destination size." );
		if ( !IsRgba && !packed )
		{
			if ( size != target.Length )
				throw new InvalidDataException( "Incorrect PAA block count." );
			data.AsSpan( offset, size ).CopyTo( target );
			return;
		}
		using var reader = new BinaryReader( new MemoryStream( data, offset, size, writable: false ) );
		if ( IsRgba )
			ReadLegacy( reader, target );
		else
			LzoBlock.ReadInto( reader, target );
	}

	void ReadLegacy( BinaryReader reader, Span<byte> rgba )
	{
		int pixelCount = rgba.Length / 4;
		// Retail non-DXT mips use LZSS even for the smallest level, with a signed byte checksum.
		var raw = reader.Lzss( checked(pixelCount * 2), signedChecksum: true );
		if ( reader.BaseStream.Position != reader.BaseStream.Length )
			throw new InvalidDataException( "Incorrect PAA mip length." );

		for ( int i = 0; i < pixelCount; i++ )
		{
			int p = 4 * i;
			int value = raw[2 * i] | raw[2 * i + 1] << 8;
			if ( encoding == 0x8080 )
			{
				rgba[p] = rgba[p + 1] = rgba[p + 2] = raw[2 * i];
				rgba[p + 3] = raw[2 * i + 1];
			}
			else if ( encoding == 0x4444 )
			{
				rgba[p] = (byte)(((value >> 8) & 15) * 17);
				rgba[p + 1] = (byte)(((value >> 4) & 15) * 17);
				rgba[p + 2] = (byte)((value & 15) * 17);
				rgba[p + 3] = (byte)((value >> 12) * 17);
			}
			else
			{
				for ( int c = 0; c < 3; c++ )
				{
					int channel = (value >> ((2 - c) * 5)) & 31;
					rgba[p + c] = (byte)((channel << 3) | (channel >> 2));
				}
				rgba[p + 3] = (value & 0x8000) == 0 ? (byte)0 : (byte)255;
			}
		}
	}
}
