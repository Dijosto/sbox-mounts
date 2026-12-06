using Sandbox;
using Sandbox.Npcs.Schedules;
using Sandbox.Npcs.Tasks;

namespace UnrealEngine2.Postal2.Npcs;

public sealed partial class MountedPawn
{
	public sealed record RearUpReaction( string Gesture, float Duration, string Trumpet, float AlarmRange );
	[Property] public RearUpReaction Rearing { get; set; }

	sealed class RearUpSchedule : BaseSchedule
	{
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
			AddTask( new AlarmTask( reaction.Duration - delay ) );
		}

		sealed class AlarmTask( float remaining ) : WaitTask( remaining )
		{
			protected override void OnStart()
			{
				base.OnStart();
				var animal = (MountedPawn)Npc;
				foreach ( var obj in animal.Scene.FindInPhysics( new Sphere( animal.WorldPosition, animal.Rearing.AlarmRange ) ) )
					if ( obj.GetComponent<MountedPawn>() is { } witness && witness != animal ) witness.WitnessAnimalAttack( animal );
			}
		}
	}
}
