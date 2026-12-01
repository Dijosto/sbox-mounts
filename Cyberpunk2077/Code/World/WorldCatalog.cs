using Cyberpunk2077.Red;

namespace Cyberpunk2077;

/// <summary>
/// Registers Night City as scenes, one per <see cref="CellSize"/> meter column of the map.
/// </summary>
/// <remarks>
/// The streaming block lists every sector with its grid cell. Exterior sectors sit on a 64 m grid at level 0 and
/// double with each level up to 4096 m, interior sectors on a 32 m grid likewise; higher levels hold larger content
/// that streams in from further away (buildings, terrain), not lower detail copies of the levels below.
/// <para>
/// A scene owns every exterior and interior sector no larger than its cell that lies in it, at all heights. Sectors
/// larger than a cell are shared by the cells they cover, each building only the placements inside itself, so
/// every placement appears in exactly one scene. Cells are created only where small sectors exist, which keeps empty
/// ocean and desert (covered only by large terrain sectors) out of the list. Quest, navigation and always-loaded
/// sectors aren't placed on the grid and aren't used.
/// </para>
/// <para>
/// 256 m gives about 1700 scenes, typically a few thousand placements each and up to the order of a hundred thousand
/// in the densest downtown cells. Nothing but the streaming block is read while mounting.
/// </para>
/// </remarks>
internal static class WorldCatalog
{
	const string NightCityBlock = @"base\worlds\03_night_city\_compiled\default\blocks\all.streamingblock";
	const string ScenePrefix = "base/worlds/03_night_city/";

	/// <summary>
	/// The whole city as one scene, streaming sectors in around the camera.
	/// </summary>
	const string StreamedScene = "base/worlds/night_city";

	/// <summary>
	/// Side length of a scene's cell in meters: the exterior grid of streaming level 2.
	/// </summary>
	const int CellSize = 256;

	/// <summary>
	/// A sector and the box the game streams it within. The x and y in a sector's name aren't a plain grid index,
	/// so the box is the only reliable place for it.
	/// </summary>
	readonly record struct Descriptor( RedResourceRef Sector, BBox Box, int Size, bool[] Ranges, string District );

	public static void Register( GameMount mount, MountContext context )
	{
		if ( !mount.Archives.Contains( NightCityBlock ) ) return;

		var root = mount.OpenCr2w( NightCityBlock )?.Root;
		if ( root?.Type != "worldStreamingBlock" ) throw new InvalidDataException( $"{NightCityBlock} isn't a streaming block." );

		var descriptors = root.Objects( "descriptors" ).Select( Describe ).OfType<Descriptor>().ToList();

		var cells = Group( descriptors );
		foreach ( var cell in cells )
			context.Add( ResourceType.Scene, $"{ScenePrefix}x{cell.X}_y{cell.Y}", new WorldCellLoader( cell ) );

		mount.WorldSectors = descriptors
			.OrderBy( d => d.Sector.Path, StringComparer.Ordinal )
			.Select( d => new WorldSector( new WorldCellSector( d.Sector, false, d.Ranges ), d.Box, d.Size ) )
			.ToArray();

		if ( mount.WorldSectors.Count > 0 )
			context.Add( ResourceType.Scene, StreamedScene, new NightCityLoader() );

		Log.Info( $"Cyberpunk 2077: registered {cells.Count} Night City scenes and a streamed scene of {mount.WorldSectors.Count} sectors" );
	}

	static List<WorldCell> Group( IEnumerable<Descriptor> descriptors )
	{
		var owned = new Dictionary<(int X, int Y), List<Descriptor>>();
		var shared = new List<Descriptor>();

		foreach ( var descriptor in descriptors )
		{
			if ( descriptor.Size > CellSize )
			{
				shared.Add( descriptor );
				continue;
			}

			var key = (FloorDiv( (long)MathF.Floor( descriptor.Box.Center.x ), CellSize ), FloorDiv( (long)MathF.Floor( descriptor.Box.Center.y ), CellSize ));
			if ( !owned.TryGetValue( key, out var list ) )
				owned[key] = list = [];

			list.Add( descriptor );
		}

		var cells = new List<WorldCell>( owned.Count );
		foreach ( var ((x, y), list) in owned.OrderBy( c => c.Key.X ).ThenBy( c => c.Key.Y ) )
		{
			var sectors = list
				.OrderBy( d => d.Sector.Path, StringComparer.Ordinal )
				.Select( d => new WorldCellSector( d.Sector, false, d.Ranges ) )
				.Concat( shared
					.Where( d => Covers( d, x, y ) )
					.OrderBy( d => d.Sector.Path, StringComparer.Ordinal )
					.Select( d => new WorldCellSector( d.Sector, true, d.Ranges ) ) )
				.ToList();

			var district = list
				.Where( d => d.District is not null )
				.GroupBy( d => d.District )
				.OrderByDescending( g => g.Count() )
				.ThenBy( g => g.Key, StringComparer.Ordinal )
				.FirstOrDefault()?.Key;

			cells.Add( new WorldCell { X = x, Y = y, Size = CellSize, Title = district, Sectors = sectors } );
		}

		return cells;
	}

