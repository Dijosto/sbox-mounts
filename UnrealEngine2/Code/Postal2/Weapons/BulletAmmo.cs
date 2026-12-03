using Sandbox;

namespace UnrealEngine2.Postal2;

public sealed class BulletAmmo : BaseAmmoResource
{
	public readonly record struct Chances( float Dirt, float Spark, float WallSound, float Ricochet );
	[Property] public GameObject PropSparks { get; set; }
	[Property] public GameObject Smoke { get; set; }
	[Property] public GameObject Dirt { get; set; }
	[Property] public GameObject WallSparks { get; set; }
	[Property] public SoundFile[] FleshSounds { get; set; }
	[Property] public SoundFile[] Ricochets { get; set; }
	[Property] public SoundFile[] WallSounds { get; set; }
	[Property] public Chances Probability { get; set; }
	[Property] public DecalDefinition BulletHole { get; set; }
	[Property] public float DecalLife { get; set; }
	[Property] public float DecalDepth { get; set; }

	internal void HitFlesh( Vector3 position )
	{
		if ( FleshSounds is { Length: > 0 } ) Play( FleshSounds, position );
	}

	internal void HitProp( Vector3 position, Vector3 normal )
	{
		if ( PropSparks is null )
		{
			HitWall( position, normal );
			return;
		}
		PropSparks.Clone( position, Rotation.LookAt( normal ) );
		Play( Ricochets, position );
	}

	internal void HitWall( Vector3 position, Vector3 normal )
	{
		var rotation = Rotation.LookAt( normal );
		Smoke.Clone( position, rotation );
		if ( Game.Random.Float() < Probability.Dirt ) Dirt.Clone( position, rotation );
		if ( WallSparks.IsValid() && Game.Random.Float() < Probability.Spark )
		{
			WallSparks.Clone( position, rotation );
			if ( Game.Random.Float() < Probability.Ricochet ) Play( Ricochets, position );
		}
		if ( Game.Random.Float() < Probability.WallSound ) Play( WallSounds, position );
		if ( Networking.IsActive ) return;

		var mark = new GameObject( false, "Bullet Hole" ) { NetworkMode = NetworkMode.Never, WorldPosition = position, WorldRotation = Rotation.LookAt( -normal ) * Rotation.FromRoll( Game.Random.Float( 0, 360 ) ) };
		var decal = mark.AddComponent<Decal>();
		decal.Decals = [BulletHole];
		decal.LifeTime = DecalLife;
		decal.Depth = DecalDepth;
		decal.Transient = true;
		mark.AddComponent<TemporaryEffect>();
		mark.Enabled = true;
	}

	static void Play( SoundFile[] sounds, Vector3 position )
	{
		if ( Sound.PlayFile( Game.Random.FromArray( sounds ), 1, Game.Random.Float( 0.96f, 1.04f ) ) is { } handle && handle.IsValid() )
			handle.Position = position;
	}
}
