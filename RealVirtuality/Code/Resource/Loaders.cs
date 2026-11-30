namespace RealVirtuality;

/// <summary>
/// A PAA or PAC image.
/// </summary>
internal sealed class TextureLoader( string texturePath ) : ResourceLoader<RvGameMount>
{
	protected override object Load() => Host.TextureFor( texturePath );

	/// <summary>
	/// The same texture uploaded only to read its pixels back, kept out of the mount's image cache.
	/// The caller disposes it. Null when the texture isn't in an archive.
	/// </summary>
	internal static Texture Transient( RvGameMount host, string path )
	{
		if ( host.Find( path ) is null )
			return null;

		// Never hand a shared engine texture out for disposal.
		var texture = ObjectSurface.ReadTexture( host, path ).Texture;
		return texture == Texture.White ? null : texture;
	}
}

/// <summary>
/// A loose PNG, mostly interface artwork.
/// </summary>
internal sealed class PngLoader( ArchiveAsset asset ) : ResourceLoader<RvGameMount>
{
	protected override object Load()
	{
		using var bitmap = Bitmap.CreateFromBytes( asset.Read() );
		return bitmap.ToTexture();
	}
}

internal sealed class OggLoader( ArchiveAsset asset ) : ResourceLoader<RvGameMount>
{
	protected override object Load() => SoundFile.FromOgg( Path, asset.Read() );
}

/// <summary>
/// The engine's own sample format: raw or delta-compressed PCM.
/// </summary>
internal sealed class WssLoader( ArchiveAsset asset ) : ResourceLoader<RvGameMount>
{
	protected override object Load()
	{
		var sound = WssSound.Decode( asset.Read(), Path );
		var options = new SoundFile.PcmOptions { Channels = sound.Channels, Rate = sound.Rate, Bits = sound.Bits };
		return SoundFile.FromPcm( Path, sound.Pcm, options );
	}
}

/// <summary>
/// A config sound sample as a positioned sound event. Several files play as random variations.
/// </summary>
internal sealed class SoundEventLoader( string[] paths, float volume, float pitch, float metres ) : ResourceLoader<RvGameMount>
{
	protected override object Load() => new SoundEvent
	{
		Sounds = paths.Select( path => SoundFile.Load( $"mount://{Host.Ident}/{path}.vsnd" ) ).ToList(),
		Volume = volume,
		Pitch = pitch,
		Distance = metres * RvUtility.Inches
	};
}
