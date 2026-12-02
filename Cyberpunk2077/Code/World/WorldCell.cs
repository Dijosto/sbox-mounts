using Cyberpunk2077.Red;

namespace Cyberpunk2077;

/// <summary>
/// A square column of the world, built as one scene from the streaming sectors that cover it.
/// Coordinates are game meters: the cell spans [X * Size, (X + 1) * Size) by [Y * Size, (Y + 1) * Size), at every height.
/// </summary>
internal sealed class WorldCell
{
	public required int X { get; init; }
	public required int Y { get; init; }
	public required int Size { get; init; }

	/// <summary>
	/// The district the cell lies in, when the streaming block names one.
	/// </summary>
	public string Title { get; init; }

	public required IReadOnlyList<WorldCellSector> Sectors { get; init; }

	public bool Contains( float x, float y ) => x >= X * Size && x < (X + 1) * Size && y >= Y * Size && y < (Y + 1) * Size;

	/// <summary>
	/// Where the cell's center lands in the scene: subtracted from every placement so the scene is built around the origin,
	/// rather than kilometers away from it.
	/// </summary>
	public Vector3 Origin => RedSpace.Position( (X + 0.5f) * Size, (Y + 0.5f) * Size, 0 );
}

/// <summary>
/// A streaming sector used by a cell.
/// </summary>
/// <param name="Sector">The .streamingsector resource.</param>
/// <param name="Clip">The sector is larger than the cell and shared with its neighbors: only placements inside the cell are built.</param>
/// <param name="Ranges">Which of the sector's node ranges are built. Range 0 holds the base content, the others belong to
/// variants (quest states), and only those enabled by default are on.</param>
internal sealed record WorldCellSector( RedResourceRef Sector, bool Clip, bool[] Ranges )
{
	public bool IncludesRange( int range ) => range >= 0 && range < Ranges.Length && Ranges[range];
}

/// <summary>
/// A sector of the whole city for streaming: the box the game streams it within, in game meters, and how to read it.
/// Identity matters: the streamer keys its state by instance.
/// </summary>
internal sealed class WorldSector
{
	public WorldSector( WorldCellSector source, BBox box, float size )
	{
		Source = source;
		Box = box;
		Size = size;
		IsInterior = source?.Sector.Path?.Contains( @"\interior_", StringComparison.Ordinal ) == true;
		_center = box.Center;
		_extents = box.Size * 0.5f;
	}

	readonly Vector3 _center;
	readonly Vector3 _extents;

	public WorldCellSector Source { get; }

	/// <summary>
	/// What's inside buildings, on the interior grid (32 m at level 0) rather than the exterior one.
	/// </summary>
	public bool IsInterior { get; }

	/// <summary>
	/// The game loads the sector while the camera is inside this box: its content, grown by how far it's seen from.
	/// </summary>
	public BBox Box { get; }

	/// <summary>
	/// Grid size in meters: 64 m at exterior level 0, doubling with each level. Larger sectors hold larger content.
	/// </summary>
	public float Size { get; }

	public Vector2 Center => new( _center.x, _center.y );

	/// <summary>
	/// Whether a camera at a game-space point is in the sector's streaming range: inside the streaming box scaled by
	/// <paramref name="scale"/> about its center, or anywhere above it. The game sets its boxes for a camera at street
	/// level; held to their height, a camera flying over the city would drop the ground below it.
	/// </summary>
	public bool InRange( Vector3 camera, float scale = 1 ) =>
		MathF.Abs( camera.x - _center.x ) <= _extents.x * scale &&
		MathF.Abs( camera.y - _center.y ) <= _extents.y * scale &&
		_center.z - camera.z <= _extents.z * scale;

	/// <summary>
	/// Whether a game-space point is within <paramref name="margin"/> meters of the sector's grid cell (centered in its
	/// streaming box, which is the content grown evenly by its view distance), and inside the box.
	/// </summary>
	public bool IsNear( Vector3 point, float margin )
	{
		var half = Size * 0.5f + margin;
		return MathF.Abs( point.x - _center.x ) <= MathF.Min( half, _extents.x )
			&& MathF.Abs( point.y - _center.y ) <= MathF.Min( half, _extents.y )
			&& MathF.Abs( point.z - _center.z ) <= MathF.Min( half, _extents.z );
	}
}
