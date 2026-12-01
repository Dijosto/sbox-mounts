namespace Cyberpunk2077;

/// <summary>
/// A registered mesh. Converts through the mount's shared cache, so it's the same model world scenes use.
/// </summary>
internal sealed class ModelLoader( string depotPath ) : ResourceLoader<GameMount>
{
	protected override object Load() => Host.GetModel( depotPath );
}
