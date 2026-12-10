using Sandbox;
using Sandbox.Mounting;
using System;
using System.Collections.Generic;
using UnrealEngine4.Formats;

namespace UnrealEngine4.Base;

public abstract partial class UnrealGameMount
{
	readonly Dictionary<string, Texture> textures = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>
	/// The texture at an object path, or null if there is none or its format can't be shown.
	/// Loaded once, however many materials use it.
	/// </summary>
	internal Texture LoadTexture( string path )
	{
		if ( path is null ) return null;
		lock ( textures )
		{
			if ( textures.TryGetValue( path, out var loaded ) ) return loaded;
		}

		Texture texture = null;
		if ( Content.Find( path ) is { Class: "Texture2D" } export ) texture = CreateTexture( new UnrealTexture( export ), $"{ResourcePath( path )}.vtex" );
		lock ( textures )
		{
			if ( textures.TryGetValue( path, out var loaded ) ) return loaded;
			return textures[path] = texture;
		}
	}

	/// <summary>
	/// Whether Unreal reads the texture at an object path as sRGB.
	/// </summary>
	internal bool IsSrgb( string path ) => Content.Find( path ) is { } export && new UnrealTexture( export ).Srgb;

	Texture CreateTexture( UnrealTexture source, string name, int columns = 1, int rows = 1 )
	{
		if ( source.Mips.Length == 0 || FormatOf( source.Format ) is not { } format ) return null;

		// The largest mips are left out of a texture bigger than the mount loads.
		int first = 0;
		while ( first < source.Mips.Length - 1 && Math.Max( source.Mips[first].Width, source.Mips[first].Height ) > MaxTextureSize ) first++;
		int size = 0;
		for ( int i = first; i < source.Mips.Length; i++ ) size += source.Mips[i].Size;
		var data = new byte[size];
		int offset = 0;
		// The engine takes a texture's mips from the smallest up; Unreal keeps them from the largest down.
		for ( int i = source.Mips.Length - 1; i >= first; i-- )
		{
			source.Read( source.Mips[i] ).CopyTo( data.AsSpan( offset ) );
			offset += source.Mips[i].Size;
		}

		var builder = new Texture2DBuilder().WithName( name ).WithSize( source.Mips[first].Width, source.Mips[first].Height )
			.WithFormat( format ).WithMips( source.Mips.Length - first ).WithData( data ).WithStaticUsage();
		if ( columns * rows > 1 )
		{
			// A sheet of frames, read across each row and then down.
			var frames = new Rect[columns * rows];
			for ( int i = 0; i < frames.Length; i++ ) frames[i] = new Rect( (i % columns) / (float)columns, (i / columns) / (float)rows, 1f / columns, 1f / rows );
			builder = builder.AddSequence( frames, frames.Length, false );
		}
		return builder.Finish();
	}

	/// <summary>
	/// Whether a texture's format keeps an alpha channel.
	/// </summary>
	bool HasAlpha( string path )
	{
		try
		{
			if ( Content.Find( path ) is not { } export ) return false;
			var texture = new UnrealTexture( export );
			if ( texture.Format is "PF_DXT5" or "PF_B8G8R8A8" or "PF_FloatRGBA" ) return true;
			return texture.Format == "PF_DXT1" && CutOut( texture );
		}
		catch ( Exception )
		{
			return false;
		}
	}

	/// <summary>
	/// Whether a DXT1 texture cuts holes: the format has no alpha channel, but a block whose first colour is no
	/// greater than its second keeps its fourth index for a texel that is not there. A small mip says as much as
	/// the whole picture.
	/// </summary>
	static bool CutOut( UnrealTexture texture )
	{
		var mip = texture.Mips[^1];
		foreach ( var candidate in texture.Mips )
			if ( Math.Min( candidate.Width, candidate.Height ) >= 32 ) mip = candidate;
		var data = texture.Read( mip );
		for ( int block = 0; block + 8 <= data.Length; block += 8 )
		{
			if ( BitConverter.ToUInt16( data.Slice( block, 2 ) ) > BitConverter.ToUInt16( data.Slice( block + 2, 2 ) ) ) continue;
			uint indices = BitConverter.ToUInt32( data.Slice( block + 4, 4 ) );
			for ( int texel = 0; texel < 16; texel++ )
				if ( ((indices >> (texel * 2)) & 3) == 3 ) return true;
		}
		return false;
	}

	static ImageFormat? FormatOf( string format ) => format switch
	{
		"PF_DXT1" => ImageFormat.DXT1,
		"PF_DXT5" => ImageFormat.DXT5,
		"PF_BC4" => ImageFormat.ATI1N,
		"PF_BC5" => ImageFormat.ATI2N,
		"PF_B8G8R8A8" => ImageFormat.BGRA8888,
		"PF_G8" => ImageFormat.I8,
		"PF_FloatRGBA" => ImageFormat.RGBA16161616F,
		_ => null
	};

	sealed class TextureLoader( string source ) : ResourceLoader<UnrealGameMount>
	{
		protected override object Load() => Host.LoadTexture( source );
	}
}
