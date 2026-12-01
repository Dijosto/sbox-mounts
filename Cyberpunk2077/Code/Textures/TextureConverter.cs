using Cyberpunk2077.Red;
using System.Collections.Concurrent;

namespace Cyberpunk2077;

/// <summary>
/// Converts cooked textures (<c>CBitmapTexture</c> .xbm, <c>CTextureArray</c> .texarray) to engine textures.
/// The cooked PC render blob already holds GPU-ready data, so pixels are uploaded as stored, from a reduced top mip.
/// </summary>
/// <remarks>
/// <para>
/// Work is split in two: decoding (archive read, decompression, parsing, repacking) is thread-safe and can run ahead
/// in <see cref="Prefetch"/>; <see cref="Load"/> only creates the engine texture, on the main thread.
/// </para>
/// <para>
/// Fields read (RTTI names; RED4 omits fields equal to their default, defaults as observed across the game's textures):
/// <c>setup</c> (STextureGroupSetup): <c>compression</c> = TCM_None, <c>rawFormat</c> = TRF_TrueColor, <c>isGamma</c> = false.
/// <c>renderTextureResource.renderResourceBlobPC</c> (rendRenderTextureBlobPC, falling back to the legacy <c>renderResourceBlob</c>):
/// <c>header.sizeInfo</c> width/height = 0, depth = 1 (0 is stored too and means 1);
/// <c>header.textureInfo</c> type = TEXTYPE_2D, sliceCount = 1, sliceSize = 0, mipCount = mip list length;
/// <c>header.mipMapInfo[].placement</c> offset = 0, size = 0; <c>header.formatOverride</c> (never set in the shipped game);
/// <c>textureData</c>, the pixel buffer.
/// </para>
/// <para>
/// The blob's size, not the resource's <c>width</c>/<c>height</c>, is the real size: cooking drops the top mips per
/// <c>platformMipBiasPC</c>. Data is laid out slice by slice, each slice holding its mips back to back at
/// <c>placement.offset</c> (relative to the slice). Mips are tightly packed; <c>layout.rowPitch</c>/<c>slicePitch</c>
/// are unreliable (missing or garbage in some files) and ignored. Every placement size is checked against the size
/// the format implies, so a mismatched header fails instead of uploading garbage.
/// </para>
/// <para>
/// sRGB: data is uploaded raw and never hardware-decoded by format choice. Block-compressed and float formats have no
/// sRGB variant in <see cref="ImageFormat"/>, so uncompressed 8-bit colour is uploaded as RGBA8888_LINEAR too, keeping
/// one rule for every format: a shader sampling with <c>SrgbRead( false )</c> must linearize exactly when
/// <see cref="NeedsShaderSrgbDecode"/> (the texture's <c>isGamma</c>) is true.
/// </para>
/// <para>
/// Normal maps (TCM_Normalmap) are uploaded as stored: BC5 holding X and Y only, linear, without any channel
/// transform. Reconstructing Z and the green convention are left to the material shader.
/// </para>
/// </remarks>
internal static class TextureConverter
{
	static readonly ConcurrentDictionary<ulong, bool> _srgb = new();

	/// <summary>
	/// Whether a shader sampling this texture with <c>SrgbRead( false )</c> must convert it from sRGB to linear.
	/// Reads only the resource's first segment (header and objects, not pixels) and caches the answer per hash.
	/// Textures embedded in a mesh (proxies' baked maps) are read from the mesh, which must have been opened first.
	/// False for missing or unreadable textures.
	/// </summary>
	internal static bool NeedsShaderSrgbDecode( GameMount mount, RedResourceRef texture )
	{
		if ( texture is null || texture.IsEmpty || mount.Archives is not { } archives ) return false;

		if ( !archives.Contains( texture.Hash ) )
			return mount.OpenResource( texture )?.Object( "setup" )?.Bool( "isGamma" ) ?? false;

		return _srgb.GetOrAdd( texture.Hash, _ =>
		{
			try
			{
				// Buffers live in later segments; the root object is all that's read here
				return Cr2wFile.Read( archives.ReadSegment( texture.Hash, 0 ) ).Root?.Object( "setup" )?.Bool( "isGamma" ) ?? false;
			}
			catch ( Exception e )
			{
				Log.Warning( e, $"Couldn't read the setup of {texture}" );
				return false;
			}
		} );
	}

