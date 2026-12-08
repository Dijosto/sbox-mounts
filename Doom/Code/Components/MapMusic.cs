namespace Doom;

public sealed class MapMusic : Component
{
	[Property] public string Track { get; set; }
	private SoundHandle playback;

	protected override void OnStart()
	{
		if ( Application.IsHeadless || Track is null || SoundFile.Load( Track ) is not { } file ) return;
		playback = Sound.PlayFile( file );
		if ( playback is null ) return;
		playback.SpacialBlend = 0;
		playback.ReverbEnabled = false;
		playback.DistanceAttenuation = false;
		playback.TargetMixer = Sandbox.Audio.Mixer.FindMixerByName( "Music" ) ?? Sandbox.Audio.Mixer.Default;
	}

	protected override void OnDisabled() => playback?.Stop();
}
