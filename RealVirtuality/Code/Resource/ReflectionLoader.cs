using System.Buffers.Binary;

namespace RealVirtuality;

/// <summary>
/// An island's surroundings as a linear HDR cube map: what lights it from every side and what its sea reflects.
/// Taken from the island's environment panorama, or built from its sky and ground where it ships none.
/// </summary>
internal sealed class ReflectionLoader( string panorama, WorldSource source ) : ResourceLoader<RvGameMount>
{
	const int Side = 128;
	const int Mips = 8;

	/// <summary>
	/// How far either side of the horizon the sky gives way to the ground, as the sine of the angle.
	/// </summary>
	const float HorizonBlend = 0.06f;

	/// <summary>
	/// Enough terrain tiles to settle an island's overall colour.
	/// </summary>
	const int GroundSamples = 24;

	static readonly ulong Opaque = Half( 1 ) << 48;

	Texture cube;

	// Reference skylight in the baked panorama. The sea uses it to relight the
	// captured detail against the current sky without reading the cube back from the GPU.
	internal Vector3 UpperSky { get; private set; }

	protected override object Load()
	{
		// Six square faces per mip, smallest first, each texel stored as four half floats.
		int texels = RvUtility.CubeFaces * (4 * Side * Side - 1) / 3;
		var data = new byte[texels * 8];
		if ( panorama is not null )
			WritePanorama( data );
		else
			WriteSkyAndGround( data );

		// The first mip is one RGBA16F texel per face; face 4 looks up.
		const int up = 4 * 8;
		float Channel( int offset ) => (float)BitConverter.UInt16BitsToHalf( BinaryPrimitives.ReadUInt16LittleEndian( data.AsSpan( up + offset ) ) );
		UpperSky = new Vector3( Channel( 0 ), Channel( 2 ), Channel( 4 ) );
		cube = Texture.CreateCube( Side, Side, ImageFormat.RGBA16161616F ).WithMips( Mips )
			.WithData( data ).WithStaticUsage().Finish();
		return cube;
	}

	static ulong Half( float value ) => BitConverter.HalfToUInt16Bits( (Half)value );

	void WritePanorama( byte[] data )
	{
		// Only the pixels are kept, so the upload is released once read.
		using var owned = TextureLoader.Transient( Host, panorama );
		var texture = owned ?? Host.TextureFor( panorama );
		Span<float> linear = stackalloc float[256];
		for ( int i = 0; i < linear.Length; i++ )
			linear[i] = ObjectSurface.ToLinear( i / 255f );

		int offset = 0, previousMip = -1;
		Color32[] pixels = null;
		for ( int size = 1; size <= Side; size *= 2 )
		{
			// Sample the panorama mip that is about twice as wide as this face.
			int mip = Math.Clamp( (int)Math.Log2( texture.Width / (float)(size * 2) ), 0, texture.Mips - 1 );
			int w = Math.Max( 1, texture.Width >> mip ), h = Math.Max( 1, texture.Height >> mip );
			if ( mip != previousMip )
			{
				pixels = texture.GetPixels( mip );
				previousMip = mip;
			}

			for ( int face = 0; face < RvUtility.CubeFaces; face++ )
				for ( int y = 0; y < size; y++ )
					for ( int x = 0; x < size; x++ )
					{
						var ray = RvUtility.CubeDirection( face, x, y, size );
						float longitude = MathF.Atan2( ray.y, ray.x ) / MathF.Tau + 0.5f;
						float latitude = MathF.Acos( Math.Clamp( ray.Normal.z, -1, 1 ) ) / MathF.PI;
						var row = pixels.AsSpan( Math.Min( (int)(latitude * h), h - 1 ) * w, w );
						var color = SampleLongitude( row, longitude, linear );
						ulong rgba = Half( color.x ) | (Half( color.y ) << 16) | (Half( color.z ) << 32) | Opaque;
						BinaryPrimitives.WriteUInt64LittleEndian( data.AsSpan( offset ), rgba );
						offset += 8;
					}
		}
	}

