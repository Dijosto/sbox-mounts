namespace Cyberpunk2077;

/// <summary>
/// What a sound effect event plays: a sound, or several cues, either all at once (the layers of a blend container, or
/// an event's play actions) or one of them (a random, sequence or switch container).
/// </summary>
internal sealed record SoundCue( ResourceLoader Sound, SoundCue[] Children = null, bool Layered = false )
{
	/// <summary>
	/// The sounds one play of this cue starts.
	/// </summary>
	public void Pick( List<ResourceLoader> sounds )
	{
		if ( Sound is not null )
			sounds.Add( Sound );
		else if ( Layered )
			foreach ( var child in Children ) child.Pick( sounds );
		else
			Children[Game.Random.Int( 0, Children.Length - 1 )].Pick( sounds );
	}
}
