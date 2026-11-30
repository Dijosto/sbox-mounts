namespace RealVirtuality;

/// <summary>
/// Builds the virtual file tree from the PBO archives in every root.
/// </summary>
public abstract partial class RvGameMount
{
	const string CorePatch = "corepatch.pbo";

	static readonly HashSet<string> IndexedExtensions =
	[
		".wrp", ".p3d", ".paa", ".pac", ".png", ".rvmat", ".bisurf", ".shp", ".dbf", ".ogg", ".wss", ".rtm"
	];

	static bool IsConfig( string path ) => path.EndsWith( "/config.bin", StringComparison.Ordinal );

	static bool IsIndexed( string path ) =>
		IndexedExtensions.Contains( Path.GetExtension( path ) ) || IsConfig( path ) || path.EndsWith( "/roadslib.cfg", StringComparison.Ordinal );

	/// <summary>
	/// Index the entries of every archive. Returns the addon configs in load order: Combined Operations
	/// ships partial configs under the same paths as the base game, and class definitions accumulate
	/// in dependency order even when file lookup prefers the last archive.
	/// </summary>
	List<(string Path, ArchiveAsset Asset)> IndexArchives()
	{
		var configs = new List<(string Path, ArchiveAsset Asset)>();
		var modelHeader = new byte[1024];

		foreach ( var (files, folder) in roots )
		{
			// OA's retail CorePatch depends on the stock addons in Expansion/AddOns.
			// Apply it last in that root so later mounts (e.g. DayZ) can still override it.
			var archives = files.FindFile( folder, "*.pbo" )
				.OrderBy( name => name.Equals( CorePatch, StringComparison.OrdinalIgnoreCase ) )
				.ThenBy( name => name, StringComparer.OrdinalIgnoreCase );

			foreach ( var name in archives )
			{
				string archive = $"{folder}/{name}";

				// A damaged archive is left out whole, rather than half indexed or stopping the mount.
				var indexed = new List<(string Path, ArchiveAsset Asset)>();
				try
				{
					using var stream = files.OpenRead( archive );
					var directory = PboDirectory.Read( stream );
					var prefix = directory.Prefix.Length == 0 ? Path.GetFileNameWithoutExtension( name ) : directory.Prefix;

					foreach ( var entry in directory.Entries )
					{
						string path = $"{prefix}/{entry.Name}".ToLowerInvariant();
						if ( !IsIndexed( path ) )
							continue;

						var asset = new ArchiveAsset( files, archive, entry );
						if ( HasOnlySpecialLods( stream, path, entry, modelHeader ) )
							asset = asset with { ModelFlags = ResourceFlags.DeveloperOnly };

						indexed.Add( (path, asset) );
					}
				}
				catch ( Exception e ) when ( e is InvalidDataException or IOException )
				{
					Log.Warning( $"Skipping {archive}: {e.Message}" );
					continue;
				}

				foreach ( var (path, asset) in indexed )
				{
					assets[path] = asset;

					// CorePatch leaves empty configs behind.
					if ( IsConfig( path ) && asset.Entry.Method == 0 && !asset.IsEmpty )
						configs.Add( (path, asset) );
				}
			}
		}

		UseUnlitStreetLamps();
		return configs;
	}

	/// <summary>
	/// Models without a visual level (proxies, geometry helpers) stay out of the spawn menu.
	/// </summary>
	static bool HasOnlySpecialLods( Stream archive, string path, PboEntry entry, byte[] header )
	{
		if ( !path.EndsWith( ".p3d" ) || entry.Method != 0 || entry.StoredSize < 12 )
			return false;

		int length = (int)Math.Min( entry.StoredSize, (uint)header.Length );
		archive.Position = entry.Offset;
		archive.ReadExactly( header, 0, length );
		return OdolModel.HasOnlySpecialLods( header.AsSpan( 0, length ) );
	}

	/// <summary>
	/// Keep each placed lamp's identity, but use the authored switched-off mesh and lens materials.
	/// </summary>
	void UseUnlitStreetLamps()
	{
		if ( Profile.StreetLampFolder is not { } folder )
			return;

		var lamps = assets.Keys.Where( path => path.StartsWith( folder, StringComparison.OrdinalIgnoreCase )
			&& path.EndsWith( "_f.p3d" ) && !path.EndsWith( "_off_f.p3d" ) ).ToArray();

		foreach ( var path in lamps )
		{
			if ( FindContent( path[..^6] + "_off_f.p3d" ) is { } unlit )
				assets[path] = unlit;
		}
	}
}
