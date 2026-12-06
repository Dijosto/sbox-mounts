using Sandbox;
using Sandbox.Npcs.Schedules;
using Sandbox.Npcs.Tasks;

namespace UnrealEngine2.Postal2.Npcs;

public sealed partial class MountedPawn
{
	GameObject shockSource;
	TimeUntil shockEnds;
	[Sync( SyncFlags.FromHost ), Change( nameof( OnShockedChanged ) )] bool Shocked { get; set; }
	void OnShockedChanged( bool before, bool after ) => Renderer?.Animation.Parameters.TrySet( "shocked", after );

	void ShockAnimal( GameObject source )
	{
		if ( !shockSource.IsValid() ) EndCurrentSchedule();
		shockSource = source;
		shockEnds = 1;
		if ( Cat.IsValid() ) PlayVoice( Cat.Hiss, false, interrupt: true );
		else if ( source != Hero ) quarry = source;
	}

	sealed class ShockedAnimalSchedule : BaseSchedule
	{
		public override int Priority => SchedulePriorities.Survival;
		public override bool Interruptible => false;

		protected override void OnStart()
		{
			var pawn = (MountedPawn)Npc;
			pawn.Movement.Stop();
			pawn.GetComponent<Rigidbody>().Velocity = Vector3.Zero;
			pawn.Animation.ClearLookTarget();
			pawn.Shocked = true;
			AddTask( new WaitForShockTask( pawn ) );
			if ( pawn.BiteDamage > 0 && pawn.Scene.NavMesh.GetRandomPoint( pawn.WorldPosition, 2048 * Units.InchesPerUnit ) is { } point )
				AddTask( new MoveToTask( point ) { Speed = pawn.Movement.RunSpeed } );
		}

		sealed class WaitForShockTask( MountedPawn pawn ) : BaseTask
		{
			protected override TaskResult OnUpdate() => pawn.shockEnds > 0 ? TaskResult.Running : TaskResult.Success;

			protected override void OnEnd()
			{
				pawn.Shocked = false;
				if ( pawn.Cat.IsValid() ) pawn.danger = pawn.shockSource;
				pawn.shockSource = null;
			}
		}
	}
}
