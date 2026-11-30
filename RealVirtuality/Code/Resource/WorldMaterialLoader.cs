namespace RealVirtuality;

/// <summary>
/// Builds a single terrain material. Tile borders and authored mip chains stay intact in GPU texture arrays.
/// </summary>
internal sealed class WorldMaterialLoader( WorldSource source ) : ResourceLoader<RvGameMount>
{
	/// <summary>
	/// VRAM budget in MiB for the terrain satellite texture array. Read when an island is loaded.
	/// </summary>
	[ConVar( "rv_satellite_budget_mb", Saved = true, Min = 64, Max = 1024 )]
	public static int SatelliteBudgetMb { get; set; } = 384;

	const long SatelliteNormalBudgetBytes = 64L * 1024 * 1024;
	static readonly byte[] FlatNormalBc3Inverted = [128, 128, 0, 0, 0, 0, 0, 0, 0x1F, 0xFC, 0x1F, 0xFC, 0, 0, 0, 0];
	static readonly byte[] FlatNormalBc3Direct = [255, 255, 0, 0, 0, 0, 0, 0, 0x1F, 0x84, 0x1F, 0x84, 0, 0, 0, 0];

	readonly List<Texture> textures = new();
	internal TerrainMaskSource MaskSource { get; private set; }

	protected override object Load()
	{
		var world = source.Read();
		int count = world.Materials.Length;
		var palettes = new byte[count * 3 * 4];
		var projections = new float[count * 15 * 4]; // Satellite, six colour UVs, six normal UVs and six packed normal slice indices.
		var satellitePaths = new List<string>();
		var satelliteNormalAssets = new List<ArchiveAsset>();
		var satelliteIds = new Dictionary<string, int>( StringComparer.OrdinalIgnoreCase );
		ArchiveAsset FindSatelliteNormal( TerrainPalette palette )
		{
			if ( palette.SatelliteNormal is not null && Host.Find( palette.SatelliteNormal ) is { } explicitAsset )
				return explicitAsset;
			foreach ( var candidate in TerrainPalette.DeriveSatelliteNormalPaths( palette.Satellite ) )
				if ( Host.Find( candidate ) is { } derived )
					return derived;
			return null;
		}
		var masks = new List<ArchiveAsset>();
		var maskIds = new Dictionary<string, int>( StringComparer.OrdinalIgnoreCase );
		var paletteMasks = new int[count];
		List<PaaTexture>[] normalBanks = [[], [], []];
		var normalSlices = new Dictionary<string, int>( StringComparer.OrdinalIgnoreCase );
		int NormalSlice( string path )
		{
			if ( path is null )
				return 0;
			if ( normalSlices.TryGetValue( path, out int slice ) )
				return slice;
			if ( Host.Find( path ) is { } file )
			{
				var texture = new PaaTexture( file.Read() );
				int bank = texture.Width <= 256 ? 0 : texture.Width <= 1024 ? 1 : 2;
				slice = (1 + bank * 2048 + normalBanks[bank].Count) * (texture.InvertedRedInAlpha ? -1 : 1);
				normalBanks[bank].Add( texture );
			}
			normalSlices[path] = slice;
			return slice;
		}
		var details = new List<PaaTexture>();
		var pages = new Dictionary<string, int>( StringComparer.OrdinalIgnoreCase );
		int Page( string path, List<PaaTexture> textures )
		{
			if ( pages.TryGetValue( path, out int slot ) )
				return slot;
			slot = textures.Count;
			textures.Add( new PaaTexture( Host.Read( path ) ) );
			pages.Add( path, slot );
			return slot;
		}
		for ( int i = 0; i < count; i++ )
		{
			if ( string.IsNullOrEmpty( world.Materials[i] ) )
				continue;
			var p = TerrainPalette.Read( Host.Read( world.Materials[i] ) );
			var fallback = p.Ground.First( layer => layer is not null );
			for ( int j = 0; j < p.Ground.Length; j++ )
			{
				// Filtered mask texels at cell borders can touch an unused slot.
				var layer = p.Ground[j] ?? fallback;
				palettes[(i + count * (j / 4)) * 4 + j % 4] = checked((byte)Page( layer.Color, details ));
				var uv = layer.ColorUV;
				int offset = 4 * (i + count * (1 + j));
				projections[offset] = uv.X;
				projections[offset + 1] = uv.Y;
				projections[offset + 2] = uv.Z;
				projections[offset + 3] = uv.W;
				if ( layer.Normal is null )
					continue;
				int normalOffset = 4 * (i + count * (7 + j));
				projections[normalOffset] = layer.NormalUV.X;
				projections[normalOffset + 1] = layer.NormalUV.Y;
				projections[normalOffset + 2] = layer.NormalUV.Z;
				projections[normalOffset + 3] = layer.NormalUV.W;
				projections[4 * (i + count * (13 + j / 4)) + j % 4] = NormalSlice( layer.Normal );
			}
			if ( !satelliteIds.TryGetValue( p.Satellite, out int sat ) )
			{
				sat = satellitePaths.Count;
				satelliteIds.Add( p.Satellite, sat );
				satellitePaths.Add( p.Satellite );
				satelliteNormalAssets.Add( FindSatelliteNormal( p ) );
			}
			else if ( satelliteNormalAssets[sat] is null && p.SatelliteNormal is not null )
				satelliteNormalAssets[sat] = FindSatelliteNormal( p );
			int mask = 0;
			if ( p.Ground.Count( layer => layer is not null ) > 1 && Host.Find( p.Mask ) is { } asset )
			{
				if ( !maskIds.TryGetValue( p.Mask, out mask ) )
				{
					masks.Add( asset );
					maskIds[p.Mask] = mask = masks.Count;
				}
			}
			paletteMasks[i] = mask;
			int k = (2 * count + i) * 4;
			palettes[k] = (byte)sat;
			palettes[k + 1] = checked((byte)(sat >> 8));
			palettes[k + 2] = (byte)mask;
			palettes[k + 3] = checked((byte)(mask >> 8));
			projections[i * 4] = p.ScaleU;
			projections[i * 4 + 1] = p.ScaleV;
			projections[i * 4 + 2] = p.OffsetU;
			projections[i * 4 + 3] = p.OffsetV;
		}

		// A world with no ground materials keeps the engine's default terrain material.
		if ( satellitePaths.Count == 0 || details.Count == 0 )
			return null;

		try
		{
			var mat = Material.Create( Path, "shaders/rv_terrain.shader", anonymous: false );
			var profile = source.Profile;
			if ( profile.SatelliteTint is { } tint )
				mat.Set( "g_flSatelliteTint", tint );

			// No config gives a parallax depth, so only islands whose profile was matched against the game get one.
			if ( profile.ParallaxScale is { } parallax )
				mat.Set( "g_flParallaxScale", parallax );

			var limits = profile.GroundBlendLimits ?? Host.Definitions.Worlds.GroundBlendLimits( source.WorldPath );
			if ( limits is { } blend )
				mat.Set( "g_vGroundBlendLimits", blend );

			// The islands' ground materials have no specular at all.
			if ( Host.Profile.MatteGround )
				mat.Set( "g_flGroundSpecular", 0f );

			if ( Host.Profile.ConfiguredDetailRange )
			{
				var worlds = Host.Definitions.Worlds;
				float full = worlds.Number( source.WorldPath, "fullDetailDist", 0 ), none = worlds.Number( source.WorldPath, "noDetailDist", 0 );
				if ( full > 0 && none > full )
					mat.Set( "g_vDetailRange", new Vector2( full, none ) );
			}
			var mid = source.Config( Host ).MidDetail;
			if ( mid is not null && Host.Find( mid ) is not null )
			{
				var image = Host.ImageFor( mid );
				mat.Set( "g_tMidDetail", image.Texture );
				// Auto-neutralize midDetailTexture when its authored mean differs from 0.5 grey (e.g. Tanoa).
				if ( profile.NeutralMidDetail || MathF.Abs( image.MeanSrgb.x - 0.5f ) > 0.04f )
					mat.Set( "g_flMidNeutral", Math.Max( image.MeanSrgb.x, 0.01f ) );
			}
			int satSize = 8192; // Maximum supported PAA dimension.
			// The whole satellite array stays resident. Pick a common authored mip
			// that fits the configured VRAM budget in BC1 including the smaller levels.
			long satBudgetBytes = (long)Math.Clamp( SatelliteBudgetMb, 64, 1024 ) * 1024 * 1024;
			while ( satSize > 4 && (long)satSize * satSize * satellitePaths.Count * 2 / 3 > satBudgetBytes )
				satSize /= 2;
			var satellite = satellitePaths.Select( path =>
			{
				using var input = (Host.Find( path ) ?? throw new FileNotFoundException( path )).OpenRead();
				return new PaaTexture( input, satSize );
			} ).ToList();
			satSize = Math.Min( satSize, satellite.Max( p => p.Width ) );
			mat.Set( "g_tSatellite", UploadArray( satellite, satSize, (int)Math.Log2( satSize ) - 1, ImageFormat.DXT1 ) );

			if ( satelliteNormalAssets.Any( a => a is not null ) )
			{
				int satNormalSize = 8192;
				while ( satNormalSize > 4 && (long)satNormalSize * satNormalSize * satellitePaths.Count * 4 / 3 > SatelliteNormalBudgetBytes )
					satNormalSize /= 2;
				var satelliteNormals = satelliteNormalAssets.Select( asset =>
				{
					if ( asset is null )
						return null;
					using var input = asset.OpenRead();
					return new PaaTexture( input, satNormalSize );
				} ).ToList();
				var firstNormal = satelliteNormals.First( p => p is not null );
				satNormalSize = Math.Min( satNormalSize, satelliteNormals.Where( p => p is not null ).Max( p => p.Width ) );
				bool satNormalInvertedRed = firstNormal.InvertedRedInAlpha;
				mat.Set( "g_tSatelliteNormal", UploadArray( satelliteNormals, satNormalSize, (int)Math.Log2( satNormalSize ) - 1, ImageFormat.DXT5, satNormalInvertedRed ) );
				mat.Set( "g_flHasSatelliteNormal", 1f );
				mat.Set( "g_flSatNormalInvertedRed", satNormalInvertedRed ? 1f : 0f );
				var worlds = Host.Definitions.Worlds;
				float satNormalStart = worlds.Number( source.WorldPath, "satelliteNormalBlendStart", 10f );
				float satNormalEnd = worlds.Number( source.WorldPath, "satelliteNormalBlendEnd", 100f );
				if ( satNormalEnd <= satNormalStart )
					satNormalEnd = satNormalStart + 1f;
				mat.Set( "g_vSatNormalBlend", new Vector2( satNormalStart, satNormalEnd ) );
			}
			// Keep the finest authored mip of the high-resolution surfaces even when a
			// palette also contains smaller textures. The lookup encodes bank and slice.
			int largest = details.Max( p => p.Width );
			var small = details.Where( p => p.Width < largest ).ToList();
			var large = details.Where( p => p.Width == largest ).ToList();
			var largeArray = UploadArray( large, largest, (int)Math.Log2( largest ) - 1, ImageFormat.DXT1 );
			mat.Set( "g_tGroundLarge", largeArray );
			int smallest = small.Count == 0 ? largest : small.Min( p => p.Width );
			mat.Set( "g_tGround", small.Count == 0 ? largeArray :
				UploadArray( small, smallest, (int)Math.Log2( smallest ) - 1, ImageFormat.DXT1 ) );
			for ( int bank = 0; bank < normalBanks.Length; bank++ )
			{
				var normals = normalBanks[bank];
				if ( normals.Count == 0 )
					continue;
				int normalSize = normals.Min( p => p.Width );
				mat.Set( $"g_tGroundNormal{bank}", UploadArray( normals, normalSize, (int)Math.Log2( normalSize ) - 1, ImageFormat.DXT5 ) );
			}
			MaskSource = masks.Count == 0 ? null : new TerrainMaskSource( world.Layers,
				world.Resolution * world.CellMetres, world.MaterialGrid, paletteMasks, masks.ToArray() );
			Texture Keep( Texture texture )
			{
				textures.Add( texture );
				return texture;
			}
			var groundSlices = details.Select( p =>
			{
				var mean = p.CoarseMeanSrgb();
				return new Vector4( p.Width == largest ? -1 - large.IndexOf( p ) : small.IndexOf( p ),
					ObjectSurface.ToLinear( mean.X ), ObjectSurface.ToLinear( mean.Y ), ObjectSurface.ToLinear( mean.Z ) );
			} ).ToArray();
			mat.Set( "g_tGroundSlice", Keep( Texture.Create( groundSlices.Length, 1, ImageFormat.RGBA32323232F )
				.WithData<Vector4>( groundSlices ).WithStaticUsage().Finish() ) );
			mat.Set( "g_tPalette", Keep( Texture.Create( count, 3 ).WithData( palettes ).WithStaticUsage().Finish() ) );
			mat.Set( "g_tProjection", Keep( Texture.Create( count, 15, ImageFormat.RGBA32323232F )
				.WithData<float>( projections ).WithStaticUsage().Finish() ) );
			var cells = new byte[world.MaterialGrid.Length * 4];
			for ( int i = 0; i < world.MaterialGrid.Length; i++ )
			{
				// High nibble marks road-free quadrants. The road builder clears occupied bits.
				cells[i * 4 + 3] = 0xf0;
				int palette = world.MaterialGrid[i];
				cells[i * 4] = (byte)palette;
				cells[i * 4 + 1] = (byte)(palette >> 8);
				if ( palette >= count )
					continue;
				int offset = (2 * count + palette) * 4;
				// Zero in BA identifies older cell textures. Store satellite page + 1.
				int page = 1 + (palettes[offset] | (palettes[offset + 1] << 8));
				if ( page > 0xfff )
					continue; // Resolve larger pages through the palette.
				cells[i * 4 + 2] = (byte)page;
				cells[i * 4 + 3] |= (byte)(page >> 8);
			}
			source.Roads( Host, world ).Bind( mat, textures, Host, world, cells );
			mat.Set( "g_tCells", Keep( Texture.Create( world.Layers, world.Layers ).WithData( cells ).WithStaticUsage().Finish() ) );
			mat.Set( "g_vWorldGrid", new Vector3( world.Resolution * world.CellMetres, world.CellMetres, world.Layers ) );
			return mat;
		}
		catch
		{
			Shutdown();
			throw;
		}
	}


