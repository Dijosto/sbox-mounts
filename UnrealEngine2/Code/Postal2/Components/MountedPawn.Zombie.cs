using Sandbox;
using Sandbox.Npcs;
using Sandbox.Npcs.Schedules;
using Sandbox.Npcs.Tasks;

namespace UnrealEngine2.Postal2.Npcs;

public sealed partial class MountedPawn
{
	[Property] public bool Zombie { get; set; }
	[Property] public float SwipeRange { get; set; }
	[Property] public string[] ZombieMoans { get; set; }

	TimeUntil? reportZombieAt;

	void ReportZombie()
	{
		foreach ( var obj in Scene.FindInPhysics( new Sphere( EyePosition, ReportLooksRadius ) ) )
		{
			if ( obj.GetComponent<MountedPawn>() is not { WitnessSafeDistance: > 0, Health: > 0 } witness
				|| witness.Zombie || witness.opponent.IsValid() || witness.ActiveSchedule?.Priority >= SchedulePriorities.Survival || !witness.CanWitness( GameObject ) ) continue;
			if ( witness.HasUsableWeapon )
			{
				witness.GetComponent<CarriedAccessories>()?.Drop();
				witness.Confront( GameObject );
				witness.Vocalize( witness.AttackAnimal );
			}
			else witness.FleeFromThreat( GameObject );
		}
	}

	bool CanHunt( GameObject target )
	{
		if ( !target.IsValid() || target == Hero || target == GameObject || target.Tags.Has( "postal2_headdog" )
			|| (!Hero.IsValid() && target.Tags.Has( "postal2_cowboss" )) ) return false;
		if ( target.GetComponent<BaseNpc>() is not { } npc ) return target.GetComponent<PlayerController>().IsValid();
		return npc.Health > 0 && (npc is not MountedPawn { Zombie: true } zombie || !zombie.opponent.IsValid()
			|| zombie.opponent == GameObject || zombie.opponent == Hero);
	}

	BaseSchedule SelectZombiePursuit()
	{
		if ( !IsLiveTarget( opponent ) || opponent == Hero || opponent.GetComponent<BaseNpc>() is { Health: <= 0 } )
		{
			var target = Senses?.FindBestTarget();
			opponent = CanHunt( target ) ? target : null;
			if ( opponent is null ) return null;
			GetComponent<CarriedAccessories>()?.Drop();
			Vocalize( ZombieMoans );
		}
		return GetSchedule<ZombiePursuitSchedule>();
	}

	sealed class ZombiePursuitSchedule : BaseSchedule
	{
		public override int Priority => SchedulePriorities.Combat;

		protected override void OnStart()
		{
			var zombie = (MountedPawn)Npc;
			Npc.Animation.SetLookTarget( zombie.opponent );
			AddTask( new MoveToTask( zombie.opponent, zombie.SwipeRange ) { Speed = Npc.Movement.WalkSpeed } );
		}

		protected override bool ShouldCancel() => !IsLiveTarget( ((MountedPawn)Npc).opponent );
		protected override void OnEnd() => Npc.Animation.ClearLookTarget();
	}
}
