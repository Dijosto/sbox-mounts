namespace Cyberpunk2077;

/// <summary>
/// A registered texture. Converts through the mount's shared cache, so it's the same texture materials use.
/// </summary>
internal sealed class TextureLoader( string depotPath ) : ResourceLoader<GameMount>
{
	protected override object Load() => Host.GetTexture( depotPath );
}
