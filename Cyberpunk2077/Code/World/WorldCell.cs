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
