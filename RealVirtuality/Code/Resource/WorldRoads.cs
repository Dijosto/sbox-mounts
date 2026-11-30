using V2 = System.Numerics.Vector2;

namespace RealVirtuality;

/// <summary>
/// Project authored road triangles in terrain space. The terrain samples the original UVs even as its clipmap changes LOD.
/// </summary>
internal sealed class WorldRoads
{
	const int TableWidth = 1024;
	const int TextureSize = 512;
	readonly record struct Triangle( V2 A, V2 B, V2 C, V2 UvA, V2 UvB, V2 UvC, int Texture );

	readonly List<Triangle> triangles = [];
	readonly string[] orderedPaths;

	const int SpecularSize = 512;

	/// <summary>
	/// The shine of each road texture, from its material: specular power and strength, and the map that
	/// scales both per pixel. Null when the game's roads use the defaults.
	/// </summary>
	readonly (float Power, float Strength, string Map)[] finishes;

	public WorldRoads( RvGameMount host, RvWorld world, WorldPlacements placements, string roadShape )
	{
		var paths = new Dictionary<string, int>( StringComparer.OrdinalIgnoreCase );
		var materials = host.Profile.MatteGround ? new Dictionary<string, OdolModel.ModelMaterial>( StringComparer.OrdinalIgnoreCase ) : null;
		ReadTriangles( host, world, placements, roadShape, paths, materials, triangles.Add );
		orderedPaths = paths.OrderBy( p => p.Value ).Select( p => p.Key ).ToArray();
		finishes = materials is null ? null : orderedPaths.Select( path => Finish( host, materials.GetValueOrDefault( path ) ) ).ToArray();
	}

	static (float Power, float Strength, string Map) Finish( RvGameMount host, OdolModel.ModelMaterial material )
	{
		if ( material?.SpecularTint is not { } tint )
			return default;

		string map = material.Layers.Length > 5 && host.Find( material.Layers[5].Path ) is not null ? material.Layers[5].Path : null;
		return (material.SpecularPower, Math.Max( tint.X, Math.Max( tint.Y, tint.Z ) ), map);
	}

	/// <summary>
	/// One slice per road texture of its specular map: green scales the material's specular strength
	/// and blue its power. A road without a usable map gets a flat slice that leaves both as they are.
	/// </summary>
	Texture SpecularMaps( RvGameMount host )
	{
		int sliceBytes = 0;
		for ( int size = 4; size <= SpecularSize; size *= 2 )
			sliceBytes += size * size / 2;

		var maps = finishes.Select( finish =>
		{
			if ( finish.Map is null )
				return null;

			var page = new PaaTexture( host.Read( finish.Map ) );
			bool usable = page.BlockBytes == 8 && page.Width == page.Height;
			for ( int size = 4; usable && size <= SpecularSize; size *= 2 )
				usable = page.HasLevel( size );

			return usable ? page : null;
		} ).ToArray();

		var blocks = new byte[sliceBytes * maps.Length];
		int cursor = 0;

		// Smallest level first, with every slice of a level together.
		for ( int size = 4; size <= SpecularSize; size *= 2 )
		{
			int bytes = size * size / 2;
			foreach ( var page in maps )
			{
				var level = blocks.AsSpan( cursor, bytes );
				if ( page is not null )
					page.ReadLevelInto( size, level );
				else
				{
					// Solid white BC1 blocks: both endpoints 0xffff, every texel the first.
					for ( int block = 0; block < bytes; block += 8 )
						level.Slice( block, 4 ).Fill( 0xff );
				}

				cursor += bytes;
			}
		}

		return Texture.CreateArray( SpecularSize, SpecularSize, maps.Length, ImageFormat.DXT1 )
			.WithMips( (int)Math.Log2( SpecularSize ) - 1 ).WithData( blocks ).WithStaticUsage().Finish();
	}

	/// <summary>
	/// Which triangles each cell of the lookup grid has to test, as the terrain shader reads it.
	/// </summary>
	/// <param name="Grid">Two floats per cell, or per packed texel: where its records start and how many there are.</param>
	/// <param name="BlockSide">Blocks of four cells per row when the grid is packed, zero when it is stored whole.</param>
	/// <param name="Records">Triangle indices, in the runs the cells point at.</param>
	internal sealed record Index( int Side, float Pitch, float[] Grid, int GridWidth, int GridHeight, int BlockSide, List<int> Records );