	/// <summary>
	/// How the game stores a format: blocks of <see cref="BlockSize"/>² texels of <see cref="BlockBytes"/> each,
	/// and what it's uploaded as. <see cref="ExpandRg"/>: two 8-bit channels, widened to RGBA8 (no RG8 engine format).
	/// </summary>
	readonly record struct SourceFormat( ImageFormat Format, int BlockSize, int BlockBytes, bool ExpandRg = false )
	{
		public int UploadBytes( int width, int height, int depth ) => ExpandRg ? checked(width * height * depth * 4) : StoredBytes( width, height, depth );

		public int StoredBytes( int width, int height, int depth ) =>
			checked((width + BlockSize - 1) / BlockSize * ((height + BlockSize - 1) / BlockSize) * depth * BlockBytes);
	}

	/// <summary>
	/// A decoded texture: the engine format, size and mip count, and its data in the engine's layout.
	/// </summary>
	sealed record Decoded( string Type, ImageFormat Format, int Width, int Height, int Depth, int Slices, int MipCount, byte[] Data );

	static readonly ConcurrentDictionary<(GameMount Mount, ulong Hash), Decoded> Prefetched = new();

	/// <summary>
	/// Main thread. Uses the prefetched decode when there is one, so only the engine upload happens here.
	/// </summary>
	public static Texture Load( GameMount mount, RedResourceRef resource )
	{
		var texture = Prefetched.TryRemove( (mount, resource.Hash), out var prefetched ) ? prefetched : Decode( mount, resource );
		var name = resource.ToString();

		return texture.Type switch
		{
			"TEXTYPE_ARRAY" => Texture.CreateArray( texture.Width, texture.Height, texture.Slices, texture.Format )
				.WithName( name ).WithMips( texture.MipCount ).WithStaticUsage().WithData( texture.Data ).Finish(),
			"TEXTYPE_3D" => Texture.CreateVolume( texture.Width, texture.Height, texture.Depth, texture.Format )
				.WithName( name ).WithMips( texture.MipCount ).WithStaticUsage().WithData( texture.Data ).Finish(),
			_ => Texture.Create( texture.Width, texture.Height, texture.Format )
				.WithName( name ).WithMips( texture.MipCount ).WithStaticUsage().WithData( texture.Data ).Finish(),
		};
	}

	/// <summary>
	/// Thread-safe. Reads, decompresses and repacks a texture ahead of the main-thread <see cref="Load"/> through
	/// <see cref="GameMount.GetTexture(RedResourceRef)"/>. Only prefetch textures that will be loaded; failures are
	/// left for that load to report.
	/// </summary>
	public static void Prefetch( GameMount mount, RedResourceRef resource )
	{
		if ( resource is null || resource.IsEmpty || mount.HasTexture( resource ) || Prefetched.ContainsKey( (mount, resource.Hash) ) ) return;

		try
		{
			Prefetched.TryAdd( (mount, resource.Hash), Decode( mount, resource ) );
		}
		catch ( Exception )
		{
			// Load decodes again and logs the failure through the mount's cache.
		}
	}

	/// <summary>
	/// Drop one prefetched texture that won't be loaded after all.
	/// </summary>
	public static void DiscardPrefetched( GameMount mount, RedResourceRef resource )
	{
		if ( resource is not null ) Prefetched.TryRemove( (mount, resource.Hash), out _ );
	}

	/// <summary>
	/// Drop prefetched textures that were never loaded. Call when the mount shuts down.
	/// </summary>
	public static void ClearPrefetched( GameMount mount )
	{
		foreach ( var key in Prefetched.Keys.Where( k => k.Mount == mount ) )
			Prefetched.TryRemove( key, out _ );
	}

