namespace Cyberpunk2077;

/// <summary>
/// A registered material. Converts through the mount's shared cache, so it's the same material meshes use.
/// </summary>
internal sealed class MaterialLoader( string depotPath ) : ResourceLoader<GameMount>
{
	protected override object Load() => Host.GetMaterial( depotPath );
}
