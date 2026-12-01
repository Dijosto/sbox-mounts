namespace Cyberpunk2077;

/// <summary>
/// Builds water bodies from the game's water patches above sea level. Each patch is a 10 m square of surface; a canal
/// or reservoir is a run of them at one height. Patches sharing a height and rotation are snapped to their 10 m grid
/// and covered with as few rectangles as fit exactly, each rectangle one <see cref="WaterBody"/>: a bounding box would
/// spill water over the land beside an L-shaped canal.
/// </summary>
internal static class WorldWater
{
	const float TileSize = 10 * RedSpace.MetersToInches;

	/// <summary>
	/// How deep the water goes below its surface: enough to swim in, which canals and pools in the game are.
	/// </summary>
	const float Depth = 6 * RedSpace.MetersToInches;

	public static void Create( GameObject parent, IReadOnlyList<WaterPlacement> patches )
	{
		var groups = patches.GroupBy( p => (Height: MathF.Round( p.Transform.Position.z ), Yaw: MathF.Round( p.Transform.Rotation.Angles().yaw, 1 )) );

		foreach ( var group in groups )
		{
			var origin = group.First().Transform.Position;
			var rotation = group.First().Transform.Rotation;
			var toLocal = rotation.Inverse;

			var tiles = new HashSet<(int X, int Y)>();
			foreach ( var patch in group )
			{
				var local = toLocal * (patch.Transform.Position - origin);
				tiles.Add( ((int)MathF.Round( local.x / TileSize ), (int)MathF.Round( local.y / TileSize )) );
			}

			foreach ( var (x, y, width, height) in Rectangles( tiles ) )
			{
				var center = new Vector3( (x + (width - 1) * 0.5f) * TileSize, (y + (height - 1) * 0.5f) * TileSize, 0 );
				var go = new GameObject( parent, true, "Water" )
				{
					WorldPosition = origin + rotation * center,
					WorldRotation = rotation,
				};

				var water = go.AddComponent<WaterBody>();
				water.Size = new Vector2( width * TileSize, height * TileSize );
				water.Depth = Depth;
			}
		}
	}

	/// <summary>
	/// Cover the tiles with rectangles, greedily: from the lowest unclaimed tile, extend along X while the row holds,
	/// then along Y while every tile of the next row is there.
	/// </summary>
	static IEnumerable<(int X, int Y, int Width, int Height)> Rectangles( HashSet<(int X, int Y)> tiles )
	{
		var remaining = new HashSet<(int X, int Y)>( tiles );

		foreach ( var start in tiles.OrderBy( t => t.Y ).ThenBy( t => t.X ) )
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
