using System;
using System.Buffers.Binary;
using System.IO;

namespace Unity.Formats;

/// <summary>
/// A texture's pixels, turned upright. Unity stores images bottom row first.
/// </summary>
internal sealed class UnityTexture
{
	public enum Encoding
	{
		Rgba32,
		Dxt1,
		Dxt5
	}

	public string Name;
	public int Width;
	public int Height;
	public int MipCount;
	public Encoding Format;

	/// <summary>
	/// Every mip level, largest first.
	/// </summary>
	public byte[] Data;

	// Unity's TextureFormat values.
	const int Alpha8 = 1, Rgb24 = 3, Rgba32 = 4, Argb32 = 5, Rgb565 = 7, Dxt1 = 10, Dxt5 = 12, Bgra32 = 14, Bptc = 25, R8 = 63;

	public static UnityTexture Read( UnityAsset asset )
	{
		var data = asset.Read();
		var texture = new UnityTexture
		{
			Name = data.String( "m_Name" ),
			Width = data.Int( "m_Width" ),
			Height = data.Int( "m_Height" ),
			MipCount = Math.Max( data.Int( "m_MipCount" ), 1 )
		};
		if ( data.Int( "m_TextureDimension" ) != 2 || data.Int( "m_ImageCount" ) != 1 ) throw new NotSupportedException( "Only single 2D textures are supported." );

		var source = data.Array<byte>( "image data" );
		var stream = data.Struct( "m_StreamData" );
		if ( stream?.String( "path" ) is { Length: > 0 } path )
			source = asset.File.Content.ReadResource( path, stream.Long( "offset" ), stream.Int( "size" ) );

		int format = data.Int( "m_TextureFormat" );
		texture.Format = format switch
		{
			Dxt1 => Encoding.Dxt1,
			Dxt5 => Encoding.Dxt5,
			_ => Encoding.Rgba32
		};

		var output = new MemoryStream();
		int offset = 0;
		for ( int mip = 0; mip < texture.MipCount; mip++ )
		{
			int width = Math.Max( texture.Width >> mip, 1 ), height = Math.Max( texture.Height >> mip, 1 );
			int size = SourceSize( format, width, height );
			if ( offset + size > source.Length )
			{
				// Some textures are stored without the smallest levels they declare.
				if ( mip == 0 ) throw new InvalidDataException( "Texture data is too short." );
				texture.MipCount = mip;
				break;
			}
			var level = source.AsSpan( offset, size );
			offset += size;
			output.Write( format switch
			{
				Dxt1 => FlipBlocks( level, width, height, 8 ),
				Dxt5 => FlipBlocks( level, width, height, 16 ),
				Bptc => FlipRows( DecodeBc7( level, width, height ), width, height ),
				_ => FlipRows( ToRgba( level, format, width * height ), width, height )
			} );
		}
		texture.Data = output.ToArray();
		return texture;
	}

	/// <summary>
	/// A texture's largest level as plain pixels, four bytes each, top row first.
	/// </summary>
	public static (byte[] Rgba, int Width, int Height) Pixels( UnityAsset asset )
	{
		var data = asset.Read();
		int width = data.Int( "m_Width" ), height = data.Int( "m_Height" ), format = data.Int( "m_TextureFormat" );
		var source = data.Array<byte>( "image data" );
		var stream = data.Struct( "m_StreamData" );
		if ( stream?.String( "path" ) is { Length: > 0 } path )
			source = asset.File.Content.ReadResource( path, stream.Long( "offset" ), stream.Int( "size" ) );
		int size = SourceSize( format, width, height );
		if ( width <= 0 || height <= 0 || size > source.Length ) throw new InvalidDataException( "Texture data is too short." );
		var level = source.AsSpan( 0, size );
		var pixels = format switch
		{
			Dxt1 => DecodeDxt( level, width, height, false ),
			Dxt5 => DecodeDxt( level, width, height, true ),
			Bptc => DecodeBc7( level, width, height ),
			_ => ToRgba( level, format, width * height )
		};
		return (FlipRows( pixels, width, height ), width, height);
	}

