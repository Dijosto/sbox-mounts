using Sandbox;
using Sandbox.Npcs;
using Sandbox.Npcs.Layers;
using Sandbox.Npcs.Schedules;
using Sandbox.Npcs.Tasks;

namespace UnrealEngine2.Postal2.Npcs;

public sealed partial class MountedPawn
{
	MountedPawn catPartner;
	bool waitingForSniff;

	TimeUntil nextCatCheck;

	internal void FleePickup( Vector3 origin )
	{
		if ( ActiveSchedule?.Priority >= SchedulePriorities.Survival ) return;
		EndCurrentSchedule();
		var escape = GetSchedule<EscapeSchedule>();
		escape.NoisePosition = origin;
		escape.Distance = (WorldPosition - origin).WithZ( 0 ).Length + 512 * Units.InchesPerUnit;
		observation = escape;
	}

	void AlertNearbyDogs()
	{
		foreach ( var obj in Scene.FindInPhysics( new Sphere( WorldPosition, Senses.SightRange ) ) )
		{
			if ( obj.IsValid() && obj.Tags.Has( "postal2_dog" ) && obj.GetComponent<MountedPawn>() is { Health: > 0 } dog && HasLineOfSight( obj ) )
				dog.NoticeCat( this );
		}
	}

	void CheckForCat()
	{
		if ( Health <= 0 || nextCatCheck > 0 ) return;
		bool visiting = ActiveSchedule is InvestigateCatSchedule && !waitingForSniff;
		if ( !visiting && (ActiveSchedule is not WanderSchedule || catPartner.IsValid()) ) return;
		nextCatCheck = 2;
		AlertNearbyDogs();
		if ( visiting || Senses.VisibleThreats.Count > 0 || TryRestNearPerson() ) return;
		if ( Movement.Status == MovementLayer.MovementStatus.Moving )
		{
			if ( Game.Random.Float() < 0.01f ) Meow();
			return;
		}
		if ( Cat.SniffDuration > 0 && Game.Random.Float() < 0.2f && TrySniffCat() ) return;
		if ( Game.Random.Float() < 0.6f ) return;
		if ( Game.Random.Float() < 0.5f && StandDuration > 0 ) observation = GetSchedule<StandingCatSchedule>();
		else if ( Cat.SitTime > 0 ) observation = GetSchedule<RestNearPersonSchedule>();
		else return;
		EndCurrentSchedule();
	}

	bool TryRestNearPerson()
	{
		if ( Cat.RestTime <= 0 || Game.Random.Float() >= 0.1f ) return false;
		if ( !Senses.FindNearestVisible( "player" ).IsValid() && !HasNearbyCompanion() ) return false;
		EndCurrentSchedule();
		Cat.Resting = true;
		return true;
	}

	bool HasNearbyCompanion()
	{
		var rangeSquared = Senses.SightRange * Senses.SightRange;
		foreach ( var npc in Scene.GetSystem<NpcSystem>().Npcs )
		{
			if ( npc.Health > 0 && npc is not MountedPawn { Cat: not null }
				&& WorldPosition.DistanceSquared( npc.WorldPosition ) <= rangeSquared && HasLineOfSight( npc.GameObject ) )
				return true;
		}
		return false;
	}

	bool TrySniffCat()
	{
		var other = Senses.FindNearestVisible( "postal2_cat" )?.GetComponent<MountedPawn>();
		if ( !other.IsValid() || other.Health <= 0 || other.catPartner.IsValid() || other.ActiveSchedule is not (WanderSchedule or StandingCatSchedule)
			|| other.Animation.MoveVelocity.Length >= other.Movement.WalkSpeed || other.Senses.VisibleThreats.Count > 0 ) return false;

		EndCurrentSchedule();
		other.EndCurrentSchedule();
		catPartner = other;
		other.catPartner = this;
		waitingForSniff = false;
		other.waitingForSniff = true;
		return true;
	}

	void Meow()
	{
		if ( Cat.Meows is not { Length: 3 } sounds ) return;
		var roll = Game.Random.Float();
		PlayVoice( sounds[roll < 0.3f ? 0 : roll < 0.6f ? 1 : 2], false, interrupt: true );
	}

	GameObject shockSource;
	TimeUntil shockEnds;

	void ShockCat( GameObject source )
	{
		if ( !shockSource.IsValid() ) EndCurrentSchedule();
		shockSource = source;
		shockEnds = 1;
		PlayVoice( Cat.Hiss, false, interrupt: true );
	}

	sealed class WaitForShockTask( MountedPawn pawn ) : BaseTask
	{
		protected override TaskResult OnUpdate() => pawn.shockEnds > 0 ? TaskResult.Running : TaskResult.Success;
	}

	sealed class ShockedCatSchedule : BaseSchedule
	{
		public override int Priority => SchedulePriorities.Survival;
		public override bool Interruptible => false;

		protected override void OnStart()
		{
			var pawn = (MountedPawn)Npc;
			pawn.Movement.Stop();
			pawn.GetComponent<Rigidbody>().Velocity = Vector3.Zero;
			pawn.Animation.ClearLookTarget();
			pawn.Cat.Shocked = true;
			AddTask( new WaitForShockTask( pawn ) );
		}

		protected override void OnEnd()
		{
			var pawn = (MountedPawn)Npc;
			pawn.Cat.Shocked = false;
			pawn.danger = pawn.shockSource;
			pawn.shockSource = null;
		}
	}

