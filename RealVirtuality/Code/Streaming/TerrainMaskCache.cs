namespace RealVirtuality;

/// <summary>
/// Keeps the terrain mask pages near the view in one atlas texture, reading one page at a time on a worker.
/// </summary>
internal sealed class TerrainMaskCache : IDisposable
{
	readonly TerrainMaskSource source;
	readonly TerrainMaskWindow window;
	readonly Material material;
	Texture atlas, table;
	Color32[] mapping;
	int[] slots = [];
	int stride, columns;
	int loading;
	Task<(TerrainMaskPage Page, Exception Error)> read;
	readonly HashSet<int> failed = [];

	internal TerrainMaskCache( TerrainMaskSource source, Material material )
	{
		this.source = source;
		this.material = material;
		window = new( source.Side, source.Metres, source.Cells, source.PaletteMasks );
		mapping = new Color32[source.Assets.Length];
		table = Texture.Create( mapping.Length, 1, ImageFormat.RGBA8888 ).WithData<Color32>( mapping ).WithSemiStaticUsage().Finish();
		material.Set( "g_tMaskPage", table );
	}

	internal void UpdateWindow( float east, float north )
	{
		window.Move( east, north );
		if ( read is not null )
		{
			if ( !read.IsCompleted )
				return;
			if ( read.IsCompletedSuccessfully && read.Result.Error is { } error )
			{
				failed.Add( loading );
				Log.Warning( $"Terrain mask {source.Assets[loading].Entry.Name}: {error.GetBaseException().Message}" );
			}
			else if ( read.IsCompletedSuccessfully && window.Wants( loading ) )
				Install( loading, read.Result.Page );
			read = null;
		}
		foreach ( int id in window.Nearest )
		{
			if ( mapping[id].b != 0 || failed.Contains( id ) )
				continue;
			loading = id;
			var asset = source.Assets[id];
			read = ReadOnWorker( asset );
			break;
		}
	}

	// A disposed cache drops this task. Keep errors as results so none goes unobserved.
	static async Task<(TerrainMaskPage Page, Exception Error)> ReadOnWorker( ArchiveAsset asset )
	{
		try
		{
			return (await GameTask.RunInThreadAsync( () => TerrainMaskPage.Decode( asset.Read() ) ), null);
		}
		catch ( Exception error ) when ( error is not OperationCanceledException )
		{
			return (null, error);
		}
	}

	void Install( int id, TerrainMaskPage page )
	{
		// Grow only when a view actually needs more pages or a larger authored mask.
		if ( page.Size > stride || slots.Length < window.Nearest.Length )
		{
			stride = Math.Max( stride, page.Size );
			columns = Math.Max( mapping.Length <= 4 ? 2 : 4, columns );
			while ( columns * columns < window.Nearest.Length )
				columns *= 2;
			int size = columns * stride;
			var next = Texture.Create( size, size, ImageFormat.DXT5 )
				.WithData( new byte[checked(size * size)] ).WithSemiStaticUsage().Finish();
			material.Set( "g_tMask", next );
			material.Set( "g_flMaskStride", (float)stride );
			atlas?.Dispose();
			atlas = next;
			slots = new int[columns * columns];
			Array.Fill( slots, -1 );
			Array.Clear( mapping );
		}
		int slot = Array.IndexOf( slots, -1 );
		if ( slot < 0 )
			slot = Array.FindIndex( slots, old => !window.Wants( old ) );
		int previous = slots[slot];
		if ( previous >= 0 )
			mapping[previous] = default;
		int x = slot % columns, y = slot / columns;
		atlas.Update( page.Blocks, x * stride, y * stride, page.Size, page.Size );
		slots[slot] = id;
		mapping[id] = new Color32( (byte)x, (byte)y, (byte)Math.Log2( page.Size ), 255 );
		table.Update<Color32>( mapping, 0, 0, mapping.Length, 1 );
	}

	public void Dispose()
	{
		// A detached worker owns only its archive read and byte buffer.
		atlas?.Dispose();
		table.Dispose();
	}
}
