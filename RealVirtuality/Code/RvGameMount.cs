using System.Collections.Concurrent;

namespace RealVirtuality;

/// <summary>
/// Shared implementation for Real Virtuality games. Every PBO under the game's addon roots is
/// indexed into one virtual file tree, the way the engine itself layers them: roots are added
/// in dependency order, and a later archive overrides the files of an earlier one.
/// </summary>
public abstract partial class RvGameMount : BaseGameMount
{
	internal abstract GameProfile Profile { get; }

	/// <summary>
	/// What the addon configs say about the mounted content.
	/// </summary>
	internal GameDefinitions Definitions { get; private set; } = new();

	readonly List<(BaseFileSystem Files, string Folder)> roots = [];
	readonly ConcurrentDictionary<string, ArchiveAsset> assets = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>
	/// Add this game's addon roots with <see cref="AddRoot"/>. Returns false when the game isn't usable.
	/// </summary>
	protected abstract bool Discover( InitializeContext context );

	protected override void Initialize( InitializeContext context )
	{
		roots.Clear();
		IsInstalled = Discover( context );
	}

	/// <summary>
	/// Add a folder of PBOs from an installed app. The dependency folder holds the engine's own
	/// archives, which the addons build on, so it is layered underneath.
	/// </summary>
	protected bool AddRoot( InitializeContext context, long app, string folder, string dependencyFolder = null )
	{
		var files = context.GetFileSystem( app );
		if ( files is null || !files.DirectoryExists( folder ) || !files.FindFile( folder, "*.pbo" ).Any() )
			return false;

		if ( dependencyFolder is not null && files.DirectoryExists( dependencyFolder ) )
			roots.Add( (files, dependencyFolder) );

		roots.Add( (files, folder) );
		return true;
	}

	internal ArchiveAsset Find( string path ) => assets.GetValueOrDefault( path.TrimStart( '/' ) );

	/// <summary>
	/// Like <see cref="Find"/>, but treats the zero-byte entries CorePatch leaves behind as missing.
	/// </summary>
	internal ArchiveAsset FindContent( string path ) => Find( path ) is { IsEmpty: false } asset ? asset : null;

	internal byte[] Read( string path ) => Find( path )?.Read() ?? throw new FileNotFoundException( path );

	protected override Task Mount( MountContext context )
	{
		ResetContent();

		var configs = IndexArchives();
		RegisterAssets( context );
		RegisterDefinitions( context, configs );
		RegisterWorlds( context );

		IsMounted = true;
		return Task.CompletedTask;
	}

	/// <summary>
	/// Drop everything read from the archives. The roots stay, so the game can be mounted again.
	/// </summary>
	protected override void Shutdown() => ResetContent();
}