	sealed class StandingCatSchedule : BaseSchedule
	{
		public override int Priority => SchedulePriorities.Ambient;
		protected override void OnStart()
		{
			var pawn = (MountedPawn)Npc;
			do
			{
				AddTask( new WaitTask( pawn.StandDuration ) );
				AddTask( new ContentCatTask( pawn ) );
				if ( pawn.Cat.SniffDuration > 0 && Game.Random.Float() < 0.4f ) AddTask( new SniffTask( pawn ) );
				else if ( pawn.Cat.MarkTime > 0 && pawn.Cat.CoverTime > 0 && Game.Random.Float() < 0.35f )
				{
					AddTask( new MarkGroundTask( pawn.Cat, Game.Random.Float( 0.5f, 1 ) ) );
					break;
				}
			} while ( Game.Random.Float() < 0.1f );
		}
	}

	sealed class MarkGroundTask( CatchableCat cat, float rate ) : WaitTask( cat.MarkTime / rate + cat.CoverTime )
	{
		protected override void OnStart()
		{
			base.OnStart();
			cat.MarkRate = rate;
		}

		protected override void OnEnd() => cat.MarkRate = 0;
	}

	sealed class ContentCatTask( MountedPawn pawn ) : BaseTask
	{
		protected override TaskResult OnUpdate()
		{
			pawn.AlertNearbyDogs();
			if ( pawn.Senses.VisibleThreats.Count > 0 || pawn.TryRestNearPerson() ) return TaskResult.Success;
			if ( Game.Random.Float() < 0.5f ) pawn.Meow();
			else pawn.PlayVoice( pawn.Cat.Purr, true );
			return TaskResult.Success;
		}
	}

	sealed class RestNearPersonSchedule : BaseSchedule
	{
		public GameObject Speaker;
		public bool Seated { get; private set; }
		public override int Priority => SchedulePriorities.Ambient;

		protected override void OnStart()
		{
			var cat = ((MountedPawn)Npc).Cat;
			Seated = Speaker.IsValid() || !cat.Resting;
			if ( Speaker.IsValid() ) Npc.Animation.SetLookTarget( Speaker );
			cat.Sitting = Seated;
			AddTask( new WaitTask( Seated ? cat.SitDownTime : cat.LieDownTime ) );
			do AddTask( new RestTask( cat, Seated ) );
			while ( Game.Random.Float() < (Seated ? 0.15f : 0.35f) );
			AddTask( new GetUpTask( cat, Seated ) );
		}

		protected override void OnEnd()
		{
			var cat = ((MountedPawn)Npc).Cat;
			cat.Sitting = cat.Resting = false;
			if ( Speaker.IsValid() ) Npc.Animation.ClearLookTarget();
			Speaker = null;
		}
	}

	sealed class RestTask( CatchableCat cat, bool sit ) : WaitTask( sit ? cat.SitTime : cat.RestTime )
	{
		protected override void OnStart()
		{
			base.OnStart();
			var pawn = (MountedPawn)Npc;
			if ( sit ) pawn.AlertNearbyDogs();
			if ( sit && pawn.Senses.VisibleThreats.Count > 0 )
			{
				pawn.danger = pawn.Senses.VisibleThreats[0];
				pawn.EndCurrentSchedule();
				return;
			}
			if ( sit && pawn.TryRestNearPerson() ) return;
			if ( sit ) pawn.Meow();
			else pawn.PlayVoice( cat.Purr, true, interrupt: true );
		}
	}

	sealed class GetUpTask( CatchableCat cat, bool sit ) : WaitTask( sit ? cat.StandUpTime : cat.GetUpTime )
	{
		protected override void OnStart()
		{
			base.OnStart();
			cat.Sitting = cat.Resting = false;
		}
	}

	sealed class InvestigateCatSchedule : BaseSchedule
	{
		MountedPawn cat, partner;
		Vector3 waitingPosition;
		float radius;
		public override int Priority => SchedulePriorities.Ambient;
		protected override bool ShouldCancel() => !partner.IsValid() || partner.Health <= 0 || partner.catPartner != cat
			|| cat.Senses.VisibleThreats.Count > 0 || (!cat.waitingForSniff && partner.WorldPosition.DistanceSquared( waitingPosition ) > radius * radius);

		protected override void OnStart()
		{
			cat = (MountedPawn)Npc;
			partner = cat.catPartner;
			if ( cat.waitingForSniff )
			{
				AddTask( new WaitForPartnerTask( cat ) );
				return;
			}
			waitingPosition = partner.WorldPosition;
			radius = partner.GetComponent<NavMeshAgent>().Radius;
			AddTask( new MoveToTask( waitingPosition - partner.WorldRotation.Forward * (2 * radius), radius ) { Speed = cat.Movement.WalkSpeed } );
			AddTask( new LookAtTask( partner.GameObject ) );
			AddTask( new SniffTask( cat ) );
		}

		protected override void OnEnd()
		{
			cat.catPartner = null;
			if ( partner.IsValid() && partner.catPartner == cat ) partner.catPartner = null;
			Npc.Animation.ClearLookTarget();
		}
	}

	sealed class WaitForPartnerTask( MountedPawn cat ) : BaseTask
	{
		TimeUntil nextLook;

		protected override void OnStart() => nextLook = cat.StandDuration;

		protected override TaskResult OnUpdate()
		{
			if ( nextLook > 0 ) return TaskResult.Running;
			cat.AlertNearbyDogs();
			nextLook = cat.StandDuration;
			if ( cat.Cat.SniffDuration > 0 && Game.Random.Float() < 0.4f )
			{
				cat.Sniff();
				nextLook += cat.Cat.SniffDuration;
			}
			return TaskResult.Running;
		}
	}

	void Sniff()
	{
		PlayGesture( "sniff" );
		PlayVoice( Cat.SniffSound, false, interrupt: true );
	}

	sealed class SniffTask( MountedPawn cat ) : WaitTask( cat.Cat.SniffDuration )
	{
		protected override void OnStart()
		{
			base.OnStart();
			cat.Sniff();
		}
	}
}
