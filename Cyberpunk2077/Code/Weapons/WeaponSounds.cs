namespace Cyberpunk2077;

/// <summary>
/// Plays the game's sound effects by Wwise event name. <see cref="SoundCatalog"/> registers an event's sounds as
/// sound/sfx/{first word}/{event}.opus, or numbered {event}_1, _2… when it has several, of which one is picked.
/// </summary>
internal static class WeaponSounds
{
	static readonly Dictionary<string, string[]> Files = new( StringComparer.Ordinal );

	public static void Play( string eventName, Vector3 position, float volume = 1 )
	{
		if ( Application.IsDedicatedServer || FilesOf( eventName ) is not { Length: > 0 } files ) return;
		if ( SoundFile.Load( files[Game.Random.Int( 0, files.Length - 1 )] ) is not { } file ) return;

		var handle = Sound.PlayFile( file, volume );
		if ( handle.IsValid() ) handle.Position = position;
	}

	static string[] FilesOf( string eventName )
	{
		if ( Files.TryGetValue( eventName, out var files ) ) return files;

		var folder = eventName.IndexOf( '_' ) is > 0 and var underscore ? eventName[..underscore] : "misc";
		var stem = $"sound/sfx/{folder}/{eventName}";
		files = Sandbox.Mounting.Directory.Get( GameMount.MountIdent )?.GetAll( ResourceType.Sound )
			.Where( s => s.RelativePath.StartsWith( stem, StringComparison.Ordinal ) && IsVariant( s.RelativePath.AsSpan( stem.Length ) ) )
			.Select( s => s.Path )
			.ToArray() ?? [];

		// Don't remember an empty lookup made before the game mounted
		if ( files.Length > 0 ) Files[eventName] = files;
		return files;
	}

	/// <summary>
	/// What follows an event's name in its sounds' paths: ".opus", or "_" and a number and ".opus".
	/// </summary>
	static bool IsVariant( ReadOnlySpan<char> rest )
	{
		if ( rest.SequenceEqual( ".opus" ) ) return true;
		if ( rest.Length < 7 || rest[0] != '_' || !rest.EndsWith( ".opus" ) ) return false;

		foreach ( var c in rest[1..^5] )
			if ( !char.IsAsciiDigit( c ) ) return false;

		return true;
	}
}
