namespace RealVirtuality;

/// <summary>
/// One animation of the shared particle atlas as a sprite. The atlas is a grid of frames,
/// and each cloudlet names the row its animation starts on and how many frames it runs for.
/// </summary>
internal sealed class ParticleSpriteLoader( ArchiveAsset atlas, int grid, int row, int frames, bool loop ) : ResourceLoader<RvGameMount>
{
	const int MaxGrid = 64;

	// Game resources aren't cached by the engine, so every load would otherwise upload the atlas again.
	readonly object sync = new();
	Texture texture;

	/// <summary>
	/// Registers the sprite a cloudlet config describes. Returns its resource path, or null without one.
	/// </summary>
	internal static string Register( RvGameMount host, MountContext context, RvConfig cloud, string sprite )
	{
		if ( cloud?.Text( "particleShape" ) is not { Length: > 0 } shape )
			return null;

		int grid = (int)cloud.Number( "particleFSNtieth", 0 );
		int row = (int)cloud.Number( "particleFSIndex", -1 );
		int frames = (int)cloud.Number( "particleFSFrameCount", 0 );
		bool loop = cloud.Number( "particleFSLoop", 1 ) != 0;
		return Register( host, context, shape, grid, row, frames, loop, sprite );
	}

	/// <param name="shape">The model whose first texture is the atlas.</param>
	internal static string Register( RvGameMount host, MountContext context, string shape, int grid, int row, int frames, bool loop, string sprite )
	{
		if ( grid is <= 0 or > MaxGrid || row < 0 || row >= grid || frames <= 0 || frames > grid * (grid - row) )
			return null;

		if ( host.Find( RvUtility.ModelPath( shape ) ) is not { } asset )
			return null;

		var model = new OdolModel( asset.Read() );
		int lod = Array.FindIndex( model.Resolutions, LodResolution.IsVisual );
		if ( lod < 0 )
			return null;

		var atlas = model.ReadLod( lod ).Sections
			.Select( section => section.Texture )
			.Where( texture => !string.IsNullOrEmpty( texture ) )
			.Select( host.Find )
			.FirstOrDefault( texture => texture is not null );

		if ( atlas is null )
			return null;

		context.Add( ResourceType.GameResource, sprite, new ParticleSpriteLoader( atlas, grid, row, frames, loop ) );
		return $"mount://{host.Ident}/{sprite}";
	}

	protected override object Load()
	{
		lock ( sync )
		{
			if ( !texture.IsValid() )
				texture = Upload();

			return texture is null ? null : Sprite.FromTexture( texture );
		}
	}

	protected override void Shutdown()
	{
		lock ( sync )
		{
			texture?.Dispose();
			texture = null;
		}
	}

	Texture Upload()
	{
		var paa = new PaaTexture( atlas.Read() );
		int tile = paa.Width / grid;
		if ( paa.Width != paa.Height || tile * grid != paa.Width || tile < 4 || paa.BlockBytes == 0 )
			return null;

		// Copy the rows the animation covers out of each block-compressed mip.
		int rows = (frames + grid - 1) / grid;
		var format = paa.BlockBytes == 16 ? ImageFormat.DXT5 : ImageFormat.DXT1_ONEBITALPHA;
		using var pixels = new MemoryStream();
		int levels = 0;

		for ( int width = 4; width <= tile; width *= 2 )
		{
			if ( !paa.HasLevel( width * grid ) )
			{
				if ( levels != 0 || width == tile )
					return null;

				continue;
			}

			var data = paa.ReadLevel( width * grid );
			int rowBytes = (width / 4) * (width / 4) * grid * paa.BlockBytes;
			pixels.Write( data, row * rowBytes, rows * rowBytes );
			levels++;
		}

		var cells = new Rect[frames];
		for ( int i = 0; i < frames; i++ )
			cells[i] = new Rect( (i % grid) / (float)grid, (i / grid) / (float)rows, 1f / grid, 1f / rows );

		return Texture.Create( tile * grid, tile * rows, format ).WithData( pixels.ToArray() ).WithMips( levels )
			.WithStaticUsage().AddSequence( cells, frames, loop ).Finish();
	}

	/// <summary>
	/// Plays an effect's sprite sheet at the cloudlet's animation speed, which may vary over the particle's life.
	/// </summary>
	internal static void Animate( ParticleEffect effect, float[] speeds, float fallback = 1 )
	{
		effect.SheetSequence = true;
		effect.SequenceTime = 0;

		if ( speeds is not { Length: > 1 } )
		{
			effect.SequenceSpeed = speeds is { Length: 1 } ? speeds[0] : fallback;
			return;
		}

		effect.SequenceSpeed = RvUtility.ParticleCurve( speeds );
	}
}