	Texture UploadArray( IReadOnlyList<PaaTexture> slices, int width, int mipCount, ImageFormat format, bool invertedRedInAlpha = false )
	{
		int blockBytes = format == ImageFormat.DXT1 ? 8 : 16;
		int byteCount = 0;
		for ( int mip = 0; mip < mipCount; mip++ )
		{
			int blocks = Math.Max( 1, (width >> mip) / 4 );
			byteCount = checked(byteCount + blocks * blocks * blockBytes * slices.Count);
		}
		var data = new byte[byteCount];
		using var buffer = new MemoryStream( data, writable: true );
		// Flat tangent-space normal block in BC3 for missing satellite normal slices.
		var flatNormalBc3 = (invertedRedInAlpha ? FlatNormalBc3Inverted : FlatNormalBc3Direct).AsSpan();
		// s&box expects smallest mip first, with every slice of a level contiguous.
		for ( int mip = mipCount - 1; mip >= 0; mip-- )
			foreach ( var slice in slices )
			{
				int size = width >> mip;
				int blocks = Math.Max( 1, size / 4 );
				int length = blocks * blocks * blockBytes;
				if ( slice is null )
				{
					if ( blockBytes != 16 )
						throw new InvalidDataException( "Missing terrain texture slice." );
					var dst = data.AsSpan( (int)buffer.Position, length );
					for ( int offset = 0; offset < length; offset += 16 )
						flatNormalBc3.CopyTo( dst.Slice( offset, 16 ) );
					buffer.Position += length;
					continue;
				}
				if ( size > slice.Width && format == ImageFormat.DXT1 )
				{
					buffer.Write( slice.ExpandBc1Level( size ) );
					continue;
				}
				if ( size > slice.Width && format == ImageFormat.DXT5 )
				{
					buffer.Write( slice.BlockBytes == 8
						? PaaTexture.OpaqueBc3( slice.ExpandBc1Level( size ) )
						: ExpandBc3Level( slice, size ) );
					continue;
				}
				if ( slice.BlockBytes == blockBytes )
				{
					slice.ReadLevelInto( size, data.AsSpan( (int)buffer.Position, length ) );
					buffer.Position += length;
					continue;
				}
				if ( slice.BlockBytes == 16 && blockBytes == 8 )
				{
					// DayZ's ground textures carry an alpha channel the terrain doesn't use.
					buffer.Write( PaaTexture.Bc3Color( slice.ReadLevel( size ) ) );
					continue;
				}
				if ( slice.BlockBytes != 8 || blockBytes != 16 )
					throw new InvalidDataException( "Unexpected terrain texture format." );
				// Promote the RGB-only layer masks to BC3 with opaque alpha.
				buffer.Write( PaaTexture.OpaqueBc3( slice.ReadLevel( size ) ) );
			}
		if ( buffer.Position != data.Length )
			throw new InvalidDataException( "Incomplete terrain texture array." );
		var texture = Texture.CreateArray( width, width, slices.Count, format ).WithMips( mipCount )
			.WithData( data ).WithStaticUsage().Finish();
		textures.Add( texture );
		return texture;
	}

	static byte[] ExpandBc3Level( PaaTexture slice, int size )
	{
		var src = slice.ReadLevel( slice.Width );
		int srcBlocks = Math.Max( 1, slice.Width / 4 );
		int dstBlocks = Math.Max( 1, size / 4 );
		var dst = new byte[checked(dstBlocks * dstBlocks * 16)];
		int scale = size / slice.Width;
		for ( int by = 0; by < dstBlocks; by++ )
			for ( int bx = 0; bx < dstBlocks; bx++ )
			{
				int srcIdx = ((by / scale) * srcBlocks + (bx / scale)) * 16;
				int dstIdx = (by * dstBlocks + bx) * 16;
				Array.Copy( src, srcIdx, dst, dstIdx, 16 );
			}
		return dst;
	}


	protected override void Shutdown()
	{
		foreach ( var texture in textures )
			texture.Dispose();
		textures.Clear();
		MaskSource = null;
	}
}
