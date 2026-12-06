using Sandbox;
using Sandbox.Npcs;
using Sandbox.Npcs.Schedules;
using Sandbox.Npcs.Tasks;

namespace UnrealEngine2.Postal2.Npcs;

public sealed partial class MountedPawn
{
	public record struct ReportLines( VoiceLine[] Snicker, VoiceLine[] Killer, VoiceLine[] Shooter );
	[Property] public ReportLines Report { get; set; }

	void SeekPolice( GameObject attacker )
	{
		if ( Report.Snicker is { Length: > 0 } snickers )
			PlayVoice( Game.Random.FromArray( snickers ).Path, false, interrupt: true );

		foreach ( var obj in Scene.FindInPhysics( new Sphere( WorldPosition, 2048 * Units.InchesPerUnit ) ) )
		{
			if ( obj.GetComponentInParent<MountedPawn>() is not { Police: true, PlayerIsFriend: false, Health: > 0 } officer || officer == this ) continue;
			var report = GetSchedule<ReportDangerSchedule>();
			report.Officer = officer;
			report.Attacker = attacker;
			report.Position = attacker.WorldPosition;
			observation = report;
			return;
		}
		danger = attacker;
	}

	sealed class ReportDangerSchedule : BaseSchedule
	{
		public MountedPawn Officer;
		public GameObject Attacker;
		public Vector3 Position;
		public override int Priority => SchedulePriorities.Survival;
		protected override bool ShouldCancel() => !Officer.IsValid() || Officer.Health <= 0;

		protected override void OnStart()
		{
			if ( ShouldCancel() ) return;
			Npc.Animation.SetLookTarget( Officer.GameObject );
			AddTask( new MoveToTask( Officer.GameObject, 256 * Units.InchesPerUnit ) { Speed = Npc.Movement.RunSpeed } );
			AddTask( new ReportTask( this ) );
		}

		protected override void OnEnd() => Npc.Animation.ClearLookTarget();

		sealed class ReportTask( ReportDangerSchedule report ) : WaitTask( 0.5f )
		{
			protected override void OnStart()
			{
				base.OnStart();
				Npc.Animation.SetLookTarget( report.Position );
			}

			protected override void OnEnd()
			{
				if ( Status != TaskResult.Success || !report.Officer.IsValid() || report.Officer.Health <= 0 ) return;
				var pawn = (MountedPawn)Npc;
				var lines = IsLiveTarget( report.Attacker ) ? pawn.Report.Killer : pawn.Report.Shooter;
				var line = lines is { Length: > 0 } ? Game.Random.FromArray( lines ) : default;
				pawn.PlayGesture( "s_angry" );
				if ( line.Path is not null ) pawn.PlayVoice( line.Path, false, interrupt: true );

				var officer = report.Officer;
				if ( !officer.opponent.IsValid() && !(officer.ActiveSchedule?.Priority >= SchedulePriorities.Combat) )
				{
					var listen = officer.GetSchedule<HearReportSchedule>();
					listen.Witness = pawn.GameObject;
					listen.TargetPosition = report.Position;
					listen.Duration = line.Duration;
					officer.observation = listen;
					officer.EndCurrentSchedule();
				}
				report.AddTask( new WaitTask( line.Duration + 1.5f ) );
				report.AddTask( new MoveToTask( report.Position, pawn.SafeDistance ) { Speed = pawn.Movement.RunSpeed } );
			}
		}
	}

	sealed class HearReportSchedule : InvestigateSchedule
	{
		public GameObject Witness;
		public float Duration;
		public override int Priority => SchedulePriorities.Alert;

		protected override void OnStart()
		{
			var pawn = (MountedPawn)Npc;
			Npc.Movement.Stop();
			if ( Witness.IsValid() ) Npc.Animation.SetLookTarget( Witness );
			AddTask( new WaitTask( Duration ) );
			if ( pawn.Commands.Investigate is { Length: > 0 } lines )
				AddTask( new VoiceLineTask( Game.Random.FromArray( lines ) ) );
			Speed = pawn.Movement.RunSpeed;
			base.OnStart();
		}
	}
}
