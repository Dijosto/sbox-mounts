using Sandbox;
using Sandbox.Npcs;
using Sandbox.Npcs.Schedules;
using Sandbox.Npcs.Tasks;

namespace UnrealEngine2.Postal2.Npcs;

public sealed partial class MountedPawn
{
	[Property] public float Compassion { get; set; }
	[Property] public float Cowardice { get; set; }

	void WarnBystanderInLineOfFire()
	{
		var end = opponent.GetComponent<MountedPawn>()?.CollisionCenter ?? CalculateAimPoint( opponent );
		var ray = Scene.Trace.Ray( CollisionCenter, end ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger" );
		var blocker = ray.Run().GameObject?.GetComponentInParent<MountedPawn>();
		if ( !blocker.IsValid() || blocker.GameObject == opponent || blocker.Health <= 0 || blocker.Cowardice <= 0
			|| blocker.ActiveSchedule is not WanderSchedule || blocker.HasViolentWeapon || blocker.observation is not null
			|| (!blocker.Authority && !SameGang( blocker ) && Game.Random.Float() >= Compassion)
			|| Game.Random.Float() >= blocker.Cowardice * 0.5f ) return;
		if ( ray.IgnoreGameObjectHierarchy( opponent ).WithoutTags( "npc", "player" ).Run().Hit ) return;

		if ( Game.Random.Float() < blocker.Confidence )
		{
			blocker.FleeFromThreat( GameObject );
			return;
		}
		var quake = blocker.GetSchedule<CrossfireSchedule>();
		quake.Shooter = this;
		quake.Target = opponent;
		blocker.observation = quake;
		blocker.EndCurrentSchedule();
	}

	sealed class CrossfireSchedule : BaseSchedule
	{
		public MountedPawn Shooter;
		public GameObject Target;
		public override int Priority => SchedulePriorities.Survival;
		protected override bool ShouldCancel() => !Shooter.IsValid() || Shooter.Health <= 0 || Shooter.opponent != Target || !IsLiveTarget( Target );
		protected override void OnStart()
		{
			if ( ShouldCancel() ) return;
			Npc.Movement.Stop();
			AddTask( new WatchBothTask( this ) );
		}
		protected override void OnEnd() => Npc.Animation.ClearLookTarget();

		sealed class WatchBothTask( CrossfireSchedule crossfire ) : BaseTask
		{
			bool watchingShooter;
			float confidence;
			TimeUntil changeFocus;

			protected override void OnStart()
			{
				confidence = ((MountedPawn)Npc).Confidence;
				LookAt( crossfire.Shooter.GameObject );
				watchingShooter = true;
			}

			void LookAt( GameObject actor )
			{
				Npc.Animation.SetLookTarget( actor );
				changeFocus = 1 - ((MountedPawn)Npc).Reactivity;
			}

			protected override TaskResult OnUpdate()
			{
				if ( changeFocus > 0 ) return TaskResult.Running;
				if ( !watchingShooter )
				{
					confidence *= 2;
					if ( Game.Random.Float() <= confidence )
					{
						((MountedPawn)Npc).danger = crossfire.Shooter.GameObject;
						return TaskResult.Success;
					}
				}
				watchingShooter = !watchingShooter;
				LookAt( watchingShooter ? crossfire.Shooter.GameObject : crossfire.Target );
				return TaskResult.Running;
			}
		}
	}
}
