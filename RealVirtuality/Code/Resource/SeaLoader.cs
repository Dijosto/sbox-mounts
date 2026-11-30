namespace RealVirtuality;

/// <summary>
/// The game's shared sea material on rv_sea.shader, with the game's ripple normal map and optional shore foam texture.
/// </summary>
internal sealed class SeaLoader( string normalPath ) : ResourceLoader<RvGameMount>
{
	const int MaxSize = 1024;

	Texture normal;
	Texture shoreFoam;

	protected override object Load()
	{
		var material = Material.Create( Path, "shaders/rv_sea.shader" );

		// Defaults for Arma 2 / DayZ islands that do not define Arma 3's WaterExPars.
		material.Set( "g_flDetailScale", 1400f );
		material.Set( "g_flDetailStrength", 1.1f );
		material.Set( "g_vScatterColor", new Vector3( 0.055f, 0.080f, 0.072f ) );
		material.Set( "g_flScatterDensity", 0.14f );
		material.Set( "g_vExtinction", new Vector3( 0.24f, 0.09f, 0.08f ) );
		material.Set( "g_vRefraction", new Vector2( 0.025f, 0.10f ) );
		material.Set( "g_flRefractionMaxDist", 4.5f );
		material.Set( "g_flRoughness", 0.24f );
		material.Set( "g_flReflectionStrength", 0.80f );
		material.Set( "g_vUnderwaterColor", new Vector3( 0.045f, 0.062f, 0.056f ) );

		if ( Host.Profile.ShoreFoam is { } foamPath && Host.Find( foamPath ) is not null )
		{
			material.Set( "g_tShoreFoam", Host.TextureFor( foamPath ) );
			material.Set( "g_flShoreFoamStrength", 1.0f );
		}
		else
		{
			shoreFoam = CreateProceduralShoreFoam();
			material.Set( "g_tShoreFoam", shoreFoam );
			material.Set( "g_flShoreFoamStrength", 1.0f );
		}

		var paa = new PaaTexture( Host.Read( normalPath ) );
		int width = Math.Min( paa.Width, MaxSize );

		// The conversion below rewrites square BC3 blocks. Anything else keeps the shader's default flat normal.
		if ( paa.BlockBytes != 16 || paa.Width != paa.Height || !paa.HasLevel( width ) )
		{
			Log.Warning( $"Sea normal {normalPath} is not a square BC3 texture with a {width}px level." );
			return material;
		}

		// The longest unbroken chain of mips below the top level.
		int smallest = width;
		while ( smallest > 4 && paa.HasLevel( smallest / 2 ) )
			smallest /= 2;

		using var buffer = new MemoryStream();
		int mips = 0;
		for ( int size = smallest; size <= width; size *= 2 )
		{
			var level = paa.ReadLevel( size );
			for ( int offset = 0; offset < level.Length; offset += 16 )
				ConvertBlock( level.AsSpan( offset, 16 ), paa.InvertedRedInAlpha );

			buffer.Write( level );
			mips++;
		}

		normal = Texture.Create( width, width, ImageFormat.ATI2N ).WithData( buffer.ToArray() ).WithMips( mips ).WithStaticUsage().Finish();
		material.Set( "g_tDetailNormal", normal );
		return material;
	}

	protected override void Shutdown()
	{
		normal?.Dispose();
		shoreFoam?.Dispose();
	}

	/// <summary>
	/// Seamless 256x256 lacy foam texture for titles that do not ship Arma 3's edgefoam_dxt1.paa.
	/// </summary>
	static Texture CreateProceduralShoreFoam()
	{
		const int Size = 256;
		var pixels = new byte[Size * Size * 4];

		for ( int y = 0; y < Size; y++ )
		{
			float v = y / (float)Size;
			for ( int x = 0; x < Size; x++ )
			{
				float u = x / (float)Size;
				float n1 = PeriodicNoise( u, v, 8, 17 );
				float n2 = PeriodicNoise( u, v, 16, 53 );
				float n3 = PeriodicNoise( u, v, 32, 97 );
				float ridge1 = 1f - MathF.Abs( n1 * 2f - 1f );
				float ridge2 = 1f - MathF.Abs( n2 * 2f - 1f );
				float foam = Math.Clamp( MathF.Pow( ridge1 * 0.60f + ridge2 * 0.40f, 2.2f ) * 1.45f + n3 * 0.28f - 0.12f, 0f, 1f );
				byte val = (byte)MathF.Round( foam * 255f );

				int idx = (y * Size + x) * 4;
				pixels[idx] = val;
				pixels[idx + 1] = val;
				pixels[idx + 2] = val;
				pixels[idx + 3] = 255;
			}
		}

		return Texture.Create( Size, Size, ImageFormat.RGBA8888 )
			.WithData( pixels )
			.WithStaticUsage()
			.Finish();
	}

