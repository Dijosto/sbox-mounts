using System;
using System.Buffers.Binary;
using System.Numerics;

namespace SeriousEngine3;

public sealed class TextureLoader( string name ) : ResourceLoader<GameMount>
{
	enum TextureFormat
	{
		Opaque = 2,
		Translucent = 3,
		GrayscaleTranslucent = 6,
		AlphaOnly = 8,
		CompressedOpaque = 9,
		CompressedTranslucent = 10
	}

	protected override object Load()
	{
		if ( Read() is not { } texture ) return Texture.Black;
		var (width, height, formatId, _) = texture;

		var fullMipCount = BitOperations.Log2( (uint)Math.Max( width, height ) ) + 1;
		var (format, mipCount) = formatId switch
		{
			TextureFormat.Opaque => (ImageFormat.RGB888, fullMipCount),
			TextureFormat.Translucent or TextureFormat.GrayscaleTranslucent => (ImageFormat.RGBA8888, fullMipCount),
			TextureFormat.AlphaOnly => (ImageFormat.A8, fullMipCount),
			TextureFormat.CompressedOpaque => (ImageFormat.DXT1, CompressedMipCount( width, height )),
			TextureFormat.CompressedTranslucent => (ImageFormat.DXT5, CompressedMipCount( width, height )),
			_ => (ImageFormat.None, 0)
		};
		if ( mipCount == 0 ) return Texture.Black;

		// The mips are decoded from the file again each time the engine streams them in.
		return Texture.Create( width, height, format )
			.WithMips( mipCount )
			.WithGPUOnlyUsage()
			.WithStreamedData( top => Read() is { } t ? Decode( t.Width, t.Height, t.Format, t.Bytes, top ) : null )
			.Finish();
	}

	(int Width, int Height, TextureFormat Format, byte[] Bytes)? Read()
	{
		var meta = CTSEMeta.Read( Host.GetBytes( name ) );
		var obj = FindTextureObject( meta );
		if ( obj == null ) return null;

		var members = obj.Value.Struct.Base.Struct.Members;

		var width = members[0].SLONG;
		var height = members[1].SLONG;
		if ( width <= 0 || height <= 0 ) return null;

		var formatId = (TextureFormat)members[3].SLONGEnum;
		var bytes = members[4].BulkBytes ?? members[4].Elements.Select( b => b.UBYTE ).ToArray();
		return (width, height, formatId, bytes);
	}

	static byte[] Decode( int width, int height, TextureFormat formatId, byte[] src, int top ) => formatId switch
	{
		TextureFormat.Opaque => DecodePixels( src, width, height, 3, [0, 1, 2], top ),
		TextureFormat.Translucent => DecodePixels( src, width, height, 4, [0, 1, 2, 3], top ),
		TextureFormat.GrayscaleTranslucent => DecodePixels( src, width, height, 2, [0, 0, 0, 1], top ),
		TextureFormat.AlphaOnly => DecodePixels( src, width, height, 1, [0], top ),
		TextureFormat.CompressedOpaque => DecodeCompressed( width, height, src, src.Length / 8 * 2, -1, top ),
		TextureFormat.CompressedTranslucent => DecodeCompressed( width, height, src, (src.Length >> 1) >> 2, src.Length >> 1, top ),
		_ => null
	};

	static InternalObject FindTextureObject( CTSEMeta meta )
	{
		foreach ( var typeName in TextureTypes )
		{
			var list = meta.GetObjectsOfType( typeName );
			if ( list.Count > 0 ) return list[0];
		}
		return null;
	}

	static readonly string[] TextureTypes = { "CStaticTexture", "CAnimTexture" };

