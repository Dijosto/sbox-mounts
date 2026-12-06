using Sandbox;
using Sandbox.Npcs;
using Sandbox.Npcs.Schedules;
using Sandbox.Npcs.Tasks;

namespace UnrealEngine2.Postal2.Npcs;

public sealed partial class MountedPawn
{
	[Property] public bool HearsGetDown { get; set; }
	[Property] public float CrouchHeight { get; set; }
	[Property] public float CrouchRadius { get; set; }
	[Sync( SyncFlags.FromHost ), Change( nameof( OnCrouchChanged ) )] bool Crouching { get; set; }

	MountedPawn coveringShooter;

	bool ClearAllyShot( MountedPawn shooter )
	{
		if ( CrouchHeight <= 0 || ActiveSchedule is not (WanderSchedule or CombatEngageSchedule) || !Animation.IsGrounded ) return false;
		if ( opponent.IsValid() && opponent.GetComponent<BaseInventoryComponent>()?.ActiveItem is Weapons.Urethra ) return TrySideStep();
		coveringShooter = shooter;
		Crouching = true;
		return true;
	}

	void UpdateCoveringCrouch()
	{
		if ( coveringShooter.IsValid() && IsLiveTarget( coveringShooter.GameObject ) && IsLiveTarget( coveringShooter.opponent )
			&& ActiveSchedule is WanderSchedule or CombatEngageSchedule )
		{
			var line = new Line( coveringShooter.WorldPosition.WithZ( 0 ), coveringShooter.opponent.WorldPosition.WithZ( 0 ) );
			if ( line.SqrDistance( WorldPosition.WithZ( 0 ) ) <= CrouchRadius * CrouchRadius ) return;
		}
		SetCrouch( false );
	}

	void SetCrouch( bool crouch )
	{
		coveringShooter = null;
		Crouching = crouch;
	}

	void OnCrouchChanged( bool previous, bool crouched )
	{
		Renderer?.Animation.Parameters.TrySet( "crouching", crouched );
		if ( CrouchRadius <= 0 || CrouchHeight < 2 * CrouchRadius || GetComponent<CapsuleCollider>() is not { } hull
			|| GetComponent<NavMeshAgent>() is not { } agent ) return;
		float radius = crouched ? CrouchRadius : agent.Radius;
		float height = crouched ? CrouchHeight : agent.Height;
		hull.Radius = radius;
		hull.Start = Vector3.Up * radius;
		hull.End = Vector3.Up * (height - radius);
	}

	bool HearGetDown( MountedPawn shooter, Weapons.Weapon weapon )
	{
		if ( !HearsGetDown || Burning.IsValid() || ActiveSchedule is not WanderSchedule || observation is not null
			|| !Animation.IsGrounded || weapon.Threat.Rank <= ViolenceTolerance ) return false;
		if ( HasViolentWeapon && shooter.opponent.GetComponent<PlayerController>().IsValid() && !shooter.Authority )
		{
			Confront( shooter.GameObject );
			return true;
		}

		bool defiant = Game.Random.Float() < Rebel && Game.Random.Float() < 1 - Cowardice;
		if ( !defiant && Courage <= 0.25f && Game.Random.Float() < 1 - Courage )
		{
			FleeFromThreat( shooter.GameObject );
			return true;
		}

		var down = GetSchedule<GetDownSchedule>();
		down.Shooter = shooter.GameObject;
		down.Defiant = defiant;
		observation = down;
		EndCurrentSchedule();
		return true;
	}

	sealed class GetDownSchedule : BaseSchedule
	{
		public GameObject Shooter;
		public bool Defiant;
		public override int Priority => SchedulePriorities.Alert;
		protected override void OnStart()
		{
			var pawn = (MountedPawn)Npc;
			Npc.Movement.Stop();
			Npc.Animation.SetLookTarget( Shooter );
			if ( Defiant )
			{
				pawn.PlayGesture( Game.Random.Float() < 0.5f ? "s_angry" : "s_midfinger" );
				if ( pawn.InsultReplies.Defiant is { Length: > 0 } lines )
					AddTask( new VoiceLineTask( Game.Random.FromArray( lines ) ) );
				return;
			}

			AddTask( new WaitTask( 1 - pawn.Reactivity + pawn.Rebel ) );
			AddTask( new StayDownTask( this ) );
		}

		protected override void OnEnd()
		{
			((MountedPawn)Npc).SetCrouch( false );
			Npc.Animation.ClearLookTarget();
		}

		sealed class StayDownTask( GetDownSchedule order ) : BaseTask
		{
			int looks;
			TimeUntil nextLook;
			protected override void OnStart()
			{
				var pawn = (MountedPawn)Npc;
				pawn.SetCrouch( true );
				nextLook = 3 - pawn.Reactivity - pawn.Rebel;
			}
			protected override TaskResult OnUpdate()
			{
				if ( nextLook > 0 ) return TaskResult.Running;
				var pawn = (MountedPawn)Npc;
				float roll = Game.Random.Float();
				if ( roll < 0.4f ) pawn.PlayGlance( roll < 0.2f ? 0 : 1, Game.Random.Float( 4f / 3, 2 ), Game.Random.Float( 0.3f, 0.8f ) );
				nextLook = 3 - pawn.Reactivity - pawn.Rebel;
				if ( ++looks <= 7 ) return TaskResult.Running;
				if ( IsLiveTarget( order.Shooter ) )
				{
					if ( pawn.HasViolentWeapon ) pawn.observation = pawn.Watch( order.Shooter.WorldPosition, order.Shooter );
					else pawn.danger = order.Shooter;
				}
				return TaskResult.Success;
			}
		}
	}
}
