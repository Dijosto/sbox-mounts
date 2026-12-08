using Doom.Wad;

namespace Doom;

internal sealed class MusicLoader( Lump track, bool ogg ) : ResourceLoader<GameMount>
{
	protected override object Load()
	{
		var data = track.ReadAllBytes();
		var options = new SoundFile.LoadOptions { Loop = true };
		return ogg ? SoundFile.FromOgg( Path, data, options ) : SoundFile.FromWav( Path, data, options );
	}
}