	private static byte[] DecodePixels( byte[] src, int width, int height, int srcChannels, ReadOnlySpan<int> channelMap, int top )
	{
		var mipCount = BitOperations.Log2( (uint)Math.Max( width, height ) ) + 1;
		var pixelsPerChannel = src.Length / srcChannels;
		int dstChannels = channelMap.Length;

		for ( int c = 0; c < srcChannels; c++ )
		{
			int offset = c * pixelsPerChannel;
			byte acc = 0;

			for ( int i = 0; i < pixelsPerChannel; i++ )
			{
				acc = (byte)(acc + src[offset + i]);
				src[offset + i] = acc;
			}
		}

		int srcPixel = 0;
		for ( int m = 0; m < top; m++ ) srcPixel += Math.Max( 1, width >> m ) * Math.Max( 1, height >> m );

		var dst = new byte[(pixelsPerChannel - srcPixel) * dstChannels];
		int dstOffset = dst.Length;

		for ( int m = top; m < mipCount; m++ )
		{
			int w = Math.Max( 1, width >> m );
			int h = Math.Max( 1, height >> m );
			int pixels = w * h;

			dstOffset -= pixels * dstChannels;
			int d = dstOffset;

			for ( int p = 0; p < pixels; p++, srcPixel++ )
			{
				for ( int c = 0; c < dstChannels; c++ )
					dst[d++] = src[channelMap[c] * pixelsPerChannel + srcPixel];
			}
		}

		return dst;
	}

	private static int CompressedMipCount( int width, int height )
		=> Math.Max( 1, BitOperations.Log2( (uint)Math.Min( width, height ) ) - 1 );

	// Colours are stored as two delta-encoded little-endian ushort planes.
	private static ushort[] DecodeColors( ReadOnlySpan<byte> src, int count )
	{
		var colors = new ushort[count];
		ushort acc = 0;
		for ( var i = 0; i < count; i++ )
		{
			acc = (ushort)(acc + BinaryPrimitives.ReadUInt16LittleEndian( src[(i << 1)..] ));
			colors[i] = acc;
		}
		return colors;
	}

	// Layout: color0 plane, color1 plane, uint lookup plane, then (DXT5 only) 8-byte alpha blocks at alphaOffset.
	private static byte[] DecodeCompressed( int width, int height, byte[] src, int colorBytes, int alphaOffset, int top )
	{
		var mipCount = CompressedMipCount( width, height );
		var nColors = colorBytes >> 1;
		var color0 = DecodeColors( src.AsSpan( 0, colorBytes ), nColors );
		var color1 = DecodeColors( src.AsSpan( colorBytes, colorBytes ), nColors );
		var lookup = src.AsSpan( colorBytes << 1 );
		var hasAlpha = alphaOffset >= 0;
		var blockSize = hasAlpha ? 16 : 8;

		Span<int> blocksPerMip = stackalloc int[mipCount];
		Span<int> colorEntry = stackalloc int[mipCount];

		var colorIdx = 0;
		var w = width;
		var h = height;

		for ( var m = 0; m < mipCount; m++, w = Math.Max( 1, w >> 1 ), h = Math.Max( 1, h >> 1 ) )
		{
			var blocksX = Math.Max( 1, (w + 3) >> 2 );
			var blocksY = Math.Max( 1, (h + 3) >> 2 );
			var blockCount = blocksX * blocksY;

			blocksPerMip[m] = blockCount;
			colorEntry[m] = colorIdx;

			colorIdx += blockCount;
		}

		var packed = new byte[(colorIdx - colorEntry[top]) * blockSize];
		var dst = packed.AsSpan();

		for ( var m = mipCount - 1; m >= top; m-- )
		{
			var blocks = blocksPerMip[m];

			for ( var i = 0; i < blocks; i++ )
			{
				var entry = colorEntry[m] + i;

				if ( hasAlpha )
				{
					src.AsSpan( alphaOffset + (entry << 3), 8 ).CopyTo( dst );
					dst = dst[8..];
				}

				BinaryPrimitives.WriteUInt16LittleEndian( dst, color0[entry] );
				BinaryPrimitives.WriteUInt16LittleEndian( dst[2..], color1[entry] );
				lookup.Slice( entry << 2, 4 ).CopyTo( dst[4..] );
				dst = dst[8..];
			}
		}

		return packed;
	}
}
