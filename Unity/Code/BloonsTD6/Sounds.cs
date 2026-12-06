using Sandbox;
using System;

namespace Unity.BloonsTD6;

/// <summary>
/// The game's own sounds for what happens to bloons, each a few takes to pick from.
/// </summary>
internal static class Sounds
{
	public static readonly string[] Pop = ["Pop01", "Pop02", "Pop03", "Pop04"];
	public static readonly string[] CeramicHit = ["HitCeramic01", "HitCeramic02", "HitCeramic03", "HitCeramic04"];
	public static readonly string[] CeramicDestroyed = ["CeramicDestroyed01", "CeramicDestroyed02", "CeramicDestroyed04"];
	public static readonly string[] BlimpHit = ["HitMoab01", "HitMoab02", "HitMoab03", "HitMoab04"];
	public static readonly string[] BlimpDestroyed = ["MoabDestroyed01", "MoabDestroyed02", "MoabDestroyed03", "MoabDestroyed04"];
	public static readonly string[] Resisted = ["HitMetal01", "HitMetal02", "HitMetal03", "HitMetal04"];
	// What the game plays as cash is had.
	public static readonly string[] Cash = ["UIGetGold"];
	public static readonly string[] Explosion = ["Explosion01", "Explosion02", "Explosion03", "Explosion04", "Explosion05"];

	// Many bloons pop at once: only so many sounds start in a frame.
	const int MostAtOnce = 3;
	static float frame;
	static int started;

	public static void Play( string[] takes, Vector3 position ) => PlayFile( $"Assets/Sounds/{takes[Game.Random.Next( takes.Length )]}.wav", position );

	/// <summary>
	/// Plays the sound the game's data names by a GUID.
	/// </summary>
	public static void PlayAsset( string guid, Vector3 position )
	{
		if ( BloonsTD6Mount.AssetOf( guid ) is { } path ) PlayFile( path, position );
	}

	static void PlayFile( string path, Vector3 position )
	{
		if ( Application.IsHeadless ) return;
		float now = Time.Now;
		if ( now != frame ) (frame, started) = (now, 0);
		if ( ++started > MostAtOnce ) return;

		var file = SoundFile.Load( $"mount://{BloonsTD6Mount.MountIdent}/{path}.vsnd" );
		if ( file is null ) return;
		var handle = Sound.PlayFile( file );
		if ( handle is not null ) handle.Position = position;
	}
}
