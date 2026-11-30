using System.Text;

namespace RealVirtuality;

/// <summary>
/// A binarized island (OPRW): its elevation grid, terrain material grid and placed objects.
/// </summary>
internal sealed partial record RvWorld( int Resolution, float CellMetres, float[] Heights, int Layers, ushort[] MaterialGrid )
{
	const int DayZVersion = 32;

	public byte[] ClutterDensity { get; private init; }
	public byte[] SurfaceLayer { get; private init; }

	public static RvWorld Read( Stream stream )
	{
		using var reader = new BinaryReader( stream, Encoding.ASCII, leaveOpen: true );
		if ( reader.ReadUInt32() != 0x5752504f )
			throw new InvalidDataException( "Expected an OPRW world." );

		int version = reader.ReadInt32();
		if ( version is not (24 or 25 or DayZVersion) )
			throw new NotSupportedException( $"OPRW version {version}." );
		bool dayz = version == DayZVersion;
		if ( dayz )
			reader.Skip( 9 ); // "0FNE" tag and flags
		else if ( version >= 25 )
			reader.ReadUInt32(); // Steam app ID

		int layers = reader.ReadInt32();
		int layersY = reader.ReadInt32();
		int resolution = reader.ReadInt32();
		int resolutionY = reader.ReadInt32();
		float layerPitch = reader.ReadSingle();
		if ( layers is < 1 or > 2048 || layersY != layers || resolution is < 2 or > 4096 || resolutionY != resolution || !float.IsFinite( layerPitch ) || layerPitch <= 0 )
			throw new InvalidDataException( "Unsupported WRP dimensions." );

		SkipGrid( reader ); // Surface flags
		SkipGrid( reader ); // Environmental sounds
		reader.Skip( 12L * reader.ReadUInt32() ); // XYZ peaks
		var materialGrid = ReadMaterialGrid( reader, layers );
		int samples = resolution * resolution;
		byte[] density, surface;
		if ( dayz )
			(density, surface) = ReadSurfaceTiles( reader.Block( reader.Count( 32 * 1024 * 1024 ) ), resolution );
		else
		{
			density = LzoBlock.Read( reader, samples );
			surface = LzoBlock.Read( reader, samples );
		}

		var bytes = LzoBlock.Read( reader, samples * sizeof( float ) );
		var heights = new float[samples];
		Buffer.BlockCopy( bytes, 0, heights, 0, bytes.Length );
		foreach ( float height in heights )
			if ( !float.IsFinite( height ) )
				throw new InvalidDataException( "Invalid terrain height." );

		var field = new RvWorld( resolution, layerPitch * layers / resolution, heights, layers, materialGrid ) { ClutterDensity = density, SurfaceLayer = surface };
		field.ReadPlacements( reader, layers, dayz );
		return field;
	}

	/// <summary>
	/// DayZ's "ENFI" block, which replaces the clutter and surface arrays: 64 x 64 cell tiles of four bits per cell.
	/// A cell holds the one-based slot of its dominant ground layer, and tiles of open sea are left out.
	/// </summary>
	static (byte[] Density, byte[] Surface) ReadSurfaceTiles( byte[] block, int resolution )
	{
		const int Header = 32, Tile = 64, TileBytes = Tile * Tile / 2;

		if ( block.Length < Header || BitConverter.ToUInt32( block ) != 0x49464e45 )
			throw new InvalidDataException( "Expected an ENFI surface block." );

		int width = BitConverter.ToInt32( block, 8 ), height = BitConverter.ToInt32( block, 12 );
		if ( width != resolution || height != resolution || resolution % Tile != 0 )
			throw new InvalidDataException( "Unsupported ENFI dimensions." );

		int tiles = resolution / Tile;
		int cursor = Header + tiles * tiles + (tiles * tiles + 7) / 8;
		if ( block.Length < Header + tiles * tiles )
			throw new InvalidDataException( "Truncated ENFI surface block." );
		var density = new byte[resolution * resolution];
		var surface = new byte[resolution * resolution];

		for ( int tile = 0; tile < tiles * tiles; tile++ )
		{
			if ( block[Header + tile] == 0 )
				continue;

			if ( cursor + TileBytes > block.Length )
				throw new InvalidDataException( "Truncated ENFI surface block." );

			int origin = tile / tiles * Tile * resolution + tile % tiles * Tile;
			for ( int cell = 0; cell < Tile * Tile; cell++ )
			{
				int packed = block[cursor + cell / 2];
				int slot = (cell & 1) == 0 ? packed & 15 : packed >> 4;
				if ( slot == 0 )
					continue;

				int index = origin + cell / Tile * resolution + cell % Tile;
				density[index] = 1;
				surface[index] = (byte)(slot - 1);
			}

			cursor += TileBytes;
		}

		return (density, surface);
	}

	static void SkipGrid( BinaryReader reader )
	{
		switch ( reader.ReadByte() )
		{
			case 0:
				reader.ReadUInt32();
				break;
			case 1:
				SkipNode( reader, 0 );
				break;
			default:
				throw new InvalidDataException( "Invalid WRP grid flag." );
		}
	}

	static void SkipNode( BinaryReader reader, int depth )
	{
		if ( depth > 8 )
			throw new InvalidDataException( "Invalid WRP grid depth." );
		int branches = reader.ReadUInt16();
		for ( int bit = 0; bit < 16; bit++ )
		{
			if ( (branches & (1 << bit)) != 0 )
				SkipNode( reader, depth + 1 );
			else
				reader.ReadUInt32();
		}
	}
}