	/// <summary>
	/// Sort the triangles into a grid finer than the terrain's own cells, so that a pixel tests the few
	/// around it rather than everything within sixty metres. Clears the road-free bits of the terrain
	/// cells a road touches.
	/// </summary>
	/// <param name="scale">Lookup cells per terrain cell, along each side.</param>
	internal Index BuildIndex( RvWorld world, int scale, byte[] terrainCells, Func<int, bool> changesRoughness )
	{
		int side = world.Layers * scale;
		float pitch = world.Resolution * world.CellMetres / side;
		var cells = new List<int>[side * side];
		var coverage = new ushort[cells.Length];
		void Add( int index )
		{
			var t = triangles[index];
			var ab = t.B - t.A;
			var ac = t.C - t.A;
			if ( Math.Abs( ab.X * ac.Y - ab.Y * ac.X ) < 0.00001f )
				return;
			var lo = V2.Min( t.A, V2.Min( t.B, t.C ) ) / pitch;
			var hi = V2.Max( t.A, V2.Max( t.B, t.C ) ) / pitch;
			// Long diagonal road segments have wide bounding rectangles. Exclude cells
			// wholly outside a triangle edge before duplicating its GPU records.
			var bc = t.C - t.B;
			var ca = t.A - t.C;
			float winding = ab.X * bc.Y >= ab.Y * bc.X ? 1 : -1;
			bool Outside( V2 centre, V2 corner, V2 edge, float halfPitch )
			{
				var delta = centre - corner;
				float cross = winding * (edge.X * delta.Y - edge.Y * delta.X);
				// Expand the cell by 2 cm to cover round-off in metre-space at map edges.
				return cross < -(Math.Abs( edge.X ) + Math.Abs( edge.Y )) * (halfPitch + 0.02f);
			}
			for ( int y = Math.Max( 0, (int)lo.Y ); y <= Math.Min( side - 1, (int)hi.Y ); y++ )
				for ( int x = Math.Max( 0, (int)lo.X ); x <= Math.Min( side - 1, (int)hi.X ); x++ )
				{
					var centre = new V2( (x + 0.5f) * pitch, (y + 0.5f) * pitch );
					if ( Outside( centre, t.A, ab, pitch * 0.5f ) || Outside( centre, t.B, bc, pitch * 0.5f ) || Outside( centre, t.C, ca, pitch * 0.5f ) )
						continue;
					ref ushort mask = ref coverage[y * side + x];
					if ( x == 0 || y == 0 || x == side - 1 || y == side - 1 )
						mask = ushort.MaxValue;
					if ( mask != ushort.MaxValue )
					{
						for ( int sy = 0; sy < 4; sy++ )
							for ( int sx = 0; sx < 4; sx++ )
							{
								int bit = 1 << (sy * 4 + sx);
								if ( (mask & bit) != 0 )
									continue;
								var sub = centre + new V2( sx - 1.5f, sy - 1.5f ) * (pitch * 0.25f);
								if ( Outside( sub, t.A, ab, pitch * 0.125f ) || Outside( sub, t.B, bc, pitch * 0.125f ) || Outside( sub, t.C, ca, pitch * 0.125f ) )
									continue;
								mask |= (ushort)bit;
							}
					}
					(cells[y * side + x] ??= []).Add( index );
				}
		}
		for ( int i = 0; i < triangles.Count; i++ )
			Add( i );

		var grid = new float[cells.Length * 2];
		var records = new List<int>();
		var lastRecord = new int[triangles.Count];
		for ( int i = 0; i < cells.Length; i++ )
		{
			if ( cells[i] is not { } indices )
				continue;
			int start = ShareRange( indices, records, lastRecord );
			grid[2 * i] = start * 4;
			int count = indices.Count;
			if ( count > 0 )
			{
				// A negative start marks cells whose roads all share terrain roughness.
				// Offset zero can take the ordinary path. Row addresses use the magnitude.
				if ( !indices.Any( index => changesRoughness( triangles[index].Texture ) ) )
					grid[2 * i] = -grid[2 * i];

				// Each quarter of the lookup cell lies in one quadrant of its terrain cell.
				int terrain = i / side / scale * world.Layers + i % side / scale;
				for ( int bit = 0; bit < 16; bit++ )
				{
					if ( (coverage[i] & (1 << bit)) == 0 )
						continue;
					int px = i % side % scale * 4 + (bit & 3), py = i / side % scale * 4 + (bit >> 2);
					int quadrant = py / (2 * scale) * 2 + px / (2 * scale);
					terrainCells[4 * terrain + 3] &= (byte)~(16 << quadrant);
				}
			}
			// A float holds 24 integer bits exactly. Dense or fully covered cells use a plain count.
			grid[2 * i + 1] = count <= 255 && coverage[i] != ushort.MaxValue
				? -((count << 16) | coverage[i]) : count;
		}

		// Record addresses are read back from floats, four texels to a record.
		if ( records.Count >= (1 << 22) )
			throw new InvalidDataException( "Too many road records for the lookup table." );

		grid = PackRoadCells( grid, side, out int gridWidth, out int gridHeight );
		return new( side, pitch, grid, gridWidth, gridHeight, gridWidth == side && gridHeight == side ? 0 : (side + 3) / 4, records );
	}

