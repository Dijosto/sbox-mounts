using Sandbox;
using Sandbox.Animation;
using Sandbox.Npcs.Schedules;
using Sandbox.Npcs.Tasks;

namespace UnrealEngine2.Postal2.Npcs;

public sealed partial class MountedPawn : Component.IAnimationEvent
{
	[Property] public float BodyKickDuration { get; set; }
	[Property] public float Conscience { get; set; }
	[Property] public string[] KickDead { get; set; }
	[Property] public string[] AngryAtKicker { get; set; }
	GameObject kickBody;
	bool kicking;

	sealed class ConsiderBodyKickTask( GameObject body, float curiosity ) : WaitTask( 1 + curiosity )
	{
		protected override void OnEnd()
		{
			var pawn = (MountedPawn)Npc;
			if ( Status == TaskResult.Success && body.IsValid() && pawn.BodyKickDuration > 0
				&& (Game.Random.Float() > pawn.Conscience || Game.Random.Float() > curiosity) )
				pawn.kickBody = body;
		}
	}

	sealed class KickBodySchedule : BaseSchedule
	{
		public GameObject ReturnBody;
		public GameObject Kicker;
		public GameObject Body { get; private set; }
		public override int Priority => SchedulePriorities.Alert;
		protected override bool ShouldCancel() => !Body.IsValid();

		protected override void OnStart()
		{
			var pawn = (MountedPawn)Npc;
			if ( ReturnBody.IsValid() )
			{
				Body = ReturnBody;
				ReturnBody = null;
				AddTask( new LookAtTask( Body.GetBounds().Center ) );
				AddTask( new KickTask( pawn.BodyKickDuration, false ) );
				if ( IsLiveTarget( Kicker ) )
				{
					pawn.Vocalize( pawn.AngryAtKicker );
					AddTask( new WatchPersonTask( Kicker ) );
				}
				return;
			}
			Body = pawn.kickBody;
			pawn.kickBody = null;
			var center = Body.GetBounds().Center;
			const float stopDistance = 70 * Units.InchesPerUnit;
			AddTask( new MoveToTask( center, stopDistance ) { Speed = pawn.Movement.WalkSpeed } );
			AddTask( new LookAtTask( center ) );
			AddTask( new KickTask( pawn.BodyKickDuration ) );
			AddTask( new ConsiderBodyKickTask( Body, pawn.Curiosity ) );
		}
		protected override void OnEnd()
		{
			Kicker = null;
			Npc.Animation.ClearLookTarget();
		}
	}

	sealed class KickTask( float duration, bool taunt = true ) : WaitTask( duration )
	{
		protected override void OnStart()
		{
			base.OnStart();
			var pawn = (MountedPawn)Npc;
			pawn.kicking = true;
			pawn.PlayGesture( "body_kick" );
			if ( taunt && Game.Random.Float() < 0.3f ) pawn.Vocalize( pawn.KickDead );
		}

		protected override void OnEnd() => ((MountedPawn)Npc).kicking = false;
	}

	void Component.IAnimationEvent.OnAnimationEvent( AnimationEvent data )
	{
		if ( !Networking.IsHost || data is not Base.AnimationNotify notify ) return;
		if ( ActiveSchedule is ZombieSpitSchedule spit && Health > 0 && notify.Name == "NotifySpitBall" ) SpitBall( spit.Focus );
		if ( ActiveSchedule is ZombieStrikeSchedule && Health > 0 && notify.Name is ("NotifySwipeLeft" or "NotifySwipeRight" or "NotifySmash") )
			Strike( notify.Name == "NotifySmash" );
		if ( notify.Name == "Notify_BackKick" && ActiveSchedule is BackKickSchedule ) StrikeBehind();
		if ( notify.Name != "Notify_DoKickingDamage" ) return;
		if ( ActiveSchedule is InvestigateDonutSchedule { Food: null } && rejectedFood.IsValid() && rejectedFood.CanBeKicked && !rejectedFood.Inventory.IsValid() )
		{
			var food = rejectedFood.GameObject;
			const float radius = 100 * Units.InchesPerUnit;
			var forward = WorldRotation.Forward.WithZ( 0 );
			var contact = WorldPosition + forward * (0.8f * radius);
			if ( food.GetBounds().ClosestPoint( contact ).DistanceSquared( contact ) <= radius * radius
				&& HasLineOfSight( food ) && food.GetComponent<Rigidbody>() is { } body )
				body.Velocity = forward.WithZ( 0.8f ) * (50000 * Units.InchesPerUnit / body.MassOverride );
			return;
		}
		if ( ActiveSchedule is not KickBodySchedule kick || !kick.Body.IsValid() ) return;
		var center = kick.Body.GetBounds().Center;
		const float reach = 100 * Units.InchesPerUnit;
		if ( WorldPosition.DistanceSquared( center ) > reach * reach || !HasLineOfSight( kick.Body ) ) return;
		var physics = kick.Body.GetComponent<ModelPhysics>();
		if ( !physics.IsValid() || physics.Model.Bones.GetBone( "MALE01 pelvis" ) is not { } pelvis ) return;

		if ( kick.Body.GetComponent<DeadBodyMarker>() is { } marker ) marker.Kicker = GameObject;
		// Blunt impacts move the whole ragdoll and apply the dampened kick at the pelvis.
		var impulse = WorldRotation.Forward.WithZ( 0.8f ) * (50000 * 0.5f * Units.InchesPerUnit);
		foreach ( var part in physics.Bodies )
			if ( part.Component.IsValid() ) part.Component.Velocity = impulse * 0.004f;
		foreach ( var part in physics.Bodies )
		{
			if ( part.Bone != pelvis.Index || !part.Component.IsValid() ) continue;
			part.Component.ApplyImpulseAt( center + Vector3.Random.Normal * (10 * Units.InchesPerUnit), impulse );
			break;
		}
	}
}
