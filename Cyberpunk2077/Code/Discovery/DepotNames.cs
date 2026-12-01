using Cyberpunk2077.Red;

namespace Cyberpunk2077;

/// <summary>
/// Names for archive entries. Archives store only path hashes, so names come from paths the game mentions:
/// fixed roots, path literals in shipped scripts/TweakDB (and REDmod sources when installed), and then a
/// breadth-first crawl over CR2W import tables, keeping every path the archives contain.
/// </summary>
/// <remarks>
/// Each file is read at most once, so the crawl ends when the frontier runs dry. It only descends into
/// resources that lead to meshes, materials and textures (entities, appearances, quests and scenes for the
/// entities they place, world blocks and sectors for the meshes they place), and reads just the head of each
/// file for its import table. On the base game that is ~76k head reads (a third of them streaming sectors)
/// naming ~38k meshes, ~8k textures and ~1k material instances, or ~43k/28k/2k with REDmod installed.
/// </remarks>
internal static class DepotNames
{
	/// <summary>
	/// Resources whose name or imports lead the crawl elsewhere; the game ships these at fixed paths.
	/// </summary>
	static readonly string[] Roots =
	[
		@"base\worlds\03_night_city\_compiled\default\03_night_city.streamingworld",
		@"base\worlds\03_night_city\_compiled\default\blocks\all.streamingblock",
		@"base\quest\cyberpunk2077.quest",
		@"base\gameplay\factories\vehicles\vehicles.csv",
		@"base\gameplay\factories\items\clothing.csv",
		@"base\gameplay\factories\items\items.csv",
		@"base\gameplay\factories\items\cyberware.csv",
		@"base\gameplay\factories\items\consumables.csv",
		@"base\gameplay\factories\items\weapons\weapons.csv",
		@"base\characters\entities\player\player_ma_fpp.ent",
		@"base\characters\entities\player\player_wa_fpp.ent",
		@"base\characters\entities\player\player_ma_tpp.ent",
		@"base\characters\entities\player\player_wa_tpp.ent",
		@"base\characters\entities\player\player_ma_tpp_cutscene.ent",
		@"base\characters\entities\player\player_wa_tpp_cutscene.ent",
	];

	/// <summary>
	/// Loose files in the install that mention depot paths. REDmod's folders are optional.
	/// </summary>
	static readonly string[] SeedFiles = ["r6/cache/final.redscripts", "r6/cache/tweakdb.bin"];
	static readonly string[] SeedDirectories = ["engine/config", "tools/redmod/tweaks", "tools/redmod/scripts"];

	/// <summary>
	/// Resources the crawl reads imports from.
	/// </summary>
	static readonly HashSet<string> Descend = new( StringComparer.Ordinal )
	{
		".streamingworld", ".streamingblock", ".streamingsector",
		".quest", ".questphase", ".scene",
		".ent", ".app", ".mesh", ".morphtarget", ".cfoliage", ".physicalscene",
		".mi", ".mt", ".remt", ".mlsetup", ".mltemplate",
		".effect", ".particle",
		".csv", ".json",
	};

	/// <summary>
	/// Resources whose contents (not just imports) hold depot paths as strings: C2dArray cells, JSON values.
	/// </summary>
	static readonly HashSet<string> ScanContents = new( StringComparer.Ordinal ) { ".csv", ".json" };

	readonly record struct Name( ulong Hash, string Path );

	/// <summary>
	/// The discovered depot paths, normalized, and the files that couldn't be read along the way.
	/// </summary>
	public sealed record Result( IReadOnlyCollection<string> Paths, int Failures, string FirstFailure );

