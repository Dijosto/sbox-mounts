namespace RealVirtuality;

/// <summary>
/// Reprojects an RV hemispherical colour map once for sky rendering and water reflections.
/// </summary>
internal sealed class SkyLoader( string path, bool mountains = true ) : ResourceLoader<RvGameMount>
{
	// Above the equator, ca/data/horizont.p3d maps its panorama onto one flared ring.
	// Measurements are relative to the eye after restoring the P3D model centre.
	const float HorizonBottomRadius = 7.7600f;
	const float HorizonTopRadius = 8.2776f;
	const float HorizonTopHeight = 1.03233f;
	const float HorizonTopV = 0.90037f;

	Texture cube;

	/// <summary>
	/// The painted cloud and mountain panorama that goes with a sky colour disc.
	/// </summary>
	internal static string HorizonPath( string skyDisc ) => skyDisc.Replace( "_lco.paa", "_horizont_sky.paa", StringComparison.OrdinalIgnoreCase );

	protected override object Load()
	{
		var (faces, size) = Render( Host, path, mountains );
		cube = Texture.CreateCube( size, size ).WithData( faces ).Finish();

		var material = Material.Create( Path, "shaders/sky.shader" );
		material.SetFeature( "F_TEXTURE_FORMAT2", 1 );
		material.Set( "g_tSkyTexture", cube );
		return material;
	}

	/// <summary>
	/// The sky as six sRGB cube faces, four bytes a texel. Without <paramref name="mountains"/> the painted
	/// ridge along the horizon is left out, leaving the sky and haze behind it.
	/// </summary>
	internal static (byte[] Faces, int Size) Render( RvGameMount host, string path, bool mountains = true )
	{
		// Only the pixels are kept, so the uploads are released once read.
		using var discTexture = TextureLoader.Transient( host, path );
		using var disc = (discTexture ?? host.TextureFor( path )).GetBitmap();
		var pixels = disc.GetPixels32();

		string domePath = HorizonPath( path );
		using var domeTexture = TextureLoader.Transient( host, domePath );
		using var dome = domeTexture?.GetBitmap();
		var clouds = dome?.GetPixels32();

		int size = disc.Width;
		var faces = new byte[RvUtility.CubeFaces * size * size * 4];
		int index = 0;

		for ( int face = 0; face < RvUtility.CubeFaces; face++ )
			for ( int y = 0; y < size; y++ )
				for ( int x = 0; x < size; x++ )
				{
					var dir = RvUtility.CubeDirection( face, x, y, size ).Normal;
					float horizontal = Math.Max( dir.WithZ( 0 ).Length, 0.0001f );
					float radius = MathF.Acos( Math.Clamp( dir.z, 0, 1 ) ) / MathF.PI;

					// The outer rim of the colour disc extends below the visible horizon.
					float scale = 0.91f * radius / horizontal;
					int sx = Math.Clamp( (int)((0.5f - scale * dir.y) * disc.Width), 0, disc.Width - 1 );
					int sy = Math.Clamp( (int)((0.5f - scale * dir.x) * disc.Height), 0, disc.Height - 1 );
					var color = pixels[sy * disc.Width + sx];

					float cloud = 0, mountain = 0;
					if ( clouds is not null )
					{
						float azimuth = MathF.Atan2( -dir.y, dir.x ) / (2 * MathF.PI);
						float px = (azimuth - MathF.Floor( azimuth )) * dome.Width - 0.5f;

						// The dome supplies cloud modulation in addition to the low frequency colour disc.
						var sample = SamplePanorama( clouds, dome.Width, dome.Height, px, radius * 2 );
						float slope = Math.Max( dir.z, 0 ) / horizontal;
						if ( mountains && slope < HorizonTopHeight / HorizonTopRadius )
						{
							float ringFraction = slope * HorizonBottomRadius / (HorizonTopHeight - slope * (HorizonTopRadius - HorizonBottomRadius));
							var horizon = SamplePanorama( clouds, dome.Width, dome.Height, px, 1 - ringFraction * (1 - HorizonTopV) );
							mountain = 1 - horizon.g / 255f;
						}

						cloud = Math.Clamp( (sample.r - 0.64f * sample.b) / 96f, 0, 0.65f );
					}

					// Daylight airlight blends the low sky into the coastal haze.
					float haze = 0.8f * MathF.Exp( -Math.Max( dir.z, 0 ) * 8 );

					// The distant crest fades into the brighter sky above the sea.
					float ridge = 161 + 32 * Math.Clamp( dir.z / 0.038f, 0, 1 );

					faces[index++] = Daylight( color.r, 202, cloud, haze, mountain, ridge );
					faces[index++] = Daylight( color.g, 214, cloud, haze, mountain, ridge + 1 );
					faces[index++] = Daylight( color.b, 228, cloud, haze, mountain, ridge + 3 );
					faces[index++] = 255;
				}

		return (faces, size);
	}

	protected override void Shutdown() => cube?.Dispose();

	/// <summary>
	/// A bilinear sample that wraps horizontally.
	/// </summary>
	static Color32 SamplePanorama( Color32[] pixels, int width, int height, float x, float v )
	{
		int ix = (int)MathF.Floor( x );
		float fx = x - ix;
		int left = (ix + width) % width, right = (left + 1) % width;
		float y = Math.Clamp( v * height - 0.5f, 0, height - 1 );
		int top = (int)y, bottom = Math.Min( top + 1, height - 1 );

		var a = Color32.Lerp( pixels[top * width + left], pixels[top * width + right], fx );
		var b = Color32.Lerp( pixels[bottom * width + left], pixels[bottom * width + right], fx );
		return Color32.Lerp( a, b, y - top );
	}

	static byte Daylight( byte channel, int horizon, float cloud, float haze, float mountain, float ridge )
	{
		float daylight = channel + cloud * (245 - channel);
		float sky = daylight + haze * (horizon - daylight);
		return (byte)(sky + mountain * (ridge - sky));
	}
}
