using Sandbox;
using Sandbox.Npcs;
using Sandbox.Npcs.Schedules;
using Sandbox.Npcs.Tasks;

namespace UnrealEngine2.Postal2.Npcs;

public sealed partial class MountedPawn
{
	[Property] public float WarnPeople { get; set; }
	[Property] public VoiceLine[] GetDownLines { get; set; }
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

	WarnPeopleSchedule WarnBystanders( Weapons.Weapon weapon )
	{
		const float radius = 1000 * Units.InchesPerUnit;
		var origin = CollisionCenter;
		var center = origin + (opponent.WorldPosition - WorldPosition).Normal * radius;
		bool heard = false;
		var line = GetDownLines is { Length: > 0 } lines ? Game.Random.FromArray( lines ) : default;
		foreach ( var obj in Scene.FindInPhysics( new Sphere( center, radius ) ) )
		{
			if ( obj == GameObject || obj == opponent || !IsLiveTarget( obj ) ) continue;
			var eye = obj.GetComponent<BaseNpc>()?.EyePosition ?? obj.GetComponent<PlayerController>()?.EyeTransform.Position;
			if ( eye is not { } position ) continue;
			bool Obstructed( Vector3 end ) => Scene.Trace.Ray( position, end ).IgnoreGameObjectHierarchy( obj )
				.IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger", "npc", "player" ).Run().Hit;
			if ( Obstructed( center ) || Obstructed( origin ) ) continue;
			heard = true;
			obj.GetComponent<MountedPawn>()?.HearGetDown( this, weapon, line.Duration );
		}
		if ( !heard ) return null;
		var warning = GetSchedule<WarnPeopleSchedule>();
		warning.Target = opponent;
		warning.Line = line;
		return warning;
	}

	sealed class WarnPeopleSchedule : BaseSchedule
	{
		public GameObject Target;
		public VoiceLine Line;
		public override int Priority => SchedulePriorities.Combat;
		protected override bool ShouldCancel() => !IsLiveTarget( Target ) || ((MountedPawn)Npc).opponent != Target;
		protected override void OnStart()
		{
			Npc.Movement.Stop();
			if ( Line.Path is not null ) AddTask( new VoiceLineTask( Line ) );
			AddTask( new WaitTask( ((MountedPawn)Npc).CurrentPatience ) );
		}
	}

	bool HearGetDown( MountedPawn shooter, Weapons.Weapon weapon, float speechTime = 0 )
	{
		if ( !HearsGetDown || Burning.IsValid() || ActiveSchedule is not WanderSchedule || observation is not null
			|| !Animation.IsGrounded || weapon.Threat.Rank <= ViolenceTolerance ) return false;
		if ( HasViolentWeapon && !SameGang( shooter ) && shooter.opponent.GetComponent<PlayerController>().IsValid() && !shooter.Authority )
		{
			Confront( shooter.GameObject );
			return true;
		}

		var down = GetSchedule<GetDownSchedule>();
		down.Shooter = shooter.GameObject;
		down.Defiant = Game.Random.Float() < Rebel && Game.Random.Float() < 1 - Cowardice;
		down.Flee = !down.Defiant && Courage <= 0.25f && Game.Random.Float() < 1 - Courage;
		down.SpeechTime = speechTime;
		observation = down;
		EndCurrentSchedule();
		return true;
	}

	sealed class GetDownSchedule : BaseSchedule
	{
		public GameObject Shooter;
		public bool Defiant, Flee;
		public float SpeechTime;
		public override int Priority => SchedulePriorities.Alert;
		protected override void OnStart()
		{
			Npc.Movement.Stop();
			Npc.Animation.SetLookTarget( Shooter );
			if ( SpeechTime > 0 ) AddTask( new WaitTask( SpeechTime ) );
			AddTask( new RespondTask( this ) );
		}

		sealed class RespondTask( GetDownSchedule order ) : BaseTask
		{
			protected override TaskResult OnUpdate()
			{
				var pawn = (MountedPawn)Npc;
				if ( order.Flee )
				{
					pawn.danger = order.Shooter;
					pawn.Vocalize( pawn.Screams );
				}
				else if ( order.Defiant )
				{
					pawn.PlayGesture( Game.Random.Float() < 0.5f ? "s_angry" : "s_midfinger" );
					if ( pawn.InsultReplies.Defiant is { Length: > 0 } lines )
						order.AddTask( new VoiceLineTask( Game.Random.FromArray( lines ) ) );
				}
				else
				{
					order.AddTask( new WaitTask( 1 - pawn.Reactivity + pawn.Rebel ) );
					order.AddTask( new StayDownTask( order ) );
				}
				return TaskResult.Success;
			}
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
