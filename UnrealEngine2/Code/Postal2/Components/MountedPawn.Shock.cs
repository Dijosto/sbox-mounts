using Sandbox;
using Sandbox.Npcs;
using Sandbox.Npcs.Schedules;
using Sandbox.Npcs.Tasks;

namespace UnrealEngine2.Postal2.Npcs;

public sealed partial class MountedPawn
{
	[Property] public float ShockThreshold { get; set; } = 1;
	[Property] public float ShockCycle { get; set; }
	[Property] public float DazedDuration { get; set; }
	[Property] public bool KeepsBaton { get; set; }
	[Property] public VoiceLine[] ShockLines { get; set; }
	bool repeatShock;
	GameObject shockSource;
	TimeUntil shockEnds;
	[Sync( SyncFlags.FromHost ), Change( nameof( OnShockedChanged ) )] bool Shocked { get; set; }
	void OnShockedChanged( bool before, bool after ) => Renderer?.Animation.Parameters.TrySet( "shocked", after );

	void ReceiveShock( GameObject source )
	{
		if ( ShockCycle > 0 && shockSource.IsValid() )
		{
			repeatShock = true;
			return;
		}
		if ( !shockSource.IsValid() ) EndCurrentSchedule();
		shockSource = source;
		shockEnds = ShockCycle > 0 ? ShockCycle : 1;
		if ( ShockCycle > 0 )
		{
			GetComponent<CarriedAccessories>()?.Drop();
			var holdingBaton = KeepsBaton && GetComponent<BaseNpcInventory>()?.ActiveItem is Weapons.MeleeWeapon { IsBaton: true };
			if ( ShockThreshold == 1 && !holdingBaton ) TossWeapon();
			return;
		}
		if ( Cat.IsValid() ) PlayVoice( Cat.Hiss, false, interrupt: true );
		else if ( source != Hero ) quarry = source;
	}

	sealed class ShockedSchedule : BaseSchedule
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
			AddTask( new WaitForShockTask( pawn, this, pawn.Health ) );
			if ( pawn.BiteDamage > 0 && pawn.Scene.NavMesh.GetRandomPoint( pawn.WorldPosition, 2048 * Units.InchesPerUnit ) is { } point )
				AddTask( new MoveToTask( point ) { Speed = pawn.Movement.RunSpeed } );
		}

		void RecoverStanding( MountedPawn pawn, float startHealth )
		{
			AddTask( new ReplyTask( default, new( "s_stunned", pawn.DazedDuration ) ) );
			int breaths = (int)((startHealth - pawn.Health) / pawn.MaxHealth * 5);
			if ( pawn.Flashbang is { Pant: > 0 } response )
				for ( int i = 1; i < breaths; i++ )
					AddTask( new ReplyTask( default, new( "s_pant", response.Pant ) ) );
			AddTask( new AssessThrowerTask( pawn.shockSource, false ) );
		}

		sealed class WaitForShockTask( MountedPawn pawn, ShockedSchedule schedule, float startHealth ) : BaseTask
		{
			TimeUntil nextVoice;

			protected override TaskResult OnUpdate()
			{
				if ( pawn.shockEnds <= 0 )
				{
					if ( !pawn.repeatShock )
					{
						if ( pawn.DazedDuration > 0 && pawn.Health > pawn.MaxHealth * pawn.ShockThreshold )
							schedule.RecoverStanding( pawn, startHealth );
						return TaskResult.Success;
					}
					pawn.repeatShock = false;
					pawn.shockEnds = pawn.ShockCycle;
				}
				if ( pawn.ShockLines is { Length: > 0 } && nextVoice <= 0 )
				{
					var line = Game.Random.FromArray( pawn.ShockLines );
					pawn.PlayVoice( line.Path, false, interrupt: true );
					nextVoice = line.Duration;
				}
				return TaskResult.Running;
			}

			protected override void OnEnd()
			{
				pawn.Shocked = false;
				pawn.repeatShock = false;
				if ( pawn.Cat.IsValid() ) pawn.danger = pawn.shockSource;
				pawn.shockSource = null;
			}
		}
	}
}