	public static Result Discover( GameMount mount )
	{
		var archives = mount.Archives;
		var known = new Dictionary<ulong, string>();
		var frontier = new List<string>();
		var failureLock = new object();
		var failures = 0;
		string firstFailure = null;

		void Accept( IEnumerable<Name> names )
		{
			foreach ( var name in names )
			{
				if ( known.TryAdd( name.Hash, name.Path ) && Descend.Contains( Extension( name.Path ) ) )
					frontier.Add( name.Path );
			}
		}

		void Fail( string path, Exception e )
		{
			lock ( failureLock )
			{
				failures++;
				firstFailure ??= $"{path}: {e.Message}";
			}
		}

		Accept( Existing( archives, Roots ) );

		var seedFiles = SeedFiles.Where( mount.FileSystem.FileExists )
			.Concat( SeedDirectories.Where( mount.FileSystem.DirectoryExists ).SelectMany( dir => mount.FileSystem.FindFile( dir, "*", true ).Select( file => $"{dir}/{file}" ) ) )
			.ToArray();

		var seeds = new List<Name>[seedFiles.Length];
		Sandbox.Utility.Parallel.For( 0, seedFiles.Length, i =>
		{
			try
			{
				var literals = new List<string>();
				PathLiterals.Find( mount.FileSystem.ReadAllBytes( seedFiles[i] ), literals );
				seeds[i] = Existing( archives, literals );
			}
			catch ( Exception e )
			{
				Fail( seedFiles[i], e );
			}
		} );

		foreach ( var names in seeds )
		{
			if ( names is not null ) Accept( names );
		}

		while ( frontier.Count > 0 )
		{
			var current = frontier.ToArray();
			var found = new List<Name>[current.Length];
			frontier.Clear();

			Sandbox.Utility.Parallel.For( 0, current.Length, i =>
			{
				try
				{
					found[i] = References( archives, current[i] );
				}
				catch ( Exception e )
				{
					Fail( current[i], e );
				}
			} );

			foreach ( var names in found )
			{
				if ( names is not null ) Accept( names );
			}
		}

		return new Result( known.Values, failures, firstFailure );
	}

	/// <summary>
	/// The paths a resource refers to that exist in the archives.
	/// </summary>
	static List<Name> References( ArchiveSet archives, string path )
	{
		var hash = ResourcePath.Hash( path );

		if ( ScanContents.Contains( Extension( path ) ) )
		{
			var file = archives.ReadSegment( hash, 0 );
			if ( file is null ) return null;

			var literals = new List<string>();
			PathLiterals.Find( file, literals );
			if ( file.AsSpan().StartsWith( "CR2W"u8 ) ) literals.AddRange( Cr2wFile.ReadImports( file ).Select( i => i.Path ) );

			return Existing( archives, literals );
		}

		return Existing( archives, Imports( archives, hash ).Select( i => i.Path ) );
	}

	/// <summary>
	/// A CR2W import table, parsed from the head of the file. Tables rarely outgrow the head; when they do,
	/// read the whole first segment.
	/// </summary>
	static IReadOnlyList<RedImport> Imports( ArchiveSet archives, ulong hash )
	{
		var head = archives.ReadHead( hash );
		if ( head is null ) return [];

		try
		{
			return Cr2wFile.ReadImports( head );
		}
		catch ( EndOfStreamException )
		{
			return Cr2wFile.ReadImports( archives.ReadSegment( hash, 0 ) );
		}
	}

	/// <summary>
	/// The extension of a normalized depot path, with its dot; empty if it has none.
	/// </summary>
	public static string Extension( string path )
	{
		var dot = path.LastIndexOf( '.' );
		return dot > path.LastIndexOf( '\\' ) ? path[dot..] : "";
	}

	static List<Name> Existing( ArchiveSet archives, IEnumerable<string> paths )
	{
		var names = new List<Name>();
		foreach ( var path in paths )
		{
			if ( string.IsNullOrWhiteSpace( path ) ) continue;

			var normalized = ResourcePath.Normalize( path );
			var hash = ResourcePath.Hash( normalized );
			if ( archives.Contains( hash ) ) names.Add( new Name( hash, normalized ) );
		}

		return names;
	}
}
