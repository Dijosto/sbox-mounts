namespace Cyberpunk2077;

public sealed partial class GameMount : BaseGameMount
{
	const long AppId = 1091500;

	/// <summary>
	/// Archive folders in load order. Phantom Liberty's archives override the base game's.
	/// </summary>
	static readonly string[] ArchiveDirectories = ["archive/pc/content", "archive/pc/ep1"];

	internal const string MountIdent = "cyberpunk2077";

	public override string Ident => MountIdent;
	public override string Title => "Cyberpunk 2077";
	public override long? SteamAppId => AppId;

	/// <summary>
	/// Read-only filesystem rooted at the game's install directory.
	/// </summary>
	internal BaseFileSystem FileSystem { get; private set; }

	internal ArchiveSet Archives { get; private set; }

	/// <summary>
	/// Every Night City sector the streamed scene can load, set while mounting.
	/// </summary>
	internal IReadOnlyList<WorldSector> WorldSectors { get; set; } = [];

	/// <summary>
	/// What each named sound effect event plays, by event name, set while mounting.
	/// </summary>
	internal IReadOnlyDictionary<string, SoundCue> SoundEvents { get; set; } = new Dictionary<string, SoundCue>();

	protected override void Initialize( InitializeContext context )
	{
		FileSystem = context.IsAppInstalled( AppId ) ? context.GetFileSystem( AppId ) : null;
		IsInstalled = FileSystem?.DirectoryExists( ArchiveDirectories[0] ) == true;
	}

	protected override Task Mount( MountContext context )
	{
		if ( FileSystem is null )
		{
			context.AddError( "Cyberpunk 2077's install folder isn't available." );
			return Task.CompletedTask;
		}

		// A load still running when the previous mount shut down may have cached a failure since
		ClearAssetCache();

		var errors = new List<string>();
		var archives = ArchiveDirectories
			.Where( FileSystem.DirectoryExists )
			.SelectMany( dir => FileSystem.FindFile( dir, "*.archive" ).Order( StringComparer.OrdinalIgnoreCase ).Select( file => $"{dir}/{file}" ) );

		Archives = ArchiveSet.Open( FileSystem, archives, errors.Add );

		foreach ( var error in errors )
			context.AddError( error );

		if ( Archives.Count == 0 )
		{
			context.AddError( "No Cyberpunk 2077 archives could be read." );
			return Task.CompletedTask;
		}

		RegisterResources( context );

		IsMounted = true;
		return Task.CompletedTask;
	}

	/// <remarks>
	/// <see cref="FileSystem"/> belongs to the install found by <see cref="Initialize"/> and stays, since the engine can
	/// mount again without initializing first.
	/// </remarks>
	protected override void Shutdown()
	{
		// Detach first, so loads that start now find nothing instead of a disposed archive
		var archives = Archives;
		Archives = null;
		WorldSectors = [];
		SoundEvents = new Dictionary<string, SoundCue>();
		ClearAssetCache();
		archives?.Dispose();
	}
}
