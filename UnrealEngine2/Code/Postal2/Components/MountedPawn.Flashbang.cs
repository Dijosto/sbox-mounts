using Sandbox;
using Sandbox.Npcs.Schedules;
using Sandbox.Npcs.Tasks;

namespace UnrealEngine2.Postal2.Npcs;

public sealed partial class MountedPawn
{
	internal void BlindedByFlashbang( GameObject source )
	{
		if ( Health <= 0 || PanickingOnFire ) return;
		if ( Cat.IsValid() )
		{
			if ( !IsLiveTarget( source ) || danger.IsValid() || ActiveSchedule is EscapeSchedule ) return;
			EndCurrentSchedule();
			danger = source;
		}
		else if ( BiteDamage > 0 )
		{
			EndCurrentSchedule();
			danger = null;
			quarry = IsLiveTarget( source ) && source != GameObject ? source : null;
			observation = GetSchedule<FlashbangRetreatSchedule>();
		}
	}

	sealed class FlashbangRetreatSchedule : BaseSchedule
	{
		public override int Priority => SchedulePriorities.Survival;
		public override bool Interruptible => false;

		protected override void OnStart()
		{
			var dog = (MountedPawn)Npc;
			dog.PlayVoice( dog.Whimper, false, interrupt: true );
			dog.ScaredRun = 1;
			var direction = Rotation.FromYaw( Game.Random.Float( 360 ) ).Forward;
			var offset = direction * Game.Random.Float( 300, 600 ) * Units.InchesPerUnit;
			var center = dog.GameObject.GetBounds().Center;
			var trace = dog.Scene.Trace.Ray( center, center + offset )
				.IgnoreGameObjectHierarchy( dog.GameObject ).WithoutTags( "trigger" ).Run();
			var destination = dog.WorldPosition + offset * trace.Fraction;
			if ( trace.Hit && dog.GetComponent<NavMeshAgent>() is { } agent )
				destination += trace.Normal.WithZ( 0 ) * (1.3f * agent.Radius);
			if ( dog.Movement.ProjectPoint( destination ) is { } target )
				AddTask( new MoveToTask( target, 70 * Units.InchesPerUnit ) { Speed = dog.Movement.RunSpeed } );
		}

		protected override void OnEnd()
		{
			var dog = (MountedPawn)Npc;
			dog.ScaredRun = 0;
			if ( dog.observation is null && IsLiveTarget( dog.quarry ) )
				dog.observation = dog.GetSchedule<DogAttackSchedule>();
		}
	}
}
