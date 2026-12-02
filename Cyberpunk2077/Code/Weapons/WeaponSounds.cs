namespace Cyberpunk2077;

/// <summary>
/// Plays the game's sound effects by Wwise event name, with every layer the event starts (<see cref="SoundCue"/>).
/// </summary>
internal static class WeaponSounds
{
	static readonly List<ResourceLoader> Picked = [];

	/// <param name="position">Where the sound comes from, or null for sounds the listener makes, which aren't
	/// spatialized: a weapon is too close to the camera in first person to place, and its muzzle can poke into walls.</param>
	public static void Play( string eventName, Vector3? position, float volume = 1 )
	{
		if ( Application.IsDedicatedServer || eventName is null ) return;
		if ( Sandbox.Mounting.Directory.Get( GameMount.MountIdent ) is not GameMount mount || !mount.SoundEvents.TryGetValue( eventName, out var cue ) ) return;

		Picked.Clear();
		cue.Pick( Picked );

		foreach ( var sound in Picked )
		{
			if ( SoundFile.Load( sound.Path ) is not { } file ) continue;

			var handle = Sound.PlayFile( file, volume );
			if ( !handle.IsValid() ) continue;

			if ( position is { } at ) handle.Position = at;
			else handle.ListenLocal = true;
		}
	}
}
