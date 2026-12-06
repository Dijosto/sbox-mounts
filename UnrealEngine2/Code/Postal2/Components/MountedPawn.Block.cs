using Sandbox;
using Sandbox.Npcs;
using Sandbox.Npcs.Schedules;
using Sandbox.Npcs.Tasks;

namespace UnrealEngine2.Postal2.Npcs;

public sealed partial class MountedPawn
{
	[Property] public float BlockChance { get; set; }
	[Property] public float BlockTime { get; set; }
	[Property] public float BlockClipDuration { get; set; }
	TimeUntil blockingUntil;
	[Sync( SyncFlags.FromHost ), Change( nameof( OnGuardChanged ) )] bool Guarding { get; set; }
	void OnGuardChanged( bool previous, bool current ) => Renderer?.Animation.Parameters.TrySet( "s_block", current );

	bool FacesSwing( GameObject attacker ) => attacker.IsValid()
		&& WorldRotation.Forward.Dot( (attacker.WorldPosition - WorldPosition).WithZ( 0 ).Normal ) > 0.05f;

	internal void NoticeSwing( GameObject attacker, Vector3 center )
	{
		if ( Health <= 0 || BlockChance <= 0 || attacker == GameObject || Crouching || Burning.IsValid()
			|| !IsLiveTarget( attacker ) || !FacesSwing( attacker ) || SameGang( attacker.GetComponent<MountedPawn>() )
			|| (PlayerIsFriend && attacker.GetComponent<PlayerController>().IsValid()) || ActiveSchedule is KickBodySchedule
			|| GetComponent<BaseNpcInventory>()?.ActiveItem is not Weapons.Weapon { CanBlockMelee: true, Violent: true }
			|| Game.Random.Float() >= BlockChance ) return;

		var midpoint = WorldPosition + Vector3.Up * (GetComponent<NavMeshAgent>().Height * 0.5f);
		var sight = Scene.Trace.Ray( center, midpoint ).IgnoreGameObjectHierarchy( attacker ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger" ).Run();
		if ( sight.Hit || sight.StartedSolid ) return;

		opponent = attacker;
		blockingUntil = System.MathF.Min( BlockClipDuration, Game.Random.Float( BlockTime, 2 * BlockTime ) );
		if ( ActiveSchedule is not BlockMeleeSchedule ) EndCurrentSchedule();
	}

	bool BlocksSwing( DamageInfo info ) => blockingUntil > 0 && info.Tags.Has( "melee" ) && FacesSwing( info.Attacker )
		&& info.Weapon?.GetComponent<Weapons.MeleeWeapon>() is { SwingAlertRadius: > 0 };

	sealed class BlockMeleeSchedule : BaseSchedule
	{
		public override int Priority => SchedulePriorities.Survival;
		protected override void OnStart()
		{
			var pawn = (MountedPawn)Npc;
			pawn.Guarding = true;
			AddTask( new HoldGuardTask( pawn.BlockClipDuration ) );
		}

		sealed class HoldGuardTask( float clipDuration ) : WaitTask( clipDuration )
		{
			protected override TaskResult OnUpdate() => ((MountedPawn)Npc).blockingUntil > 0 ? base.OnUpdate() : TaskResult.Success;
		}

		protected override void OnEnd()
		{
			var pawn = (MountedPawn)Npc;
			pawn.blockingUntil = 0;
			pawn.Guarding = false;
		}
	}
}
