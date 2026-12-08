namespace Doom;

[Library]
internal static class MapAudio
{
	internal static void PlayGlobal( SoundEvent sound ) => Play( sound, null );

	internal static void Play( SoundEvent sound, Vector3? position )
	{
		if ( sound?.ResourcePath is { } path ) PlaySound( path, position );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	public static void PlaySound( string path, Vector3? position )
	{
		if ( Application.IsHeadless || GameResource.Load<SoundEvent>( path ) is not { } sound ) return;
		if ( position is { } point ) Sound.Play( sound, point );
		else if ( Sound.Play( sound ) is { } handle ) handle.SpacialBlend = 0;
	}
}