	public void Bind( Material material, List<Texture> owned, RvGameMount host, RvWorld world, byte[] terrainCells )
	{
		if ( triangles.Count == 0 )
			return;

		// A road with its own finish is kept as rough as the ground, so it changes nothing the depth pass reads.
		var asphalt = orderedPaths.Select( path => finishes is null && path.Contains( "roadtarmac", StringComparison.OrdinalIgnoreCase ) ).ToArray();
		int scale = Math.Max( 1, host.Profile.RoadGridScale );
		var index = BuildIndex( world, scale, terrainCells, texture => asphalt[texture] );
		var records = index.Records;
		if ( records.Count == 0 )
			return;

		const int roadSize = TextureSize * 2;
		const int roadMips = 9; // 1024 through 4
		var compressed = new List<PaaTexture>();
		var resampled = new List<string>();
		var slices = new int[orderedPaths.Length];
		for ( int i = 0; i < orderedPaths.Length; i++ )
		{
			var page = new PaaTexture( host.Read( orderedPaths[i] ) );
			if ( page.Width == page.Height && page.BlockBytes == 16 && Enumerable.Range( 2, roadMips ).All( level => page.HasLevel( 1 << level ) ) )
			{
				slices[i] = -1 - compressed.Count;
				compressed.Add( page );
			}
			else
			{
				slices[i] = resampled.Count;
				resampled.Add( orderedPaths[i] );
			}
		}
		void BindTexture( string key, Texture texture )
		{
			owned.Add( texture );
			material.Set( key, texture );
		}
		int height = (records.Count * 4 + TableWidth - 1) / TableWidth;
		var data = new Vector4[TableWidth * height];
		for ( int i = 0; i < records.Count; i++ )
		{
			var t = triangles[records[i]];
			var b = t.B - t.A;
			var c = t.C - t.A;
			float det = b.X * c.Y - b.Y * c.X;
			data[i * 4] = new( t.A.X, t.A.Y, t.UvA.X, t.UvA.Y );
			data[i * 4 + 1] = new( c.Y / det, -c.X / det, -b.Y / det, b.X / det );
			data[i * 4 + 2] = new( t.UvB.X - t.UvA.X, t.UvB.Y - t.UvA.Y, t.UvC.X - t.UvA.X, t.UvC.Y - t.UvA.Y );
			data[i * 4 + 3] = finishes is null
				? new( slices[t.Texture], asphalt[t.Texture] ? 0.78f : 0.95f, 0, 0 )
				: finishes[t.Texture].Strength > 0
					? new( slices[t.Texture], finishes[t.Texture].Power, finishes[t.Texture].Strength, t.Texture + 1 )
					: new( slices[t.Texture], 0.95f, 0, 0 );
		}
		material.Set( "g_flRoadBlockSide", (float)index.BlockSide );
		material.Set( "g_flRoadGridScale", (float)scale );
		BindTexture( "g_tRoadCells", Texture.Create( index.GridWidth, index.GridHeight, ImageFormat.RG3232F ).WithData<float>( index.Grid ).WithStaticUsage().Finish() );
		BindTexture( "g_tRoadTriangles", Texture.Create( TableWidth, height, ImageFormat.RGBA32323232F ).WithData<Vector4>( data ).WithStaticUsage().Finish() );
		if ( finishes is not null )
			BindTexture( "g_tRoadSpecular", SpecularMaps( host ) );

		// A 1024 BC3 slice costs the same as the old 512 RGBA slice. Upload authored
		// blocks directly when the road atlas has a common layout.
		if ( compressed.Count > 0 )
		{
			// BC3 uses one byte per texel at these mip sizes.
			int texels = (roadSize * roadSize * 4 - 16) / 3;
			var blocks = new byte[checked(compressed.Count * texels)];
			int cursor = 0;
			for ( int size = 4; size <= roadSize; size *= 2 )
				foreach ( var page in compressed )
				{
					int bytes = size * size;
					page.ReadLevelInto( size, blocks.AsSpan( cursor, bytes ) );
					cursor += bytes;
				}
			BindTexture( "g_tRoadBC3", Texture.CreateArray( roadSize, roadSize, compressed.Count, ImageFormat.DXT5 )
				.WithMips( roadMips ).WithData( blocks ).WithStaticUsage().Finish() );
		}
		if ( resampled.Count == 0 )
			return;
		// Only the resampled pixels are kept, so the uploads are released once read.
		var pages = new Texture[resampled.Count];
		var pixels = new byte[checked(pages.Length * (TextureSize * TextureSize * 4 - 16) / 3 * 4)];
		try
		{
			for ( int i = 0; i < pages.Length; i++ )
				pages[i] = TextureLoader.Transient( host, resampled[i] ) ?? Texture.White;

			int offset = 0;
			for ( int size = 4; size <= TextureSize; size *= 2 )
				foreach ( var page in pages )
				{
					int mip = Math.Clamp( (int)Math.Log2( Math.Max( page.Width, page.Height ) / (float)size ), 0, page.Mips - 1 );
					int w = Math.Max( 1, page.Width >> mip ), h = Math.Max( 1, page.Height >> mip );
					var src = page.GetPixels( mip );
					for ( int y = 0; y < size; y++ )
						for ( int x = 0; x < size; x++ )
						{
							var color = src[y * h / size * w + x * w / size];
							pixels[offset++] = color.r;
							pixels[offset++] = color.g;
							pixels[offset++] = color.b;
							pixels[offset++] = color.a;
						}
				}
		}
		finally
		{
			foreach ( var page in pages )
				if ( page != Texture.White )
					page?.Dispose();
		}
		BindTexture( "g_tRoadColor", Texture.CreateArray( TextureSize, TextureSize, pages.Length, ImageFormat.RGBA8888 )
			.WithMips( (int)Math.Log2( TextureSize ) - 1 ).WithData( pixels ).WithStaticUsage().Finish() );

	}
	// One header texel per 4x4 block. A zero offset represents sixteen empty cells.
	// Cells can reference the same ordered run directly. A matching tail can also
	// be extended without changing any previously published range.
	static int ShareRange( List<int> indices, List<int> records, int[] lastRecord )
	{
		int start = lastRecord[indices[0]] - 1;
		int matched = 0;
		if ( start >= 0 )
		{
			while ( matched < indices.Count && start + matched < records.Count
				&& records[start + matched] == indices[matched] )
				matched++;
			if ( matched == indices.Count )
				return start;
		}
		if ( matched == 0 || start + matched != records.Count )
		{
			start = records.Count;
			matched = 0;
		}
		for ( int i = matched; i < indices.Count; i++ )
		{
			lastRecord[indices[i]] = records.Count + 1;
			records.Add( indices[i] );
		}
		return start;
	}

