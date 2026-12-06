using System;

namespace Quake;

class QuakeTexture( string pakDir, string fileName ) : ResourceLoader<QuakeMount>
{
	public string PakDir { get; set; } = pakDir;
	public string FileName { get; set; } = fileName;

	public BinaryReader Read()
	{
		return new BinaryReader( Host.GetFileStream( PakDir, FileName ) );
	}

	protected override object Load()
	{
		var palette = Host.GetPalette( PakDir );
		if ( palette is null ) return null;

		using var br = Read();

		var width = br.ReadInt32();
		var height = br.ReadInt32();

		var data = br.ReadBytes( width * height );

		return CreateStreamed( width, height, () => Decode( data, palette ) );
	}

	/// <summary>Palette indices as RGBA, index 255 transparent.</summary>
	internal static byte[] Decode( byte[] indices, byte[] palette )
	{
		var imageData = new byte[indices.Length * 4];
		int offset = 0;

		for ( var i = 0; i < indices.Length; i++ )
		{
			var index = indices[i];
			var paletteOffset = index * 3;

			imageData[offset++] = palette[paletteOffset];
			imageData[offset++] = palette[paletteOffset + 1];
			imageData[offset++] = palette[paletteOffset + 2];
			imageData[offset++] = (index == 255) ? (byte)0 : (byte)255;
		}

		return imageData;
	}

	/// <summary>
	/// An RGBA texture with a full mip chain, box filtered from <paramref name="decode"/>'s pixels each time the engine streams it in.
	/// </summary>
	internal static Texture CreateStreamed( int width, int height, Func<byte[]> decode )
	{
		var mips = (int)Math.Log2( Math.Max( width, height ) ) + 1;
		return Texture.Create( width, height, ImageFormat.RGBA8888 )
			.WithMips( mips )
			.WithGPUOnlyUsage()
			.WithStreamedData( Read )
			.Finish();

		byte[] Read( int top )
		{
			var chain = new byte[mips][];
			chain[0] = decode();
			int w = width, h = height;
			for ( int m = 1; m < mips; m++ )
			{
				int nw = Math.Max( 1, w / 2 ), nh = Math.Max( 1, h / 2 );
				var src = chain[m - 1];
				var dst = chain[m] = new byte[nw * nh * 4];
				for ( int y = 0; y < nh; y++ )
				{
					int r0 = y * 2 * w, r1 = Math.Min( y * 2 + 1, h - 1 ) * w;
					for ( int x = 0; x < nw; x++ )
					{
						int x0 = x * 2, x1 = Math.Min( x * 2 + 1, w - 1 );
						for ( int c = 0; c < 4; c++ )
							dst[(y * nw + x) * 4 + c] = (byte)((src[(r0 + x0) * 4 + c] + src[(r0 + x1) * 4 + c] + src[(r1 + x0) * 4 + c] + src[(r1 + x1) * 4 + c] + 2) / 4);
					}
				}
				w = nw; h = nh;
			}

			// Mips top .. mips - 1, smallest first
			var data = new byte[chain.Skip( top ).Sum( m => m.Length )];
			var offset = data.Length;
			for ( int m = top; m < mips; m++ )
			{
				offset -= chain[m].Length;
				chain[m].CopyTo( data, offset );
			}
			return data;
		}
	}
}
