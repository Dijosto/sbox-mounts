using Sandbox;
using Sandbox.Npcs.Schedules;
using Sandbox.Npcs.Tasks;

namespace UnrealEngine2.Postal2.Npcs;

public sealed partial class MountedPawn
{
	public sealed record RearUpReaction( string Gesture, float Duration, string Trumpet, float AlarmRange, float StompDuration, float GoreDuration );
	[Property] public bool ResistsCharge { get; set; }
	[Property] public RearUpReaction Rearing { get; set; }

	internal bool IsCharging => ActiveSchedule is ChargeSchedule;

	internal void FinishCharge( bool stomp )
	{
		EndCurrentSchedule();
		var pose = "buck";
		if ( !stomp )
		{
			pose = Game.Random.Float() switch
			{
				< 0.4f => "gore",
				>= 0.8f when Rearing.Gesture != "idle" => Rearing.Gesture,
				_ => "buck"
			};
		}
		ReactToCharge( null, pose );
	}

	void ReactToCharge( GameObject attacker, string pose )
	{
		var rear = GetSchedule<RearUpSchedule>();
		rear.Attacker = attacker;
		rear.Pose = pose;
		observation = rear;
	}

	void ChargeAt( GameObject target )
	{
		if ( !IsLiveTarget( target ) ) return;
		var charge = GetSchedule<ChargeSchedule>();
		charge.Target = target;
		observation = charge;
	}

	sealed class ChargeSchedule : BaseSchedule
	{
		public GameObject Target { get; set; }
		public override int Priority => SchedulePriorities.Survival;
		public override bool Interruptible => false;
		protected override bool ShouldCancel() => !IsLiveTarget( Target );
		protected override void OnStart() => AddTask( new MoveToTask( Target, 70 * Units.InchesPerUnit ) { Speed = Npc.Movement.RunSpeed } );
	}

	sealed class RearUpSchedule : BaseSchedule
	{
		public GameObject Attacker { get; set; }
		public string Pose { get; set; }
		public override int Priority => SchedulePriorities.Survival;
		public override bool Interruptible => false;

		protected override void OnStart()
		{
			var animal = (MountedPawn)Npc;
			var reaction = animal.Rearing;
			animal.Movement.Stop();
			animal.PlayGesture( Pose );
			if ( Pose != "gore" ) animal.PlayVoice( reaction.Trumpet, false, interrupt: true );
			float duration = Pose switch { "buck" => reaction.StompDuration, "gore" => reaction.GoreDuration, _ => reaction.Duration };
			float delay = Game.Random.Float( 0.5f, 1.5f );
			AddTask( new WaitTask( delay ) );
			AddTask( new AlarmTask( duration - delay, this ) );
		}

		sealed class AlarmTask( float remaining, RearUpSchedule rear ) : WaitTask( remaining )
		{
			protected override void OnStart()
			{
				base.OnStart();
				var animal = (MountedPawn)Npc;
				foreach ( var obj in animal.Scene.FindInPhysics( new Sphere( animal.WorldPosition, animal.Rearing.AlarmRange ) ) )
					if ( obj.GetComponent<MountedPawn>() is { } witness && witness != animal ) witness.WitnessAnimalAttack( animal );
			}

			protected override void OnEnd()
			{
				if ( Status == TaskResult.Success ) ((MountedPawn)Npc).ChargeAt( rear.Attacker );
			}
		}
	}
}
