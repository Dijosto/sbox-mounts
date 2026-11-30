namespace RealVirtuality;

/// <summary>
/// Which mask page each terrain cell uses, and where to read the pages from.
/// </summary>
internal sealed record TerrainMaskSource( int Side, float Metres, ushort[] Cells, int[] PaletteMasks, ArchiveAsset[] Assets );