	static bool Covers( Descriptor sector, int cellX, int cellY ) =>
		sector.Box.Mins.x < (cellX + 1) * CellSize && sector.Box.Maxs.x > cellX * CellSize &&
		sector.Box.Mins.y < (cellY + 1) * CellSize && sector.Box.Maxs.y > cellY * CellSize;

	/// <summary>
	/// The sector's grid cell, from its name ("exterior_x_y_z_level.streamingsector"), and the node ranges a scene builds.
	/// Null for sectors that aren't on the exterior or interior grids.
	/// </summary>
	static Descriptor? Describe( RedObject descriptor )
	{
		var baseSize = (descriptor.String( "category" ) ?? "Exterior") switch
		{
			"Exterior" => 64,
			"Interior" => 32,
			_ => 0,
		};

		if ( baseSize == 0 || descriptor.Ref( "data" ) is not { Path: { } path } sector ) return null;

		var parts = System.IO.Path.GetFileNameWithoutExtension( path ).Split( '_' );
		if ( parts.Length != 5
			|| !int.TryParse( parts[1], out var x ) || !int.TryParse( parts[2], out var y )
			|| !int.TryParse( parts[4], out var level ) || level is < 0 or > 12 )
			return null;

		var ranges = new bool[Math.Max( 1, (int)descriptor.Integer( "numNodeRanges", 1 ) )];
		ranges[0] = true;

		var refs = new List<string>();
		foreach ( var variant in descriptor.Objects( "variants" ) )
		{
			var range = variant.Integer( "rangeIndex" );
			if ( variant.Bool( "enabledByDefault" ) && range > 0 && range < ranges.Length )
				ranges[range] = true;

			refs.Add( variant.String( "nodeRef" ) );
		}

		refs.Add( descriptor.String( "questPrefabNodeRef" ) );

		var size = baseSize << level;
		var box = Box( descriptor.Object( "streamingBox" ) ) ?? new BBox( new Vector3( x * size, y * size, -size ), new Vector3( (x + 1) * size, (y + 1) * size, size ) );

		return new Descriptor( sector, box, size, ranges, refs.Select( District ).FirstOrDefault( d => d is not null ) );
	}

	/// <summary>
	/// A streaming box, or null if it's missing or not a finite, non-empty box.
	/// </summary>
	static BBox? Box( RedObject box )
	{
		if ( box?.Object( "Min" ) is not { } min || box.Object( "Max" ) is not { } max ) return null;

		var mins = new Vector3( min.Float( "X" ), min.Float( "Y" ), min.Float( "Z" ) );
		var maxs = new Vector3( max.Float( "X" ), max.Float( "Y" ), max.Float( "Z" ) );
		if ( !float.IsFinite( mins.x + mins.y + mins.z + maxs.x + maxs.y + maxs.z ) ) return null;
		if ( maxs.x <= mins.x || maxs.y <= mins.y || maxs.z <= mins.z ) return null;

		return new BBox( mins, maxs );
	}

	/// <summary>
	/// The district a node path lies in: "$/03_night_city/#c_watson/little_china/..." is Watson. The Badlands are
	/// split into compass regions ("se1", "nw4").
	/// </summary>
	static string District( string nodeRef )
	{
		var parts = nodeRef?.Split( '/' );
		if ( parts is not { Length: > 3 } || parts[0] != "$" ) return null;

		var district = parts[2].TrimStart( '#' );
		if ( district.StartsWith( "c_", StringComparison.Ordinal ) && district.Length > 2 )
			return string.Join( ' ', district[2..].Split( '_', StringSplitOptions.RemoveEmptyEntries ).Select( w => char.ToUpperInvariant( w[0] ) + w[1..] ) );

		return district is [ 'n' or 's', 'e' or 'w', >= '0' and <= '9' ] ? "Badlands" : null;
	}

	static int FloorDiv( long value, int divisor ) => (int)(value >= 0 ? value / divisor : -((-value + divisor - 1) / divisor));
}
