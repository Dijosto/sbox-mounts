using Sandbox;
using Sandbox.Mounting;
using System;
using System.Collections.Generic;
using UnrealEngine4.Formats;

namespace UnrealEngine4.Base;

public abstract partial class UnrealGameMount
{
	WwiseBanks banks;
	readonly Dictionary<string, (string Path, int Count, (float Least, float Most)? Repeat)> soundEvents = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>
	/// Where the mount lists the sound event of a Wwise event, given the event's object path; null if it plays nothing.
	/// </summary>
	internal string SoundEventUri( string eventPath )
	{
		if ( eventPath is null ) return null;
		return soundEvents.TryGetValue( eventPath[(eventPath.LastIndexOf( '.' ) + 1)..], out var found ) ? $"mount://{Ident}/{found.Path}.sound" : null;
	}

	/// <summary>
	/// Puts a sound in a world where one of its components plays a Wwise event: the birds and waterfalls of a level,
	/// and its music, which is heard the same wherever the listener stands.
	/// </summary>
	void PlaceSound( GameObject parent, UnrealLevel.Placed placed )
	{
		string name = placed.Properties.Object( "AkAudioEvent" ).Path is { } path ? path[(path.LastIndexOf( '.' ) + 1)..] : null;
		bool music = false;
		if ( name is null && placed.Owner?.String( "LevelMusicString" ) is { Length: > 0 } level )
		{
			name = $"{level}_music";
			music = true;
		}
		if ( name is null || !soundEvents.TryGetValue( name, out var found ) ) return;
		if ( GameResource.Load<SoundEvent>( $"mount://{Ident}/{found.Path}.sound" ) is not { } sound ) return;

		var point = Stand( parent, placed ).AddComponent<SoundPointComponent>();
		point.SoundEvent = sound;
		if ( music )
		{
			point.SoundOverride = true;
			point.Force2d = true;
		}
		if ( found.Repeat is { } repeat )
		{
			point.Repeat = true;
			point.MinRepeatTime = repeat.Least;
			point.MaxRepeatTime = repeat.Most;
		}
	}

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
			var sounds = banks.Sounds( name, out var repeat );
			if ( sounds.Count == 0 ) continue;
			soundEvents[name] = (path, sounds.Count, repeat);
			for ( int i = 0; i < sounds.Count; i++ ) context.Add( ResourceType.Sound, SoundPath( path, i ), new SoundLoader( sounds[i] ) );
			context.Add( ResourceType.GameResource, $"{path}.sound", new SoundEventLoader( path, sounds.Count ) );
		}
	}

	/// <summary>
	/// Where each sound of an event is listed: the first at the event's own path, the rest numbered after it.
	/// </summary>
	static string SoundPath( string path, int index ) => index == 0 ? path : $"{path}_{index + 1}";

	/// <summary>
	/// A sound event that picks among the sounds of a Wwise event.
	/// </summary>
	SoundEvent SoundEventOf( string path, int count )
	{
		var made = new SoundEvent { Pitch = 1, Volume = 1 };
		if ( Application.IsHeadless ) return made;
		var sounds = new List<SoundFile>();
		for ( int i = 0; i < count; i++ )
			if ( SoundFile.Load( $"mount://{Ident}/{SoundPath( path, i )}.vsnd" ) is { } sound ) sounds.Add( sound );
		made.Sounds = sounds;
		return made;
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

	sealed class SoundEventLoader( string path, int count ) : ResourceLoader<UnrealGameMount>
	{
		protected override object Load() => Host.SoundEventOf( path, count );
	}
}
