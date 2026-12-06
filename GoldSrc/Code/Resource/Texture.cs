using GoldSrc.Bsp;

namespace GoldSrc;

class WadTextureLoader( Wad wad, string lumpName, bool decal ) : ResourceLoader<GameMount>
{
	protected override object Load()
	{
		var source = MipTex.Read( wad.GetLumpData( lumpName ) );
		if ( source is not { HasPixels: true } )
			return null;

		var mips = MipTex.MipCount( source.Width, source.Height );
		// Reads the lump from the WAD again each time mips stream in.
		return Texture.Create( source.Width, source.Height )
			.WithMips( mips )
			.WithGPUOnlyUsage()
			.WithStreamedData( top => MipTex.Read( wad.GetLumpData( lumpName ) ) is { HasPixels: true } texture
				? MipTex.PackMips( texture.Width, texture.Height, mips, top, 4, mip => Decode( texture, mip ) ) : null )
			.Finish();
	}

	private byte[] Decode( BspTexture texture, int mip )
	{
		var palette = texture.Palette;
		var indexedAlpha = decal && !(palette[765] == 0 && palette[766] == 0 && palette[767] == 255);
		if ( !indexedAlpha )
			return MipTex.ToRgba( texture, lumpName.StartsWith( '{' ), mip );

		var indices = mip == 0 ? texture.Indices : texture.Mips[mip - 1];
		var imageData = new byte[indices.Length * 4];
		for ( var i = 0; i < indices.Length; i++ )
		{
			imageData[i * 4] = palette[765];
			imageData[i * 4 + 1] = palette[766];
			imageData[i * 4 + 2] = palette[767];
			imageData[i * 4 + 3] = indices[i];
		}
		return imageData;
	}
}
