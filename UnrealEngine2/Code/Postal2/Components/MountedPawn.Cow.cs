using Sandbox;
using Sandbox.Npcs.Schedules;
using Sandbox.Npcs.Tasks;

namespace UnrealEngine2.Postal2.Npcs;

public sealed partial class MountedPawn
{
	[Property] public float CowCalmDownChance { get; set; } = -1;
	int scaredCowRuns;

	sealed class ScaredCowSchedule : AnimalRunSchedule
	{
		public override int Priority => SchedulePriorities.Survival;
		public override bool Interruptible => false;

		protected override void OnStart()
		{
			var cow = (MountedPawn)Npc;
			if ( cow.Scene.NavMesh.GetRandomPoint( cow.WorldPosition, 2048 * Units.InchesPerUnit ) is not { } point )
			{
				cow.scaredCowRuns = 0;
				return;
			}

			base.OnStart();
			// The first dash always leads to another. Later destinations give the cow a chance to settle.
			if ( cow.scaredCowRuns > 1 || Game.Random.Float() < cow.CowCalmDownChance ) cow.scaredCowRuns--;
			if ( Game.Random.Float() < 0.5f ) cow.Vocalize( cow.HurtSounds );
			AddTask( new MoveToTask( point, 70 * Units.InchesPerUnit ) { Speed = cow.Movement.RunSpeed } );
		}
	}
}