	static byte[] DecodeDxt( ReadOnlySpan<byte> blocks, int width, int height, bool alpha )
	{
		var output = new byte[width * height * 4];
		int across = (width + 3) / 4, down = (height + 3) / 4, size = alpha ? 16 : 8;
		Span<byte> colours = stackalloc byte[16];
		Span<byte> alphas = stackalloc byte[8];
		for ( int by = 0; by < down; by++ )
		{
			for ( int bx = 0; bx < across; bx++ )
			{
				var block = blocks.Slice( (by * across + bx) * size, size );
				var colour = block[(size - 8)..];
				ushort first = BinaryPrimitives.ReadUInt16LittleEndian( colour ), second = BinaryPrimitives.ReadUInt16LittleEndian( colour[2..] );
				uint bits = BinaryPrimitives.ReadUInt32LittleEndian( colour[4..] );
				for ( int c = 0; c < 2; c++ )
				{
					int packed = c == 0 ? first : second;
					colours[c * 4] = (byte)(((packed >> 11) & 31) * 255 / 31);
					colours[c * 4 + 1] = (byte)(((packed >> 5) & 63) * 255 / 63);
					colours[c * 4 + 2] = (byte)((packed & 31) * 255 / 31);
					colours[c * 4 + 3] = 255;
				}
				bool four = alpha || first > second;
				for ( int c = 0; c < 3; c++ )
				{
					colours[8 + c] = (byte)(four ? (2 * colours[c] + colours[4 + c]) / 3 : (colours[c] + colours[4 + c]) / 2);
					colours[12 + c] = (byte)(four ? (colours[c] + 2 * colours[4 + c]) / 3 : 0);
				}
				colours[11] = 255;
				colours[15] = (byte)(four ? 255 : 0);

				ulong indices = 0;
				if ( alpha )
				{
					alphas[0] = block[0];
					alphas[1] = block[1];
					bool eight = alphas[0] > alphas[1];
					for ( int a = 2; a < 8; a++ )
					{
						alphas[a] = eight ? (byte)(((8 - a) * alphas[0] + (a - 1) * alphas[1]) / 7)
							: a < 6 ? (byte)(((6 - a) * alphas[0] + (a - 1) * alphas[1]) / 5) : (byte)(a == 6 ? 0 : 255);
					}
					indices = BinaryPrimitives.ReadUInt64LittleEndian( block ) >> 16;
				}

				for ( int py = 0; py < 4; py++ )
				{
					for ( int px = 0; px < 4; px++ )
					{
						int x = bx * 4 + px, y = by * 4 + py;
						if ( x >= width || y >= height ) continue;
						int texel = py * 4 + px, c = (int)((bits >> (texel * 2)) & 3) * 4, at = (y * width + x) * 4;
						output[at] = colours[c];
						output[at + 1] = colours[c + 1];
						output[at + 2] = colours[c + 2];
						output[at + 3] = alpha ? alphas[(int)((indices >> (texel * 3)) & 7)] : colours[c + 3];
					}
				}
			}
		}
		return output;
	}

	static int SourceSize( int format, int width, int height ) => format switch
	{
		Alpha8 or R8 => width * height,
		Rgb565 => width * height * 2,
		Rgb24 => width * height * 3,
		Rgba32 or Argb32 or Bgra32 => width * height * 4,
		Dxt1 => ((width + 3) / 4) * ((height + 3) / 4) * 8,
		Dxt5 or Bptc => ((width + 3) / 4) * ((height + 3) / 4) * 16,
		_ => throw new NotSupportedException( $"Unsupported texture format {format}." )
	};

