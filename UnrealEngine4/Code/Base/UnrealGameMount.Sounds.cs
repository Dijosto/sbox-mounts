using Sandbox;
using Sandbox.Mounting;
using System;
using System.Collections.Generic;
using UnrealEngine4.Formats;

namespace UnrealEngine4.Base;

public abstract partial class UnrealGameMount
{
	WwiseBanks banks;

	/// <summary>
	/// The folder of the voice banks to mount, of those the game ships one of to a language.
	/// </summary>
	protected virtual string VoiceLanguage => "English(US)";

	/// <summary>
	/// Lists what each Wwise event plays: a sound to each it may pick, and a sound event that picks among them.
	/// </summary>
	void AddSounds( MountContext context, List<(string Name, string Path)> events )
	{
		if ( events.Count == 0 ) return;
		banks = new WwiseBanks( Content );
		string folder = $"{ProjectName}/Content/WwiseAudio/Windows/";
		foreach ( var file in Content.Files )
		{
			if ( !file.StartsWith( folder, StringComparison.OrdinalIgnoreCase ) || !file.EndsWith( ".bnk", StringComparison.OrdinalIgnoreCase ) ) continue;
			string within = file[folder.Length..];
			int slash = within.IndexOf( '/' );
			if ( slash >= 0 && !within[..slash].Equals( VoiceLanguage, StringComparison.OrdinalIgnoreCase ) ) continue;
			try
			{
				banks.Add( file );
			}
			catch ( Exception e )
			{
				Log.Warning( $"{Ident}: sound bank {within}: {e.Message}" );
			}
		}
		banks.Finish();

		foreach ( var (name, path) in events )
		{
			var sounds = banks.Sounds( name );
			if ( sounds.Count == 0 ) continue;
			var files = new string[sounds.Count];
			for ( int i = 0; i < sounds.Count; i++ )
			{
				files[i] = i == 0 ? path : $"{path}_{i + 1}";
				context.Add( ResourceType.Sound, files[i], new SoundLoader( sounds[i] ) );
			}
			context.Add( ResourceType.GameResource, $"{path}.sound", new SoundEventLoader( files ) );
		}
	}

	sealed class SoundLoader( WwiseBanks.Sound sound ) : ResourceLoader<UnrealGameMount>
	{
		protected override object Load()
		{
			if ( Host.banks?.Find( sound.Source ) is not { } media ) return null;
			var ogg = WwiseVorbis.ToOgg( Host.banks.Read( media ), WwiseCodebooks.Library );
			return ogg is null ? null : SoundFile.FromOgg( Path, ogg, new SoundFile.LoadOptions { Loop = sound.Loop } );
		}
	}

	sealed class SoundEventLoader( string[] files ) : ResourceLoader<UnrealGameMount>
	{
		protected override object Load()
		{
			var made = new SoundEvent { Pitch = 1, Volume = 1 };
			if ( Application.IsHeadless ) return made;
			var sounds = new List<SoundFile>();
			foreach ( string file in files )
				if ( SoundFile.Load( $"mount://{Host.Ident}/{file}.vsnd" ) is { } sound ) sounds.Add( sound );
			made.Sounds = sounds;
			return made;
		}
	}
}