	static float[] PackRoadCells( float[] grid, int side, out int width, out int height )
	{
		int blockSide = (side + 3) / 4;
		var offsets = new int[blockSide * blockSide];
		int texels = offsets.Length;
		for ( int y = 0; y < side; y++ )
			for ( int x = 0; x < side; x++ )
			{
				int cell = 2 * (y * side + x);
				if ( grid[cell] == 0 && grid[cell + 1] == 0 )
					continue;
				ref int offset = ref offsets[(y / 4) * blockSide + x / 4];
				if ( offset != 0 )
					continue;
				offset = texels;
				texels += 16;
			}
		width = TableWidth;
		height = (texels + width - 1) / width;
		// Offsets in RG32F must remain exact. Keep dense grids when packing buys nothing.
		if ( texels > (1 << 24) || (long)width * height >= (long)side * side )
		{
			width = height = side;
			return grid;
		}
		var packed = new float[2 * width * height];
		for ( int i = 0; i < offsets.Length; i++ )
		{
			int offset = offsets[i];
			if ( offset == 0 )
				continue;
			packed[2 * i] = offset;
			int x = i % blockSide * 4;
			int y = i / blockSide * 4;
			for ( int row = 0; row < Math.Min( 4, side - y ); row++ )
				Array.Copy( grid, 2 * ((y + row) * side + x), packed, 2 * (offset + row * 4), 2 * Math.Min( 4, side - x ) );
		}
		return packed;
	}

