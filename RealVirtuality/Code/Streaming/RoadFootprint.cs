namespace RealVirtuality;

/// <summary>
/// Spatial lookup for the surfaces nothing grows through, in WRP east/north metres: the projected road
/// triangles, and the Roadway floors of placed objects. A floor's vertices also carry its height above
/// the terrain, and it only covers the ground where that is small enough for clutter to poke through.
/// </summary>
internal sealed class RoadFootprint
{
	const int BucketMetres = 32;

	/// <summary>
	/// The range of floor heights above the terrain that clear clutter. The games keep grass off a Roadway
	/// lying on the ground (a clutter cutter is nothing else), but not off a bridge or an upper floor.
	/// The limits aren't in any config: they are fitted to keep grass out of ground floors and from under porches.
	/// </summary>
	const float LowestFloorMetres = -0.5f, HighestFloorMetres = 1.5f;

	readonly Dictionary<(int East, int North), List<int>> buckets = [];
	readonly Vector3[] vertices;

	public RoadFootprint( Vector2[] roads, Vector3[] floors )
	{
		roads ??= [];
		floors ??= [];
		vertices = new Vector3[roads.Length - roads.Length % 3 + floors.Length - floors.Length % 3];
		int count = 0;
		for ( int i = 0; i + 2 < roads.Length; i += 3 )
		{
			vertices[count++] = new Vector3( roads[i].x, roads[i].y, 0 );
			vertices[count++] = new Vector3( roads[i + 1].x, roads[i + 1].y, 0 );
			vertices[count++] = new Vector3( roads[i + 2].x, roads[i + 2].y, 0 );
		}
		for ( int i = 0; i + 2 < floors.Length; i += 3 )
		{
			vertices[count++] = floors[i];
			vertices[count++] = floors[i + 1];
			vertices[count++] = floors[i + 2];
		}

		for ( int i = 0; i + 2 < vertices.Length; i += 3 )
		{
			var a = Flat( vertices[i] );
			var b = Flat( vertices[i + 1] );
			var c = Flat( vertices[i + 2] );
			if ( Math.Abs( Cross( b - a, c - a ) ) < 0.00001f )
				continue;
			int west = Bucket( Math.Min( a.x, Math.Min( b.x, c.x ) ) );
			int south = Bucket( Math.Min( a.y, Math.Min( b.y, c.y ) ) );
			int east = Bucket( Math.Max( a.x, Math.Max( b.x, c.x ) ) );
			int north = Bucket( Math.Max( a.y, Math.Max( b.y, c.y ) ) );
			for ( int y = south; y <= north; y++ )
				for ( int x = west; x <= east; x++ )
				{
					if ( !buckets.TryGetValue( (x, y), out var list ) )
						buckets[(x, y)] = list = [];
					list.Add( i );
				}
		}
	}

	/// <summary>
	/// Whether a floor that clears clutter can lie over the ground between these heights above the terrain.
	/// </summary>
	public static bool MayClear( float lowest, float highest ) => highest >= LowestFloorMetres && lowest <= HighestFloorMetres;

	public bool Contains( float east, float north )
	{
		if ( !buckets.TryGetValue( (Bucket( east ), Bucket( north )), out var list ) )
			return false;
		var p = new Vector2( east, north );
		foreach ( var i in list )
		{
			var a = vertices[i];
			var b = vertices[i + 1];
			var c = vertices[i + 2];
			float ab = Cross( Flat( b ) - Flat( a ), p - Flat( a ) ), bc = Cross( Flat( c ) - Flat( b ), p - Flat( b ) ), ca = Cross( Flat( a ) - Flat( c ), p - Flat( c ) );
			if ( !((ab >= 0 && bc >= 0 && ca >= 0) || (ab <= 0 && bc <= 0 && ca <= 0)) )
				continue;

			// Each sub-triangle's area weighs the opposite vertex.
			float area = ab + bc + ca;
			float height = area == 0 ? a.z : (bc * a.z + ca * b.z + ab * c.z) / area;
			if ( height >= LowestFloorMetres && height <= HighestFloorMetres )
				return true;
		}
		return false;
	}

	static Vector2 Flat( Vector3 v ) => new( v.x, v.y );
	static int Bucket( float metres ) => (int)MathF.Floor( metres / BucketMetres );
	static float Cross( Vector2 u, Vector2 v ) => u.x * v.y - u.y * v.x;
}
