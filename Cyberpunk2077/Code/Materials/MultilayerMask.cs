using Cyberpunk2077.Red;
using System.Buffers.Binary;

namespace Cyberpunk2077;

/// <summary>
/// Decodes a multilayer mask (.mlmask, <c>Multilayer_Mask</c>) into one 8-bit coverage image per layer.
/// </summary>
/// <remarks>
/// The PC blob (<c>rendRenderMultilayerMaskBlobPC</c>) stores the masks as a sparse tile atlas:
/// <list type="bullet">
/// <item><c>atlasData</c>: one BC4 image, <c>atlasWidth</c> × <c>atlasHeight</c>, cut into cells of
/// <c>maskTileSize</c> + 2 texels (the tile with a one texel border copied from its neighbours).</item>
/// <item><c>tilesData</c>: little-endian u32s. First one (start, layer bits) pair per tile of the full-resolution
/// mask (<c>maskWidth</c> × <c>maskHeight</c> in tiles of <c>maskTileSize</c>, row-major), then one pair per tile of
/// the low-resolution mask (<c>maskWidthLow</c> × <c>maskHeightLow</c>). Bit l set means the tile has data for layer l;
/// its atlas cells are listed, in layer order, from u32 index <c>start</c>: x in bits 0-9, y in bits 10-19 (in cells),
/// bits 20+ holding the low level's scale, which the header already gives.</item>
/// </list>
/// Each layer lives in one of the two levels: smooth layers only at the low resolution, detailed ones only at the
/// full resolution. Layer 0 is the base and covers everything. Rows are stored bottom-up relative to texture
/// coordinates (checked against mesh UV islands), so the images are flipped to put V = 0 at row 0.
/// </remarks>
internal static class MultilayerMask
{
	/// <summary>
	/// Coverage per layer: the first <see cref="Width"/> × <see cref="Height"/> bytes of each array, which is borrowed
	/// from <see cref="Scratch"/> until the images are disposed. Null for layers without data.
	/// </summary>
	public sealed record Images( int Width, int Height, byte[][] Layers ) : IDisposable
	{
		public ReadOnlySpan<byte> Layer( int layer ) => Layers[layer].AsSpan( 0, Width * Height );

		public void Dispose()
		{
			for ( var layer = 0; layer < Layers.Length; layer++ )
			{
				if ( Layers[layer] is { } image ) Scratch.Return( image );
				Layers[layer] = null;
			}
		}
	}