	static float PeriodicNoise( float u, float v, int period, int seed )
	{
		float x = u * period;
		float y = v * period;
		int x0 = ((int)MathF.Floor( x ) % period + period) % period;
		int y0 = ((int)MathF.Floor( y ) % period + period) % period;
		int x1 = (x0 + 1) % period;
		int y1 = (y0 + 1) % period;

		float tx = x - MathF.Floor( x );
		float ty = y - MathF.Floor( y );
		tx = tx * tx * (3f - 2f * tx);
		ty = ty * ty * (3f - 2f * ty);

		float c00 = Hash01( x0, y0, seed );
		float c10 = Hash01( x1, y0, seed );
		float c01 = Hash01( x0, y1, seed );
		float c11 = Hash01( x1, y1, seed );

		return MathX.Lerp( MathX.Lerp( c00, c10, tx ), MathX.Lerp( c01, c11, tx ), ty );
	}

	static float Hash01( int x, int y, int seed )
	{
		uint h = (uint)(x * 374761393 + y * 668265263 + seed * 1442695041);
		h = (h ^ (h >> 13)) * 1274126177u;
		return ((h ^ (h >> 16)) & 0x00FFFFFFu) / 16777215f;
	}

	/// <summary>
	/// The water shader reads RG. A BC3 alpha block already has the encoding of a BC5 channel,
	/// so only the green channel of the colour block needs re-encoding into the second half.
	/// </summary>
	static void ConvertBlock( Span<byte> block, bool invertAlpha )
	{
		if ( invertAlpha )
			InvertAlphaBlock( block[..8] );

		var color = block[8..];
		int y0 = (BitConverter.ToUInt16( color ) >> 5) & 63;
		int y1 = (BitConverter.ToUInt16( color[2..] ) >> 5) & 63;
		uint selectors = BitConverter.ToUInt32( color[4..] );

		color[0] = (byte)(Math.Max( y0, y1 ) * 255 / 63);
		color[1] = (byte)(Math.Min( y0, y1 ) * 255 / 63);

		ulong packed = 0;
		for ( int i = 0; i < 16; i++ )
		{
			int index = (int)((selectors >> (i * 2)) & 3);
			int bc4 = index switch { 0 => 0, 1 => 1, 2 => 3, _ => 6 };
			if ( y0 < y1 )
				bc4 = index switch { 0 => 1, 1 => 0, 2 => 6, _ => 3 };
			if ( y0 == y1 )
				bc4 = 0;

			packed |= (ulong)bc4 << (i * 3);
		}

		for ( int i = 0; i < 6; i++ )
			color[2 + i] = (byte)(packed >> (i * 8));
	}

	static void InvertAlphaBlock( Span<byte> block )
	{
		int a = block[0], b = block[1];

		// Swap the complemented endpoints to retain the original interpolation mode.
		ReadOnlySpan<byte> remap = a > b ? [1, 0, 7, 6, 5, 4, 3, 2] : [1, 0, 5, 4, 3, 2, 7, 6];
		ulong selectors = BitConverter.ToUInt64( block ) >> 16;
		ulong inverted = 0;
		for ( int pixel = 0; pixel < 16; pixel++, selectors >>= 3 )
			inverted |= (ulong)remap[(int)(selectors & 7)] << (3 * pixel);

		block[0] = (byte)(255 - b);
		block[1] = (byte)(255 - a);
		for ( int i = 0; i < 6; i++ )
			block[2 + i] = (byte)(inverted >> (8 * i));
	}
}

/// <summary>
/// An island's own sea material on rv_sea.shader, configured from its WaterExPars when present
/// (Arma 3) or inheriting the game's shared sea material (Arma 2 / DayZ).
/// </summary>
internal sealed class WorldSeaLoader( WorldSource source ) : ResourceLoader<RvGameMount>
{
	const float RippleStrength = 1.4f;

	protected override object Load()
	{
		var shared = Material.Load( $"mount://{Host.Ident}/environment/sea.vmat" );
		if ( Host.Definitions.Worlds.Sea( source.WorldPath ) is not { } config )
			return shared.CreateCopy( Path );

		var sea = Material.Create( Path, "shaders/rv_sea.shader" );
		if ( shared.GetTexture( "g_tDetailNormal" ) is { } detail )
			sea.Set( "g_tDetailNormal", detail );
		if ( shared.GetTexture( "g_tShoreFoam" ) is { } foam )
		{
			sea.Set( "g_tShoreFoam", foam );
			sea.Set( "g_flShoreFoamStrength", 1.0f );
		}

		sea.Set( "g_flDetailScale", config.DetailScale * RvUtility.Inches );
		sea.Set( "g_flDetailStrength", RippleStrength );

		sea.Set( "g_vScatterColor", config.FogColor );
		sea.Set( "g_flScatterDensity", config.FogDensity );
		sea.Set( "g_vExtinction", config.Extinction );
		sea.Set( "g_vRefraction", config.Refraction );
		sea.Set( "g_flRefractionMaxDist", config.RefractionMaxDist );
		// A Phong exponent as GGX roughness: alpha = sqrt( 2 / (n + 2) ), roughness = sqrt( alpha ).
		sea.Set( "g_flRoughness", MathF.Pow( 2f / (config.SpecularPower + 2f), 0.25f ) );
		sea.Set( "g_flReflectionStrength", config.ReflectionStrength );
		sea.Set( "g_vUnderwaterColor", config.UnderwaterColor );
		return sea;
	}
}
