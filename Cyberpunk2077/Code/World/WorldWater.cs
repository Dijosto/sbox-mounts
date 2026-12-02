namespace Cyberpunk2077;

/// <summary>
/// The city's water: an endless ocean at sea level, which nearly all of the game's water patches tile, and the water
/// bodies for the patches above it, shared by every streamed sector. Each patch is a 10 m square of surface, and a
/// canal or reservoir is a run of them on one grid, often spread over many sectors. The patches loaded on each grid
/// are covered with as few rectangles as fit exactly, each one <see cref="WaterBody"/> (one surface to draw): about
/// 30 for the whole city, where building them per sector takes hundreds. A bounding box would be fewer still, but it
/// would spill water over the land beside a canal.
/// </summary>
internal sealed class WorldWater
{
	const float TileSize = 10 * RedSpace.MetersToInches;

	/// <summary>
	/// How deep the water goes below its surface: enough to swim in, which canals and pools in the game are.
	/// </summary>
	const float Depth = 6 * RedSpace.MetersToInches;

	/// <summary>
	/// How far a patch may sit off a grid and still be on it. Patches on one grid are within about 0.15 m of it, while
	/// runs at the same height and angle but on different grids (parts of the same canal, say) are meters apart.
	/// </summary>
	const float GridTolerance = 0.5f * RedSpace.MetersToInches;

	/// <summary>
	/// A grid of water tiles: its frame (centred on the first patch seen on it), how many loaded sectors place each of
	/// its tiles, and its bodies by the rectangle of tiles each covers.
	/// </summary>
	sealed class Grid
	{
		public Grid( Transform frame ) => Frame = frame;

		public Transform Frame { get; }
		public Dictionary<(int X, int Y), int> Tiles { get; } = [];
		public Dictionary<(int X, int Y, int Width, int Height), GameObject> Bodies { get; } = [];

		public bool TryGetTile( Vector3 position, out (int X, int Y) tile )
		{
			var local = Frame.PointToLocal( position ) / TileSize;
			tile = ((int)MathF.Round( local.x ), (int)MathF.Round( local.y ));
			return MathF.Abs( local.x - tile.X ) * TileSize < GridTolerance && MathF.Abs( local.y - tile.Y ) * TileSize < GridTolerance;
		}
	}

	readonly Dictionary<(int Height, int Yaw), List<Grid>> _grids = [];
	readonly HashSet<Grid> _changed = [];
	Material _surface;
	GameObject _ocean;

	public void Add( IReadOnlyList<WaterPlacement> patches ) => Count( patches, 1 );

	public void Remove( IReadOnlyList<WaterPlacement> patches ) => Count( patches, -1 );

	/// <summary>
	/// Fill the ocean, if it isn't there yet.
	/// </summary>
	public void FillOcean( GameObject parent )
	{
		if ( !_ocean.IsValid() )
			_ocean = CreateOcean( parent, _surface ??= CreateSurface() );
	}

	/// <summary>
	/// Rebuild the grids whose tiles changed since the last update, keeping the bodies that still fit.
	/// </summary>
	public void Update( GameObject parent )
	{
		foreach ( var grid in _changed )
		{
			var rectangles = Rectangles( grid.Tiles.Keys ).ToHashSet();

			foreach ( var (rectangle, body) in grid.Bodies.Where( b => !rectangles.Contains( b.Key ) ).ToList() )
			{
				body.Destroy();
				grid.Bodies.Remove( rectangle );
			}

			foreach ( var rectangle in rectangles.Where( r => !grid.Bodies.ContainsKey( r ) ) )
				grid.Bodies[rectangle] = CreateBody( parent, grid.Frame, rectangle, _surface ??= CreateSurface() );
		}

		_changed.Clear();
	}

