using Sandbox;
using Sandbox.Mounting;
using System.Threading.Tasks;

namespace Cyberpunk2077;

public partial class GameMount : BaseGameMount
{
	const long AppId = 1091500;
	internal const string ArchiveDirectory = "archive/pc/content";

	public override string Ident => "cyberpunk2077";
	public override string Title => "Cyberpunk 2077";
	public override long? SteamAppId => AppId;

	internal BaseFileSystem FileSystem { get; private set; }

	protected override void Initialize( InitializeContext context )
	{
		FileSystem = context.IsAppInstalled( AppId ) ? context.GetFileSystem( AppId ) : null;
		IsInstalled = FileSystem?.DirectoryExists( ArchiveDirectory ) == true;
	}

	protected override Task Mount( MountContext context )
	{
		IsMounted = false;
		context.AddError( "Cyberpunk 2077 archive assets are not supported yet." );
		return Task.CompletedTask;
	}

	protected override void Shutdown()
	{
		FileSystem = null;
		IsMounted = false;
	}
}
