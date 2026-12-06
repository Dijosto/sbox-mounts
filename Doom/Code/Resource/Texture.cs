using System;
using Doom.Wad;

namespace Doom;

/// <summary>
/// A paletted picture (flat, wall texture or sprite) as an RGBA texture. Surfaces are always
/// texture arrays, one slice per animation frame, because the Doom shader cycles through slices.
/// </summary>
public sealed class PictureTextureLoader( Palette palette, Func<Picture>[] frames, bool array ) : ResourceLoader<GameMount>
{
	protected override object Load()
	{
		var pictures = frames.Select( f => f() ).ToArray();
		if ( pictures.Length == 0 || pictures[0] is null )
			return null;

		int width = pictures[0].Width;
		int height = pictures[0].Height;

		if ( !array )
			return CreateStreamed( Path, width, height, rgba => pictures[0].WriteRgba( palette, rgba ) );

		int slice = width * height * 4;
		var data = new byte[slice * pictures.Length];

		for ( int f = 0; f < pictures.Length; f++ )
		{
			// Every frame of an animation has to match the first in size; Doom has the same rule.
			var picture = pictures[f] is { } p && p.Width == width && p.Height == height ? p : pictures[0];
			picture.WriteRgba( palette, data.AsSpan( f * slice, slice ) );
		}

		return Texture.CreateArray( width, height, pictures.Length, ImageFormat.RGBA8888 )
			.WithName( Path )
			.WithData( data )
			.WithStaticUsage()
			.Finish();
	}

	/// <summary>
	/// An RGBA texture with a full mip chain, box filtered from the pixels <paramref name="write"/> draws each time the engine streams it in.
	/// </summary>
	internal static Texture CreateStreamed( string name, int width, int height, Action<byte[]> write )
	{
		var mips = (int)Math.Log2( Math.Max( width, height ) ) + 1;
		return Texture.Create( width, height, ImageFormat.RGBA8888 )
			.WithName( name )
			.WithMips( mips )
			.WithGPUOnlyUsage()
			.WithStreamedData( Read )
			.Finish();

		byte[] Read( int top )
		{
			var chain = new byte[mips][];
			write( chain[0] = new byte[width * height * 4] );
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
