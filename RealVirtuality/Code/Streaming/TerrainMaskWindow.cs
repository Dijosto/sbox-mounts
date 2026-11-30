namespace RealVirtuality;

/// <summary>
/// Works out which mask pages are within reach of the view, nearest first.
/// WRP cells refer to material palettes, and several palettes can share one mask.
/// </summary>
internal sealed class TerrainMaskWindow( int side, float metres, ushort[] cells, int[] paletteMasks )
{
	const int Step = 32;
	const int Radius = 256; // Detail ends at 160 m; prefetch at least 96 m beyond it.
	(int, int)? last;
	readonly Dictionary<int, float> distances = [];
	public int[] Nearest { get; private set; } = [];
	public bool Wants( int id ) => distances.ContainsKey( id );

	public void Move( float east, float north )
	{
		int x = (int)MathF.Floor( east / Step ), y = (int)MathF.Floor( north / Step );
		if ( last == (x, y) )
			return;
		last = (x, y);
		float pitch = metres / side;
		float left = x * Step, bottom = y * Step;
		distances.Clear();
		int x1 = Math.Min( side - 1, (int)MathF.Floor( (left + Step + Radius) / pitch ) );
		int y1 = Math.Min( side - 1, (int)MathF.Floor( (bottom + Step + Radius) / pitch ) );
		for ( int j = Math.Max( 0, (int)MathF.Floor( (bottom - Radius) / pitch ) ); j <= y1; j++ )
			for ( int i = Math.Max( 0, (int)MathF.Floor( (left - Radius) / pitch ) ); i <= x1; i++ )
			{
				int id = paletteMasks[cells[j * side + i]] - 1;
				if ( id < 0 )
					continue;
				float dx = Math.Max( 0, Math.Max( left - (i + 1) * pitch, i * pitch - left - Step ) );
				float dy = Math.Max( 0, Math.Max( bottom - (j + 1) * pitch, j * pitch - bottom - Step ) );
				float d = dx * dx + dy * dy;
				if ( d <= Radius * Radius && (!distances.TryGetValue( id, out var old ) || d < old) )
					distances[id] = d;
			}
		Nearest = distances.OrderBy( item => item.Value ).Select( item => item.Key ).ToArray();
	}
}