	public Vector2[] GroundCoverTriangles()
	{
		var vertices = new Vector2[checked(triangles.Count * 3)];
		for ( int i = 0; i < triangles.Count; i++ )
		{
			var t = triangles[i];
			vertices[3 * i] = new( t.A.X, t.A.Y );
			vertices[3 * i + 1] = new( t.B.X, t.B.Y );
			vertices[3 * i + 2] = new( t.C.X, t.C.Y );
		}
		return vertices;
	}

	static void ReadTriangles( RvGameMount host, RvWorld world, WorldPlacements placements, string roadShape,
		Dictionary<string, int> paths, Dictionary<string, OdolModel.ModelMaterial> materials, Action<Triangle> add )
	{
		// Pieces overlap where roads meet, and the game lets the higher surface cover the lower:
		// a junction's asphalt lies a few centimetres above the dirt stub that runs under it.
		var layered = new List<(float Height, Triangle Triangle)>();

		foreach ( int index in placements.RoadObjects )
		{
			var obj = world.Objects[index];
			var road = placements.Shapes[obj.Model].Road;
			V2 Point( int i )
			{
				var v = road.Positions[i];
				var p = obj.Position + v.X * obj.Right + v.Y * obj.Up + v.Z * obj.Forward;
				return new( p.X, p.Z );
			}
			foreach ( var section in road.Sections )
			{
				if ( host.Find( section.Texture ) is null )
					continue;
				if ( !paths.TryGetValue( section.Texture, out int slot ) )
					paths.Add( section.Texture, slot = paths.Count );
				if ( section.Multi is not null )
					materials?.TryAdd( section.Texture, section.Multi );
				for ( int i = section.First; i < section.End; i += 3 )
				{
					int a = road.Indices[i], b = road.Indices[i + 1], c = road.Indices[i + 2];
					var t = new Triangle( Point( a ), Point( b ), Point( c ), road.UV[a], road.UV[b], road.UV[c], slot );
					float height = MathF.Round( (road.Positions[a].Y + road.Positions[b].Y + road.Positions[c].Y) / 3 * 100 );
					layered.Add( (height, t) );
				}
			}
		}

		foreach ( var (_, triangle) in layered.OrderBy( entry => entry.Height ) )
			add( triangle );

		if ( roadShape is not null && host.Find( roadShape ) is { } shape
			&& host.Find( System.IO.Path.ChangeExtension( roadShape, ".dbf" ) ) is { } attributes
			&& host.Find( RvUtility.PathFolder( roadShape ) + "roadslib.cfg" ) is { } library )
		{
			foreach ( var strip in ShapeRoads.Read( shape.Read(), attributes.Read(), library.Read() ) )
			{
				if ( host.Find( strip.Texture ) is null )
					continue;
				if ( !paths.TryGetValue( strip.Texture, out int slot ) )
					paths.Add( strip.Texture, slot = paths.Count );
				AddStrip( strip, slot, add );
			}
		}
	}

	static void AddStrip( ShapeRoads.Strip strip, int texture, Action<Triangle> add )
	{
		var line = strip.Points;
		V2 left = default, right = default;
		float distance = 0;
		for ( int i = 0; i < line.Length; i++ )
		{
			var incoming = i > 0 ? line[i] - line[i - 1] : V2.Zero;
			var outgoing = i + 1 < line.Length ? line[i + 1] - line[i] : V2.Zero;
			var direction = outgoing.LengthSquared() > 0 ? V2.Normalize( outgoing ) : V2.Zero;
			var previous = incoming.LengthSquared() > 0 ? V2.Normalize( incoming ) : direction;
			var bisector = previous + direction;
			if ( bisector.LengthSquared() < 0.0001f )
				bisector = previous;
			if ( bisector.LengthSquared() == 0 )
				continue;
			bisector = V2.Normalize( bisector );
			var across = new V2( -bisector.Y, bisector.X ) * (0.5f * strip.Width / Math.Max( 0.5f, V2.Dot( previous, bisector ) ));
			var nextLeft = line[i] + across;
			var nextRight = line[i] - across;
			float nextDistance = distance + incoming.Length() / strip.Width;
			if ( incoming.LengthSquared() > 0 )
			{
				add( new( left, right, nextLeft, new( 0, distance ), new( 1, distance ), new( 0, nextDistance ), texture ) );
				add( new( right, nextRight, nextLeft, new( 1, distance ), new( 1, nextDistance ), new( 0, nextDistance ), texture ) );
			}
			left = nextLeft;
			right = nextRight;
			distance = nextDistance;
		}
	}
}