	static Decoded Decode( GameMount mount, RedResourceRef resource )
	{
		var root = mount.OpenResource( resource ) ?? throw new FileNotFoundException( $"Texture {resource} not found" );

		if ( root.Type is not ("CBitmapTexture" or "CTextureArray" or "CCubeTexture") )
			throw new InvalidDataException( $"{resource} is a {root.Type}, not a texture" );

		var setup = root.Object( "setup" );
		_srgb.TryAdd( resource.Hash, setup?.Bool( "isGamma" ) ?? false );

		var blob = root.Object( "renderTextureResource" )?.Object( "renderResourceBlobPC" ) ?? root.Object( "renderResourceBlob" );
		if ( blob?.Type != "rendRenderTextureBlobPC" )
			throw new InvalidDataException( $"{resource} has no PC render blob ({blob?.Type ?? "none"})" );

		var header = blob.Object( "header" ) ?? throw new InvalidDataException( $"{resource} render blob has no header" );
		if ( header.String( "formatOverride" ) is { } formatOverride )
			throw new NotSupportedException( $"{resource} overrides its format with {formatOverride}" );

		var format = GetFormat( setup );
		var sizeInfo = header.Object( "sizeInfo" );
		var textureInfo = header.Object( "textureInfo" );

		var width = Int( sizeInfo, "width" );
		var height = Int( sizeInfo, "height" );
		var depth = Math.Max( 1, Int( sizeInfo, "depth", 1 ) );
		var type = textureInfo?.String( "type" ) ?? "TEXTYPE_2D";
		var slices = Int( textureInfo, "sliceCount", 1 );
		var sliceSize = Int( textureInfo, "sliceSize" );

		var placements = header.Array( "mipMapInfo" ).Select( info => (info as RedObject)?.Object( "placement" ) ).ToArray();
		var mipCount = placements.Length;

		if ( width <= 0 || height <= 0 || mipCount == 0 || slices <= 0 )
			throw new InvalidDataException( $"{resource} has an empty render blob ({width}x{height}, {mipCount} mips, {slices} slices)" );
		if ( Int( textureInfo, "mipCount", mipCount ) != mipCount )
			throw new InvalidDataException( $"{resource} lists {mipCount} mips but declares {Int( textureInfo, "mipCount" )}" );

		switch ( type )
		{
			case "TEXTYPE_2D" when slices == 1:
			case "TEXTYPE_ARRAY":
				depth = 1;
				break;
			case "TEXTYPE_3D" when slices == 1:
				break;
			case "TEXTYPE_CUBE":
				// Faces are stored in the game's own cube convention; remapping them to s&box's axes isn't verified
				throw new NotSupportedException( $"{resource} is a cube texture" );
			default:
				throw new InvalidDataException( $"{resource} is {type} with {slices} slices" );
		}

		if ( slices > 1 && sliceSize <= 0 )
			throw new InvalidDataException( $"{resource} has {slices} slices of no size" );

		// Upload from a smaller mip: the top one is dropped, and later ones skipped until it fits, so the city's
		// thousands of textures fit in video memory and stream faster
		var skip = type == "TEXTYPE_3D" ? 0 : MipsToSkip( width, height, mipCount );
		width = MipSize( width, skip );
		height = MipSize( height, skip );
		placements = placements[skip..];
		mipCount -= skip;

		var source = blob.Buffer( "textureData" )?.Data ?? throw new InvalidDataException( $"{resource} has no texture data" );
		var data = Repack( resource, source, format, placements, width, height, depth, slices, sliceSize );

		return new Decoded( type, format.Format, width, height, depth, slices, mipCount, data );
	}

	/// <summary>
	/// Textures larger than this are uploaded at half resolution or less.
	/// </summary>
	const int HalveAbove = 256;

	/// <summary>
	/// The largest width or height uploaded.
	/// </summary>
	const int MaxSize = 1024;

	static int MipsToSkip( int width, int height, int mipCount )
	{
		var skip = 0;
		var size = Math.Max( width, height );

		if ( size > HalveAbove ) skip++;
		while ( size >> skip > MaxSize ) skip++;

		return Math.Min( skip, mipCount - 1 );
	}