	/// <summary>
	/// The mask's per-layer coverage, or null if it's neither in the archives nor embedded in a file read so far.
	/// </summary>
	public static Images Read( GameMount mount, RedResourceRef resource )
	{
		// Terrain keeps its mask inside its mesh, which registers it with the mount when read
		var root = mount.OpenResource( resource );
		if ( root is null ) return null;
		if ( root.Type != "Multilayer_Mask" ) throw new InvalidDataException( $"{resource} is a {root.Type}, not a multilayer mask." );

		var blob = root.Object( "renderResourceBlob" )?.Object( "renderResourceBlobPC" );
		if ( blob?.Type != "rendRenderMultilayerMaskBlobPC" ) throw new NotSupportedException( $"{resource} has no PC mask blob ({blob?.Type ?? "none"})." );

		var header = blob.Object( "header" ) ?? throw new InvalidDataException( $"{resource} has no mask header." );
		var atlasWidth = (int)header.Integer( "atlasWidth" );
		var atlasHeight = (int)header.Integer( "atlasHeight" );
		var layerCount = (int)header.Integer( "numLayers" );
		var width = (int)header.Integer( "maskWidth" );
		var height = (int)header.Integer( "maskHeight" );
		var lowWidth = (int)header.Integer( "maskWidthLow" );
		var lowHeight = (int)header.Integer( "maskHeightLow" );
		var tileSize = (int)header.Integer( "maskTileSize" );

		if ( atlasWidth <= 0 || atlasHeight <= 0 || width <= 0 || height <= 0 || tileSize <= 0 || layerCount is <= 0 or > 32 || lowWidth < 0 || lowHeight < 0 )
			throw new InvalidDataException( $"{resource} has an invalid mask header." );

		var atlasData = blob.Buffer( "atlasData" )?.Data ?? throw new InvalidDataException( $"{resource} has no mask atlas." );
		var tiles = blob.Buffer( "tilesData" )?.Data ?? throw new InvalidDataException( $"{resource} has no mask tiles." );

		var full = new Level( width, height, tileSize, 0 );
		var low = new Level( lowWidth, lowHeight, tileSize, full.TileCount );
		if ( (long)(full.TileCount + low.TileCount) * 8 > tiles.Length ) throw new InvalidDataException( $"{resource} tile table is truncated." );

		// A mask's images run to megabytes each and are only passed through, into its texture: all scratch memory
		var images = new Images( width, height, new byte[layerCount][] );
		var atlas = Scratch.Rent( atlasWidth * atlasHeight );
		var lowImage = low.TileCount > 0 ? Scratch.Rent( lowWidth * lowHeight ) : null;
		try
		{
			DecodeBc4( atlasData, atlasWidth, atlasHeight, atlas );
			var fullBits = full.LayerBits( tiles );
			var lowBits = low.LayerBits( tiles );

			for ( var layer = 1; layer < layerCount; layer++ )
			{
				var bit = 1u << layer;
				if ( (fullBits & bit) == 0 && ((lowBits & bit) == 0 || lowImage is null) ) continue;

				var image = images.Layers[layer] = Scratch.Rent( width * height );
				if ( (fullBits & bit) != 0 )
				{
					full.Extract( tiles, atlas, atlasWidth, atlasHeight, layer, image );
				}
				else
				{
					low.Extract( tiles, atlas, atlasWidth, atlasHeight, layer, lowImage );
					Upscale( lowImage, lowWidth, lowHeight, image, width, height );
				}

				FlipRows( image, width, height );
			}

			return images;
		}
		catch
		{
			images.Dispose();
			throw;
		}
		finally
		{
			Scratch.Return( atlas );
			if ( lowImage is not null ) Scratch.Return( lowImage );
		}
	}

	/// <summary>
	/// One resolution of the mask: its tiles, and where its entries start in the tile table.
	/// </summary>
	readonly record struct Level( int Width, int Height, int TileSize, int FirstEntry )
	{
		public int TilesX => (Width + TileSize - 1) / TileSize;
		public int TilesY => (Height + TileSize - 1) / TileSize;
		public int TileCount => Width <= 0 || Height <= 0 ? 0 : TilesX * TilesY;

		public uint LayerBits( byte[] table )
		{
			var bits = 0u;
			for ( var i = 0; i < TileCount; i++ ) bits |= Read( table, (FirstEntry + i) * 2 + 1 );
			return bits;
		}

		/// <summary>
		/// One layer's coverage, into the first <see cref="Width"/> × <see cref="Height"/> bytes of <paramref name="image"/>.
		/// </summary>
		public void Extract( byte[] table, byte[] atlas, int atlasWidth, int atlasHeight, int layer, byte[] image )
		{
			var cell = TileSize + 2;
			image.AsSpan( 0, Width * Height ).Clear();

			for ( var tile = 0; tile < TileCount; tile++ )
			{
				var start = Read( table, (FirstEntry + tile) * 2 );
				var bits = Read( table, (FirstEntry + tile) * 2 + 1 );
				if ( (bits & (1u << layer)) == 0 ) continue;

				// Cells are listed in layer order, one per set bit.
				var entry = start + PopCount( bits & ((1u << layer) - 1) );
				var coordinate = Read( table, (int)entry );
				var cellX = (int)(coordinate & 0x3ff) * cell + 1;
				var cellY = (int)((coordinate >> 10) & 0x3ff) * cell + 1;
				if ( cellX + TileSize > atlasWidth || cellY + TileSize > atlasHeight ) throw new InvalidDataException( "Mask tile lies outside the atlas." );

				var x0 = tile % TilesX * TileSize;
				var y0 = tile / TilesX * TileSize;
				var columns = Math.Min( TileSize, Width - x0 );
				var rows = Math.Min( TileSize, Height - y0 );

				for ( var row = 0; row < rows; row++ )
					atlas.AsSpan( (cellY + row) * atlasWidth + cellX, columns ).CopyTo( image.AsSpan( (y0 + row) * Width + x0 ) );
			}
		}

		static uint PopCount( uint bits )
		{
			var count = 0u;
			for ( ; bits != 0; bits &= bits - 1 ) count++;
			return count;
		}

		static uint Read( byte[] table, int index )
		{
			if ( index < 0 || (long)index * 4 + 4 > table.Length ) throw new InvalidDataException( "Mask tile entry lies outside the tile table." );
			return BinaryPrimitives.ReadUInt32LittleEndian( table.AsSpan( index * 4 ) );
		}
	}