	// The weather photographs have different scenery at their left and right edges.
	// Overlap their ends in linear light before wrapping the photograph around the cube.
	static Vector3 SampleLongitude( ReadOnlySpan<Color32> row, float longitude, ReadOnlySpan<float> linear )
	{
		int overlap = row.Length / 16;
		int period = row.Length - overlap;
		float x = longitude * period + overlap * 0.5f;
		x -= MathF.Floor( x / period ) * period;
		int column = Math.Min( (int)x, period - 1 );
		var pixel = row[column];
		var color = new Vector3( linear[pixel.r], linear[pixel.g], linear[pixel.b] );
		if ( column >= overlap )
			return color;

		var end = row[column + period];
		var endColor = new Vector3( linear[end.r], linear[end.g], linear[end.b] );
		float blend = x / overlap;
		return Vector3.Lerp( endColor, color, blend * blend * (3f - 2f * blend) );
	}

	/// <summary>
	/// The sky above the horizon and the island's own ground colour below it.
	/// </summary>
	void WriteSkyAndGround( byte[] data )
	{
		var (sky, skySize) = SkyLoader.Render( Host, Host.Profile.SkyDisc );
		var ground = GroundColor();
		int block = Math.Max( 1, skySize / Side );

		var level = new Vector3[RvUtility.CubeFaces * Side * Side];
		for ( int face = 0; face < RvUtility.CubeFaces; face++ )
			for ( int y = 0; y < Side; y++ )
				for ( int x = 0; x < Side; x++ )
				{
					var above = Vector3.Zero;
					for ( int by = 0; by < block; by++ )
						for ( int bx = 0; bx < block; bx++ )
						{
							int texel = ((face * skySize + y * skySize / Side + by) * skySize + x * skySize / Side + bx) * 4;
							above += new Vector3( ObjectSurface.ToLinear( sky[texel] / 255f ), ObjectSurface.ToLinear( sky[texel + 1] / 255f ),
								ObjectSurface.ToLinear( sky[texel + 2] / 255f ) );
						}

					float height = RvUtility.CubeDirection( face, x, y, Side ).Normal.z;
					float below = Math.Clamp( 0.5f - height / (2 * HorizonBlend), 0, 1 );
					level[(face * Side + y) * Side + x] = Vector3.Lerp( above / (block * block), ground, below );
				}

		// Each smaller level averages the one above it, and they are stored smallest first.
		for ( int size = Side; ; size /= 2 )
		{
			int offset = RvUtility.CubeFaces * (size * size - 1) / 3 * 8;
			foreach ( var color in level )
			{
				ulong rgba = Half( color.x ) | (Half( color.y ) << 16) | (Half( color.z ) << 32) | Opaque;
				BinaryPrimitives.WriteUInt64LittleEndian( data.AsSpan( offset ), rgba );
				offset += 8;
			}

			if ( size == 1 )
				break;
			int half = size / 2;
			var smaller = new Vector3[RvUtility.CubeFaces * half * half];
			for ( int face = 0; face < RvUtility.CubeFaces; face++ )
				for ( int y = 0; y < half; y++ )
					for ( int x = 0; x < half; x++ )
					{
						int from = (face * size + y * 2) * size + x * 2;
						smaller[(face * half + y) * half + x] = (level[from] + level[from + 1] + level[from + size] + level[from + size + 1]) / 4;
					}
			level = smaller;
		}
	}

	/// <summary>
	/// The island's overall colour as seen from the air, linear.
	/// </summary>
	Vector3 GroundColor()
	{
		var tiles = source.Read().Materials.Where( path => !string.IsNullOrEmpty( path ) ).ToArray();
		var sum = System.Numerics.Vector3.Zero;
		int count = 0;
		for ( int i = 0; i < GroundSamples && tiles.Length > 0; i++ )
		{
			var satellite = TerrainPalette.Read( Host.Read( tiles[(int)((long)i * tiles.Length / GroundSamples)] ) ).Satellite;
			if ( Host.Find( satellite ) is null )
				continue;
			sum += new PaaTexture( Host.Read( satellite ) ).CoarseMeanSrgb();
			count++;
		}

		// With nothing to measure, a neutral grass.
		if ( count == 0 )
			return new Vector3( 0.05f, 0.06f, 0.03f );
		sum /= count;
		return new Vector3( ObjectSurface.ToLinear( sum.X ), ObjectSurface.ToLinear( sum.Y ), ObjectSurface.ToLinear( sum.Z ) );
	}

	protected override void Shutdown() => cube?.Dispose();
}