	/// <summary>
	/// Reorder the game's slice-major data (each slice: largest mip first) into the engine's layout: smallest mip
	/// first, each mip holding all its slices.
	/// </summary>
	static byte[] Repack( RedResourceRef resource, byte[] source, SourceFormat format, RedObject[] placements, int width, int height, int depth, int slices, int sliceSize )
	{
		var total = 0;
		for ( var mip = 0; mip < placements.Length; mip++ )
			total = checked(total + format.UploadBytes( MipSize( width, mip ), MipSize( height, mip ), MipSize( depth, mip ) ) * slices);

		var data = new byte[total];
		var output = 0;

		for ( var mip = placements.Length - 1; mip >= 0; mip-- )
		{
			int mipWidth = MipSize( width, mip ), mipHeight = MipSize( height, mip ), mipDepth = MipSize( depth, mip );
			var stored = format.StoredBytes( mipWidth, mipHeight, mipDepth );
			var upload = format.UploadBytes( mipWidth, mipHeight, mipDepth );
			var offset = Int( placements[mip], "offset" );
			var size = Int( placements[mip], "size" );

			if ( size != stored )
				throw new InvalidDataException( $"{resource} mip {mip} is {size} bytes, expected {stored} for {mipWidth}x{mipHeight}x{mipDepth} {format.Format}" );

			for ( var slice = 0; slice < slices; slice++ )
			{
				var start = (long)slice * sliceSize + offset;
				if ( offset < 0 || start + size > source.Length )
					throw new InvalidDataException( $"{resource} mip {mip} slice {slice} lies outside its {source.Length} byte buffer" );

				var from = source.AsSpan( (int)start, size );
				var to = data.AsSpan( output, upload );

				if ( format.ExpandRg )
					ExpandRg( from, to );
				else
					from.CopyTo( to );

				output += upload;
			}
		}

		return data;
	}

	static void ExpandRg( ReadOnlySpan<byte> rg, Span<byte> rgba )
	{
		for ( int i = 0, j = 0; i < rg.Length; i += 2, j += 4 )
		{
			rgba[j] = rg[i];
			rgba[j + 1] = rg[i + 1];
			rgba[j + 2] = 0;
			rgba[j + 3] = 255;
		}
	}

	/// <summary>
	/// The stored format follows from <c>compression</c>; <c>rawFormat</c> (the source's precision) only matters
	/// when uncompressed. Mappings were confirmed against the mip sizes of the shipped textures, except TRF_HDRFloatGrayscale
	/// and TRF_R32UI, which are never stored uncompressed (a wrong guess fails the size check).
	/// </summary>
	static SourceFormat GetFormat( RedObject setup )
	{
		var compression = setup?.String( "compression" ) ?? "TCM_None";
		var rawFormat = setup?.String( "rawFormat" ) ?? "TRF_TrueColor";

		return compression switch
		{
			"TCM_None" => rawFormat switch
			{
				"TRF_TrueColor" => new( ImageFormat.RGBA8888_LINEAR, 1, 4 ),
				"TRF_DeepColor" => new( ImageFormat.RGBA16161616, 1, 8 ),
				"TRF_Grayscale" => new( ImageFormat.I8, 1, 1 ),
				"TRF_R8G8" => new( ImageFormat.RGBA8888_LINEAR, 1, 2, ExpandRg: true ),
				"TRF_HDRHalf" => new( ImageFormat.RGBA16161616F, 1, 8 ),
				"TRF_HDRFloat" => new( ImageFormat.RGBA32323232F, 1, 16 ),
				"TRF_HDRFloatGrayscale" => new( ImageFormat.R32F, 1, 4 ),
				"TRF_R32UI" => new( ImageFormat.R32_UINT, 1, 4 ),
				_ => throw new NotSupportedException( $"Uncompressed texture format {rawFormat}" ),
			},
			// "No alpha" is the game's name for BC1, which still carries one-bit punch-through alpha: distant tree and
			// bush billboards are cut out by it. The engine's DXT1 drops it (alpha reads 1), its one-bit variant keeps it.
			"TCM_DXTNoAlpha" => new( ImageFormat.DXT1_ONEBITALPHA, 4, 8 ),
			"TCM_Normals_DEPRECATED" => new( ImageFormat.DXT1, 4, 8 ),
			"TCM_DXTAlpha" or "TCM_DXTAlphaLinear" or "TCM_NormalsHigh_DEPRECATED" => new( ImageFormat.DXT5, 4, 16 ),
			"TCM_QualityR" => new( ImageFormat.ATI1N, 4, 8 ),
			"TCM_QualityRG" or "TCM_Normalmap" => new( ImageFormat.ATI2N, 4, 16 ),
			"TCM_QualityColor" => new( ImageFormat.BC7, 4, 16 ),
			"TCM_HalfHDR_Unsigned" => new( ImageFormat.BC6H, 4, 16 ),
			_ => throw new NotSupportedException( $"Texture compression {compression}" ),
		};
	}

	static int MipSize( int size, int mip ) => Math.Max( 1, size >> mip );

	static int Int( RedObject obj, string name, int fallback = 0 ) => obj is null ? fallback : checked((int)obj.Integer( name, fallback ));
}
