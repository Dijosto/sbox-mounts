namespace Doom;

internal static class MapAudio
{
	[Rpc.Broadcast( NetFlags.HostOnly )]
	internal static void PlayGlobal( SoundEvent sound )
	{
		if ( !Application.IsHeadless && sound is not null && Sound.Play( sound ) is { } handle )
			handle.SpacialBlend = 0;
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	internal static void Play( SoundEvent sound, Vector3 position )
	{
		if ( !Application.IsHeadless && sound is not null )
			Sound.Play( sound, position );
	}
}