	/// <summary>
	/// Decode a BC4 image into the first <paramref name="width"/> × <paramref name="height"/> bytes of <paramref name="pixels"/>.
	/// </summary>
	static void DecodeBc4( byte[] data, int width, int height, byte[] pixels )
	{
		var blocksX = (width + 3) / 4;
		var blocksY = (height + 3) / 4;
		if ( data.Length < blocksX * blocksY * 8 ) throw new InvalidDataException( "Mask atlas is smaller than its BC4 size." );

		Span<byte> palette = stackalloc byte[8];

		for ( var by = 0; by < blocksY; by++ )
		{
			for ( var bx = 0; bx < blocksX; bx++ )
			{
				var block = data.AsSpan( (by * blocksX + bx) * 8, 8 );
				int r0 = block[0], r1 = block[1];
				palette[0] = (byte)r0;
				palette[1] = (byte)r1;

				if ( r0 > r1 )
				{
					for ( var i = 1; i < 7; i++ ) palette[i + 1] = (byte)(((7 - i) * r0 + i * r1) / 7);
				}
				else
				{
					for ( var i = 1; i < 5; i++ ) palette[i + 1] = (byte)(((5 - i) * r0 + i * r1) / 5);
					palette[6] = 0;
					palette[7] = 255;
				}

				var indices = (ulong)BinaryPrimitives.ReadUInt32LittleEndian( block[2..] ) | ((ulong)BinaryPrimitives.ReadUInt16LittleEndian( block[6..] ) << 32);
				for ( var i = 0; i < 16; i++ )
				{
					var x = bx * 4 + (i & 3);
					var y = by * 4 + (i >> 2);
					if ( x < width && y < height ) pixels[y * width + x] = palette[(int)((indices >> (3 * i)) & 7)];
				}
			}
		}
	}

	/// <summary>
	/// Bilinear, texel centres aligned.
	/// </summary>
	static void Upscale( byte[] source, int sourceWidth, int sourceHeight, byte[] image, int width, int height )
	{
		for ( var y = 0; y < height; y++ )
		{
			var sy = Math.Clamp( (y + 0.5f) * sourceHeight / height - 0.5f, 0, sourceHeight - 1 );
			var y0 = (int)sy;
			var y1 = Math.Min( y0 + 1, sourceHeight - 1 );
			var fy = sy - y0;

			for ( var x = 0; x < width; x++ )
			{
				var sx = Math.Clamp( (x + 0.5f) * sourceWidth / width - 0.5f, 0, sourceWidth - 1 );
				var x0 = (int)sx;
				var x1 = Math.Min( x0 + 1, sourceWidth - 1 );
				var fx = sx - x0;

				var top = source[y0 * sourceWidth + x0] * (1 - fx) + source[y0 * sourceWidth + x1] * fx;
				var bottom = source[y1 * sourceWidth + x0] * (1 - fx) + source[y1 * sourceWidth + x1] * fx;
				image[y * width + x] = (byte)Math.Clamp( MathF.Round( top * (1 - fy) + bottom * fy ), 0, 255 );
			}
		}
	}

	static void FlipRows( byte[] image, int width, int height )
	{
		var row = new byte[width];
		for ( var y = 0; y < height / 2; y++ )
		{
			var top = image.AsSpan( y * width, width );
			var bottom = image.AsSpan( (height - 1 - y) * width, width );
			top.CopyTo( row );
			bottom.CopyTo( top );
			row.CopyTo( bottom );
		}
	}
}
