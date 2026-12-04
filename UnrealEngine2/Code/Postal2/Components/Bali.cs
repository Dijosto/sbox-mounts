using Sandbox;
using Sandbox.Npcs;

namespace UnrealEngine2.Postal2.Weapons;

public sealed class Bali : BloodMeleeWeapon
{
	[Property] public float AlternateDamage { get; set; }
	[Property] public float BackstabDamage { get; set; }
	[Property] public string BackstabSoundPath { get; set; }

	protected override void Hit( SceneTraceResult hit )
	{
		if ( hit.GameObject.GetComponentInParent<BaseNpc>() is not { Health: > 0 } npc || !IsFlesh( hit.Surface )
			|| !WithinBackstabAngle( Attacker.WorldRotation, npc.WorldRotation ) )
		{
			base.Hit( hit );
			return;
		}

		AdvanceBloodStage( hit );
		ShootBullet( hit, BackstabDamage, 0, ["melee", "slash"], hitboxTags: false );
		PlayBackstab( WorldPosition );
	}

	static bool WithinBackstabAngle( Rotation attacker, Rotation target )
	{
		// Retail compares yaw in 16-bit rotator units, including the 45-degree boundary.
		var delta = MathX.DeltaDegrees( attacker.Yaw(), target.Yaw() );
		return System.MathF.Abs( System.MathF.Round( delta * (65536f / 360f) ) ) <= 8192;
	}

	[Rpc.Broadcast( NetFlags.OwnerOnly )]
	void PlayBackstab( Vector3 position )
	{
		if ( Application.IsDedicatedServer || LoadSample( BackstabSoundPath ) is not { } sample ) return;
		var sound = Sound.PlayFile( sample, 1.5f, Game.Random.Float( 0.96f, 1.04f ) );
		if ( sound.IsValid() ) sound.Position = position;
	}

	protected override void ApplyHit( SceneTraceResult hit ) =>
		ShootBullet( hit, Alternate ? AlternateDamage : Damage, 0, ["melee", "slash"], hitboxTags: false );
}
