using Sandbox;
using Sandbox.Npcs.Schedules;
using Sandbox.Npcs.Tasks;

namespace UnrealEngine2.Postal2.Npcs;

public sealed partial class MountedPawn
{
	[Property] public VoiceLine[] ApplauseLines { get; set; }
	[Property] public string ClappingSound { get; set; }
	[Property] public float ApplauseDuration { get; set; }
	[Sync( SyncFlags.FromHost ), Change( nameof( OnClappingChanged ) )] bool Clapping { get; set; }
	SoundHandle clapping;

	void OnClappingChanged( bool previous, bool active )
	{
		clapping?.Stop();
		if ( !active || Application.IsDedicatedServer || ClappingSound is null || SoundFile.Load( $"{ClappingSound}/loop.vsnd" ) is not { } sound ) return;
		clapping = Sound.PlayFile( sound );
		if ( !clapping.IsValid() ) return;
		clapping.Position = WorldPosition;
		clapping.Parent = GameObject;
		clapping.FollowParent = true;
	}

	void IDamageable.IEvents.OnDied( IDamageable.DeathEvent death )
	{
		if ( !Networking.IsHost || Health <= 0 || Police || Animal || ActiveSchedule is not WatchNoiseSchedule watch
			|| watch.Victim != death.Victim || !death.Victim.IsValid() || !CanWitness( death.Victim ) ) return;
		float roll = Game.Random.Float();
		if ( roll >= 0.6f ) return;
		var reaction = GetSchedule<WatchDeathSchedule>();
		reaction.Position = death.Victim.WorldPosition;
		reaction.Applaud = roll >= 0.3f;
		EndCurrentSchedule();
		observation = reaction;
	}

	sealed class WatchDeathSchedule : BaseSchedule
	{
		public Vector3 Position;
		public bool Applaud;
		public override int Priority => SchedulePriorities.Alert;
		protected override void OnStart()
		{
			var pawn = (MountedPawn)Npc;
			Npc.Movement.Stop();
			Npc.Animation.SetLookTarget( Position );
			if ( !Applaud )
			{
				if ( pawn.GestureReply( true ) is { } laugh ) AddTask( laugh );
				return;
			}

			if ( pawn.ApplauseDuration > 0 )
			{
				pawn.PlayGesture( "s_applause" );
				pawn.Clapping = true;
			}
			AddTask( new WaitTask( 0.1f ) );
			if ( pawn.ApplauseLines is { Length: > 0 } lines )
				AddTask( new VoiceLineTask( Game.Random.FromArray( lines ), pawn.ApplauseDuration > 0 ? pawn.ApplauseDuration - 0.1f : null ) );
			else if ( pawn.ApplauseDuration > 0.1f ) AddTask( new WaitTask( pawn.ApplauseDuration - 0.1f ) );
		}

		protected override void OnEnd()
		{
			var pawn = (MountedPawn)Npc;
			if ( pawn.Clapping )
			{
				pawn.Clapping = false;
				pawn.PlayGesture( "gesture_end" );
			}
			Npc.Animation.ClearLookTarget();
		}
	}
}
