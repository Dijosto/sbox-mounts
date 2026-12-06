using Sandbox;
using Sandbox.Npcs.Schedules;
using Sandbox.Npcs.Tasks;

namespace UnrealEngine2.Postal2.Npcs;

public sealed partial class MountedPawn
{
	public sealed record RearUpReaction( string Gesture, float Duration, string Trumpet, float AlarmRange );
	[Property] public RearUpReaction Rearing { get; set; }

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
		public override int Priority => SchedulePriorities.Survival;
		public override bool Interruptible => false;

		protected override void OnStart()
		{
			var animal = (MountedPawn)Npc;
			var reaction = animal.Rearing;
			animal.Movement.Stop();
			animal.PlayGesture( reaction.Gesture );
			animal.PlayVoice( reaction.Trumpet, false, interrupt: true );
			float delay = Game.Random.Float( 0.5f, 1.5f );
			AddTask( new WaitTask( delay ) );
			AddTask( new AlarmTask( reaction.Duration - delay, Attacker ) );
		}

		sealed class AlarmTask( float remaining, GameObject attacker ) : WaitTask( remaining )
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
				if ( Status == TaskResult.Success ) ((MountedPawn)Npc).ChargeAt( attacker );
			}
		}
	}
}
