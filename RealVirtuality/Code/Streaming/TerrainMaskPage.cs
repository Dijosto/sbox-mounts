namespace RealVirtuality;

/// <summary>
/// One terrain mask at full resolution, as BC3 blocks ready to copy into the atlas.
/// </summary>
internal sealed record TerrainMaskPage( int Size, byte[] Blocks )
{
	internal static TerrainMaskPage Decode( byte[] bytes )
	{
		var image = new PaaTexture( bytes );
		if ( image.Width != image.Height || image.Width < 4 || image.BlockBytes is not (8 or 16) )
			throw new InvalidDataException( "Expected a square BC1 or BC3 terrain mask." );
		var blocks = image.ReadLevel( image.Width );
		if ( image.BlockBytes == 16 )
			return new( image.Width, blocks );
		return new( image.Width, PaaTexture.OpaqueBc3( blocks ) );
	}
}
