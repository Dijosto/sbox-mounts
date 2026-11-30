namespace Diesel;

public sealed partial class PaydayMount : BaseGameMount
{
	const long appId = 24240;
	public override string Ident => "payday";
	public override string Title => "PAYDAY: The Heist";
	public override long? SteamAppId => appId;

	BaseFileSystem fileSystem;
	internal BundleDatabase Database { get; private set; }
	MapMaterials browserMaterials;
	MapMaterials runtimeMaterials;
	internal MapMaterials BrowserMaterials => browserMaterials ??= PaydayMaterials.Create( Database, "browser", Ident );
	/// <summary>Materials for runtime geometry rebuilds, shared across maps.</summary>
	internal MapMaterials RuntimeMaterials => runtimeMaterials ??= PaydayMaterials.Create( Database, "runtime", Ident );
	/// <summary>Unit path for each unit IdString in the installed lookup.</summary>
	internal Dictionary<ulong, string> UnitNames { get; } = [];
	readonly List<string> animationPaths = [];
	/// <summary>Authored animation paths, usable below a browser character's /clips/ resource path.</summary>
	public IReadOnlyList<string> AnimationPaths => animationPaths;

	protected override void Initialize( InitializeContext context )
	{
		IsInstalled = false;
		IsMounted = false;
		fileSystem = null;
		if ( !context.IsAppInstalled( appId ) ) return;
		fileSystem = context.GetFileSystem( appId );
		IsInstalled = fileSystem?.FileExists( "assets/all.blb" ) == true;
	}

	protected override Task Mount( MountContext context )
	{
		IsMounted = false;
		if ( !IsInstalled || fileSystem is null ) return Task.CompletedTask;
		ClearCaches();
		Database = new BundleDatabase( path => fileSystem.OpenRead( path ),
			fileSystem.FindFile( "assets", "*_h.bundle", false ).Select( name => $"assets/{name}" ) );
		var (banks, levels) = IndexResources( context );
		RegisterSounds( context, banks, levels );
		RegisterWeapons( context );
		RegisterNpcs( context );
		RegisterDecals( context );
		IsMounted = true;
		return Task.CompletedTask;
	}

	protected override void Shutdown()
	{
		IsMounted = false;
		ClearCaches();
	}

	void ClearCaches()
	{
		ClearSounds();
		ClearEntities();
		ClearUnits();
		browserMaterials = null;
		runtimeMaterials = null;
		animationPaths.Clear();
		animationInfo.Clear();
		unitAnimationInfo.Clear();
		npcAnimationStates = null;
		effects.Clear(); effectAnchors.Clear(); debris.Clear();
		effectPixels.Clear(); effectSprites.Clear(); EffectTextures.Clear();
		effectModels.Clear();
		decalTextures.Clear(); environmentalDecals.Clear(); DecalCatalog = null;
		Database = null;
	}
}
