using Sandbox;
using Sandbox.Mounting;
using System.Collections.Generic;
using Unity.Formats;

namespace Unity.Base;

public abstract partial class UnityGameMount
{
	readonly Dictionary<UnityAsset, Texture> textures = [];

	/// <summary>
	/// The texture an object describes, or null if it has no image. Loaded once, however many materials use it.
	/// </summary>
	internal Texture LoadTexture( UnityAsset asset, string name = null )
	{
		if ( asset.ClassId != ClassId.Texture2D ) return null;
		lock ( textures )
		{
			if ( textures.TryGetValue( asset, out var loaded ) ) return loaded;
		}

		var source = UnityTexture.Read( asset );
		Texture texture = null;
		if ( source.Width > 0 && source.Height > 0 )
		{
			var builder = Texture.Create( source.Width, source.Height, FormatOf( source ) ).WithName( name ?? $"unity/{asset.Key}" ).WithData( source.Data );
			if ( source.MipCount > 1 ) builder = builder.WithMips( source.MipCount );
			texture = builder.Finish();
		}

		lock ( textures )
		{
			if ( textures.TryGetValue( asset, out var loaded ) ) return loaded;
			return textures[asset] = texture;
		}
	}

	static ImageFormat FormatOf( UnityTexture source ) => source.Format switch
	{
		UnityTexture.Encoding.Dxt1 => ImageFormat.DXT1,
		UnityTexture.Encoding.Dxt5 => ImageFormat.DXT5,
		_ => ImageFormat.RGBA8888
	};

	sealed class TextureLoader( UnityAsset asset ) : ResourceLoader<UnityGameMount>
	{
		protected override object Load() => Host.LoadTexture( asset, Path );
	}
}
