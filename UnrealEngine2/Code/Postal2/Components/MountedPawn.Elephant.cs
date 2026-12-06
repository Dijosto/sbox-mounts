using System.Linq;
using Sandbox;
using Sandbox.Npcs;
using Sandbox.Npcs.Schedules;
using Sandbox.Npcs.Tasks;

namespace UnrealEngine2.Postal2.Npcs;

public sealed partial class MountedPawn
{
	public sealed record RearUpReaction( string Gesture, float Duration, string Trumpet, float AlarmRange, float IdleDuration, float StompDuration, float GoreDuration );
	[Property] public bool ResistsCharge { get; set; }
	[Property] public RearUpReaction Rearing { get; set; }

	internal bool IsCharging => ActiveSchedule is ChargeSchedule;

	void ReactToSpray()
	{
		if ( Health <= 0 || PanickingOnFire || IsCharging || ActiveSchedule is RearUpSchedule || observation is not null ) return;
		float chance = Game.Random.Float();
		if ( chance >= 0.1f ) return;
		EndCurrentSchedule();
		observation = PrepareRearUp( null, chance < 0.05f ? "gore" : "buck" );
	}

	internal void FinishCharge( bool stomp )
	{
		EndCurrentSchedule();
		var pose = "buck";
		if ( !stomp )
		{
			pose = Game.Random.Float() switch
			{
				< 0.4f => "gore",
				>= 0.8f when Rearing.Gesture != "idle" => Rearing.Gesture,
				_ => "buck"
			};
		}
		observation = PrepareRearUp( null, pose );
	}

	RearUpSchedule PrepareRearUp( GameObject attacker, string pose )
	{
		var rear = GetSchedule<RearUpSchedule>();
		rear.Attacker = attacker;
		rear.Pose = pose;
		return rear;
	}

	GameObject FindRampageTarget()
	{
		const float radius = 4096 * Units.InchesPerUnit;
		bool nearest = Game.Random.Float() > 0.4f;
		float step = 0;
		if ( !nearest )
		{
			int people = Scene.GetAllComponents<BaseNpc>().Count( npc => npc.Active && npc is not MountedPawn { Animal: true } )
				+ Scene.GetAllComponents<PlayerController>().Count( player => player.Active );
			step = Game.Random.Float() / System.Math.Max( 1, people );
		}

		float chance = step, bestDistance = radius * radius;
		GameObject chosen = null;
		foreach ( var actor in Scene.FindInPhysics( new Sphere( WorldPosition, radius ) ) )
		{
			var npc = actor.GetComponent<BaseNpc>();
			if ( npc is MountedPawn { Animal: true } || npc is { Health: <= 0 }
				|| (!npc.IsValid() && !actor.GetComponent<PlayerController>().IsValid()) || !IsLiveTarget( actor ) ) continue;
			float distance = WorldPosition.DistanceSquared( actor.WorldPosition );
			if ( distance > bestDistance || !HasLineOfSight( actor ) ) continue;
			if ( nearest )
			{
				chosen = actor;
				bestDistance = distance;
			}
			else
			{
				chosen ??= actor;
				if ( Game.Random.Float() <= chance ) return actor;
				chance += step;
			}
		}
		return chosen;
	}

	void ChargeAt( GameObject target )
	{
		if ( !IsLiveTarget( target ) || target.GetComponent<BaseNpc>() is { Health: <= 0 } ) target = FindRampageTarget();
		if ( !target.IsValid() ) return;
		var charge = GetSchedule<ChargeSchedule>();
		charge.Target = target;
		observation = charge;
	}

	sealed class ChargeSchedule : AnimalRunSchedule
	{
		public GameObject Target { get; set; }
		public override int Priority => SchedulePriorities.Survival;
		public override bool Interruptible => false;
		protected override bool ShouldCancel() => !IsLiveTarget( Target );
		protected override void OnStart()
		{
			base.OnStart();
			AddTask( new MoveToTask( Target, 70 * Units.InchesPerUnit ) { Speed = Npc.Movement.RunSpeed } );
		}
	}

	sealed class RearUpSchedule : BaseSchedule
	{
		public GameObject Attacker { get; set; }
		public string Pose { get; set; }
		public override int Priority => SchedulePriorities.Survival;
		public override bool Interruptible => false;

		protected override void OnStart()
		{
			var animal = (MountedPawn)Npc;
			var reaction = animal.Rearing;
			animal.Movement.Stop();
			animal.PlayGesture( Pose );
			if ( Pose != "gore" && (Pose != "idle" || Attacker.IsValid()) ) animal.PlayVoice( reaction.Trumpet, false, interrupt: true );
			float duration = Pose switch { "idle" => reaction.IdleDuration, "buck" => reaction.StompDuration, "gore" => reaction.GoreDuration, _ => reaction.Duration };
			float delay = Game.Random.Float( 0.5f, 1.5f );
			AddTask( new WaitTask( delay ) );
			AddTask( new AlarmTask( duration - delay, this ) );
		}

		sealed class AlarmTask( float remaining, RearUpSchedule rear ) : WaitTask( remaining )
		{
			protected override void OnStart()
			{
				base.OnStart();
				var animal = (MountedPawn)Npc;
				foreach ( var obj in animal.Scene.FindInPhysics( new Sphere( animal.WorldPosition, animal.Rearing.AlarmRange ) ) )
					if ( obj.GetComponent<MountedPawn>() is { } witness && witness != animal ) witness.WitnessAnimalAttack( animal );
			}

			protected override void OnEnd()
			{
				if ( Status == TaskResult.Success ) ((MountedPawn)Npc).ChargeAt( rear.Attacker );
			}
		}
	}
}
