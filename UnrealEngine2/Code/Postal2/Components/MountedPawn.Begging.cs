using Sandbox;
using Sandbox.Npcs;
using Sandbox.Npcs.Schedules;
using Sandbox.Npcs.Tasks;

namespace UnrealEngine2.Postal2.Npcs;

public sealed partial class MountedPawn
{
	[Property] public float BegChance { get; set; }
	[Property] public VoiceLine[] Pleas { get; set; }
	[Property] public VoiceLine[] Crying { get; set; }
	[Property] public VoiceLine[] FrightenedApologies { get; set; }

	[Sync( SyncFlags.FromHost ), Change( nameof( OnBeggingChanged ) )] bool Begging { get; set; }
	void OnBeggingChanged( bool before, bool after ) => Renderer?.Animation.Parameters.TrySet( "begging", after );

	sealed class BegSchedule : BaseSchedule
	{
		public GameObject Attacker;
		bool hasBegged;
		public override int Priority => SchedulePriorities.Survival;
		protected override bool ShouldCancel() => !IsLiveTarget( Attacker );

		protected override void OnStart()
		{
			var pawn = (MountedPawn)Npc;
			pawn.Movement.Stop();
			pawn.Begging = true;
			pawn.Animation.SetLookTarget( Attacker );
			if ( hasBegged && pawn.FrightenedApologies is { Length: > 0 } lines )
				AddTask( new VoiceLineTask( Game.Random.FromArray( lines ) ) );
			hasBegged = true;
			AddTask( new PleadTask( Attacker ) );
		}

		protected override void OnEnd()
		{
			var pawn = (MountedPawn)Npc;
			pawn.Begging = false;
			pawn.PlayGesture( "gesture_end" );
			pawn.Animation.ClearLookTarget();
		}
	}

	sealed class PleadTask( GameObject attacker ) : BaseTask
	{
		TimeUntil nextLine;
		int pleas;

		protected override TaskResult OnUpdate()
		{
			if ( nextLine > 0 ) return TaskResult.Running;
			var pawn = (MountedPawn)Npc;
			var forward = attacker.GetComponent<PlayerController>()?.EyeTransform.Rotation.Forward ?? attacker.WorldRotation.Forward;
			if ( pleas > Game.Random.Float( 0, 10 ) && (attacker.GetComponent<BaseInventoryComponent>()?.ActiveItem is not BaseCombatWeapon
				or Weapons.Weapon { Violent: false } || forward.Dot( (pawn.WorldPosition - attacker.WorldPosition).Normal ) < 0 || !pawn.HasLineOfSight( attacker )) )
			{
				pawn.danger = attacker;
				return TaskResult.Success;
			}

			bool plead = Game.Random.Float() <= 0.7f;
			if ( plead )
			{
				pleas++;
				pawn.PlayGesture( Game.Random.Int( 0, 1 ) == 0 ? "c_beg1" : "c_beg2" );
			}
			var lines = plead ? pawn.Pleas : pawn.Crying;
			var line = lines is { Length: > 0 } ? Game.Random.FromArray( lines ) : default;
			if ( line.Path is not null ) pawn.PlayVoice( line.Path, false, interrupt: true );
			nextLine = line.Duration + Game.Random.Float( 0, 2 );
			return TaskResult.Running;
		}
	}
}
