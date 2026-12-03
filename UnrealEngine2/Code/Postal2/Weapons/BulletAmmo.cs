using Sandbox;

namespace UnrealEngine2.Postal2;

public sealed class BulletAmmo : BaseAmmoResource
{
	[Property] public GameObject PropSparks { get; set; }
	[Property] public SoundFile[] Ricochets { get; set; }

	internal void HitProp( Vector3 position, Vector3 normal )
	{
		PropSparks.Clone( position, Rotation.LookAt( normal ) );
		var sample = Game.Random.FromArray( Ricochets );
		if ( Sound.PlayFile( sample, 1, Game.Random.Float( 0.96f, 1.04f ) ) is { } handle && handle.IsValid() )
			handle.Position = position;
	}
}