	static byte[] ToRgba( ReadOnlySpan<byte> source, int format, int pixels )
	{
		var output = new byte[pixels * 4];
		for ( int i = 0; i < pixels; i++ )
		{
			var pixel = output.AsSpan( i * 4, 4 );
			switch ( format )
			{
				case Rgba32:
					source.Slice( i * 4, 4 ).CopyTo( pixel );
					break;
				case Argb32:
					pixel[0] = source[i * 4 + 1]; pixel[1] = source[i * 4 + 2]; pixel[2] = source[i * 4 + 3]; pixel[3] = source[i * 4];
					break;
				case Bgra32:
					pixel[0] = source[i * 4 + 2]; pixel[1] = source[i * 4 + 1]; pixel[2] = source[i * 4]; pixel[3] = source[i * 4 + 3];
					break;
				case Rgb24:
					source.Slice( i * 3, 3 ).CopyTo( pixel );
					pixel[3] = 255;
					break;
				case Rgb565:
					int color = BinaryPrimitives.ReadUInt16LittleEndian( source[(i * 2)..] );
					int r = color >> 11, g = (color >> 5) & 63, b = color & 31;
					pixel[0] = (byte)((r << 3) | (r >> 2)); pixel[1] = (byte)((g << 2) | (g >> 4)); pixel[2] = (byte)((b << 3) | (b >> 2)); pixel[3] = 255;
					break;
				case Alpha8:
					pixel[0] = pixel[1] = pixel[2] = 255;
					pixel[3] = source[i];
					break;
				case R8:
					pixel[0] = source[i];
					pixel[3] = 255;
					break;
			}
		}
		return output;
	}

	static byte[] DecodeBc7( ReadOnlySpan<byte> blocks, int width, int height )
	{
		var pixels = Bc7.DecodeRect( blocks, width, 0, 0, width, height );
		var output = new byte[pixels.Length * 4];
		for ( int i = 0; i < pixels.Length; i++ )
		{
			output[i * 4] = pixels[i].r;
			output[i * 4 + 1] = pixels[i].g;
			output[i * 4 + 2] = pixels[i].b;
			output[i * 4 + 3] = pixels[i].a;
		}
		return output;
	}

	static byte[] FlipRows( ReadOnlySpan<byte> pixels, int width, int height )
	{
		var output = new byte[pixels.Length];
		int row = width * 4;
		for ( int y = 0; y < height; y++ ) pixels.Slice( y * row, row ).CopyTo( output.AsSpan( (height - 1 - y) * row ) );
		return output;
	}

	/// <summary>
	/// Flips a block-compressed image without decoding it: the rows of blocks are reversed, and so are the rows within each block.
	/// </summary>
	static byte[] FlipBlocks( ReadOnlySpan<byte> blocks, int width, int height, int blockSize )
	{
		int across = (width + 3) / 4, down = (height + 3) / 4;
		// Rows of a block that lie outside the image stay where they are.
		int rows = Math.Min( height, 4 );
		if ( height > 4 && height % 4 != 0 ) throw new NotSupportedException( "Block-compressed textures must be a multiple of four pixels high." );
		var output = new byte[blocks.Length];
		for ( int y = 0; y < down; y++ )
		{
			for ( int x = 0; x < across; x++ )
			{
				var source = blocks.Slice( (y * across + x) * blockSize, blockSize );
				var target = output.AsSpan( ((down - 1 - y) * across + x) * blockSize, blockSize );
				source.CopyTo( target );
				var color = target[(blockSize - 8)..];
				for ( int row = 0; row < rows / 2; row++ ) (color[4 + row], color[4 + rows - 1 - row]) = (color[4 + rows - 1 - row], color[4 + row]);
				if ( blockSize != 16 ) continue;

				// Alpha: two endpoints, then sixteen 3-bit indices, twelve bits to a row.
				ulong alpha = BinaryPrimitives.ReadUInt64LittleEndian( target );
				ulong indices = alpha >> 16, flipped = 0;
				for ( int row = 0; row < 4; row++ )
				{
					int from = row < rows ? rows - 1 - row : row;
					flipped |= ((indices >> (from * 12)) & 0xFFF) << (row * 12);
				}
				BinaryPrimitives.WriteUInt64LittleEndian( target, (alpha & 0xFFFF) | (flipped << 16) );
			}
		}
		return output;
	}
}