	void Count( IReadOnlyList<WaterPlacement> patches, int change )
	{
		foreach ( var patch in patches )
		{
			var position = patch.Transform.Position;

			// Square tiles line up on the same grid at any multiple of 90 degrees, so grids are framed by yaw modulo 90
			var yaw = ((int)MathF.Round( patch.Transform.Rotation.Angles().yaw * 10 ) % 900 + 900) % 900;
			var key = ((int)MathF.Round( position.z ), yaw);
			if ( !_grids.TryGetValue( key, out var grids ) )
				_grids[key] = grids = [];

			(int X, int Y) tile = default;
			var grid = grids.FirstOrDefault( g => g.TryGetTile( position, out tile ) );
			if ( grid is null )
			{
				if ( change < 0 ) continue;
				grids.Add( grid = new Grid( new Transform( position, Rotation.FromYaw( yaw / 10f ) ) ) );
				tile = (0, 0);
			}

			var users = grid.Tiles.GetValueOrDefault( tile ) + change;
			if ( users > 0 )
				grid.Tiles[tile] = users;
			else
				grid.Tiles.Remove( tile );

			_changed.Add( grid );
		}
	}

	/// <summary>
	/// The material of the game's water surfaces: the engine's dark water, made opaque from above. A surface that can be
	/// seen through has the engine render the scene again every frame for what shows through it, the whole city however
	/// little of it is under water, which was half of all the draw calls. This water is too murky to see into anyway.
	/// From below it stays clear, so the world still shows through the surface when swimming.
	/// </summary>
	/// <remarks>
	/// It's a copy made at runtime, which a saved scene can't refer to: that's why the water bodies are created here,
	/// while the scene runs, and never saved with it.
	/// </remarks>
	static Material CreateSurface()
	{
		var surface = Material.Load( "materials/water/dark.water.vmat" ).CreateCopy();
		surface.Set( "Opacity", 1f );
		return surface;
	}

	static GameObject CreateOcean( GameObject parent, Material surface )
	{
		var go = new GameObject( parent, true, "Ocean" )
		{
			WorldPosition = Vector3.Up * SectorReader.SeaLevel * RedSpace.MetersToInches,
			WorldRotation = Rotation.Identity,
			NetworkMode = NetworkMode.Never,
		};
		go.Flags |= GameObjectFlags.NotSaved;

		var water = go.AddComponent<WaterBody>();
		water.Ocean = true;
		water.Material = surface;
		return go;
	}

	static GameObject CreateBody( GameObject parent, Transform frame, (int X, int Y, int Width, int Height) rectangle, Material surface )
	{
		var center = new Vector3( (rectangle.X + (rectangle.Width - 1) * 0.5f) * TileSize, (rectangle.Y + (rectangle.Height - 1) * 0.5f) * TileSize, 0 );
		var go = new GameObject( parent, true, "Water" )
		{
			WorldPosition = frame.PointToWorld( center ),
			WorldRotation = frame.Rotation,
			NetworkMode = NetworkMode.Never,
		};
		go.Flags |= GameObjectFlags.NotSaved;

		var water = go.AddComponent<WaterBody>();
		water.Size = new Vector2( rectangle.Width * TileSize, rectangle.Height * TileSize );
		water.Depth = Depth;
		water.Material = surface;
		return go;
	}

	/// <summary>
	/// Cover the tiles with rectangles, greedily: from the lowest unclaimed tile, extend along X while the row holds,
	/// then along Y while every tile of the next row is there.
	/// </summary>
	static IEnumerable<(int X, int Y, int Width, int Height)> Rectangles( IEnumerable<(int X, int Y)> tiles )
	{
		var remaining = new HashSet<(int X, int Y)>( tiles );

		foreach ( var start in remaining.OrderBy( t => t.Y ).ThenBy( t => t.X ).ToList() )
		{
			if ( !remaining.Contains( start ) ) continue;

			var width = 1;
			while ( remaining.Contains( (start.X + width, start.Y) ) ) width++;

			var height = 1;
			while ( Enumerable.Range( start.X, width ).All( x => remaining.Contains( (x, start.Y + height) ) ) ) height++;

			for ( var dy = 0; dy < height; dy++ )
				for ( var dx = 0; dx < width; dx++ )
					remaining.Remove( (start.X + dx, start.Y + dy) );

			yield return (start.X, start.Y, width, height);
		}
	}
}
