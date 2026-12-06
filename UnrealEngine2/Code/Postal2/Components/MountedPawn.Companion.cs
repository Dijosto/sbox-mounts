using Sandbox;
using Sandbox.Npcs.Schedules;
using Sandbox.Npcs.Tasks;

namespace UnrealEngine2.Postal2.Npcs;

public sealed partial class MountedPawn
{
	[Property] public float HurtIdleDuration { get; set; }
	[Property] public bool LimpsWhenOwnerHits { get; set; }
	[Property] public bool AlwaysLoyal { get; set; }
	const int MaxAffection = 130;
	bool hurtByOwner;
	int affection, meals;
	[Property] public Model DroppingModel { get; set; }
	TimeUntil nextAffectionLoss;
	bool excited, wantsAttention;

	void RewardCompanion( GameObject thrower, int amount )
	{
		if ( CannotTrain ) return;
		var partner = prospectiveHero.IsValid() ? prospectiveHero : thrower;
		prospectiveHero = null;
		if ( Hero != partner )
		{
			Hero = partner;
			var player = partner.GetComponent<PlayerController>().IsValid();
			if ( player )
			{
				PlayerIsFriend = true;
				PlayerIsEnemy = false;
			}
			if ( AlwaysLoyal || !player ) affection = MaxAffection;
			else affection = quarry == partner ? -30 : 0;
		}
		affection = System.Math.Min( MaxAffection, affection + amount );
		if ( quarry == Hero && affection >= 0 ) quarry = null;
		excited = affection > 0;
		wantsAttention = affection == 0;
		nextAffectionLoss = 30;
	}

	bool HelpCompanion( GameObject target, bool defending )
	{
		if ( affection <= 0 || !Hero.IsValid() || target == Hero || ActiveSchedule is FetchSchedule { Carrying: true } ) return false;
		if ( !IsLiveTarget( target ) ) return false;
		if ( target.GetComponent<MountedPawn>() is { } pawn && (pawn.Hero == Hero || (!defending && pawn.PlayerIsFriend && Hero.GetComponent<PlayerController>().IsValid())) ) return false;
		if ( target == quarry || ActiveSchedule is DogAttackSchedule attack && attack.Target == target ) return true;
		EndCurrentSchedule();
		danger = null;
		quarry = target;
		return true;
	}

	void UpdateCompanion()
	{
		if ( !Hero.IsValid() ) affection = 0;
		else if ( affection > 0 && nextAffectionLoss <= 0 )
		{
			if ( ActiveSchedule is CompanionSchedule && meals > 0 ) TryLeaveDropping();
			if ( affection < MaxAffection )
			{
				affection--;
				wantsAttention |= affection is 0 or 8 or 20 || (excited && affection <= 20);
				excited = false;
			}
			if ( wantsAttention && ActiveSchedule is CompanionSchedule ) EndCurrentSchedule();
			nextAffectionLoss = 10;
		}

		if ( affection == 0 && (!Hero.IsValid() || !wantsAttention) )
		{
			LeaveCompanion();
			if ( ActiveSchedule is CompanionSchedule ) EndCurrentSchedule();
		}
	}

	void TryLeaveDropping()
	{
		var facing = Hero.GetComponent<PlayerController>()?.EyeTransform.Rotation ?? Hero.WorldRotation;
		if ( DroppingModel is null || Vector3.Dot( facing.Forward, Hero.WorldPosition - WorldPosition ) <= 0 ) return;
		var agent = GetComponent<NavMeshAgent>();
		var center = WorldPosition + Vector3.Up * agent.Height * 0.5f;
		var offset = (Vector3.Random.Normal * 0.75f - WorldRotation.Forward).WithZ( 0 ) * agent.Radius;
		var hit = Scene.Trace.Ray( center, center + offset + Vector3.Down * agent.Height ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger" ).Run();
		if ( !hit.Hit || hit.Body?.BodyType != PhysicsBodyType.Static ) return;
		var obj = new GameObject( true, "Dog dropping" );
		obj.WorldTransform = new( hit.HitPosition + Vector3.Up * (2 * Units.InchesPerUnit), Rotation.FromYaw( Game.Random.Float( 360 ) ), Game.Random.Float( 1, 1.25f ) );
		obj.AddComponent<ModelRenderer>().Model = DroppingModel;
		var lifetime = obj.AddComponent<TemporaryEffect>();
		lifetime.DestroyAfterSeconds = 1000;
		lifetime.WaitForChildEffects = false;
		obj.NetworkSpawn();
		meals--;
	}

	void LeaveCompanion()
	{
		Hero = null;
		meals = 0;
		PlayerIsFriend = false;
		hurtByOwner = false;
	}

	sealed class AskForAttentionSchedule : BaseSchedule
	{
		public override int Priority => SchedulePriorities.Ambient;
		protected override bool ShouldCancel() => !((MountedPawn)Npc).wantsAttention || !IsLiveTarget( ((MountedPawn)Npc).Hero );

		protected override void OnStart()
		{
			var dog = (MountedPawn)Npc;
			dog.Animation.SetLookTarget( dog.Hero );
			do
			{
				AddTask( new WaitTask( Game.Random.Float() ) );
				AddTask( new PlayTask( "bark", dog.BarkDuration ) );
			}
			while ( Game.Random.Float() < 0.5f );
		}

		protected override void OnEnd()
		{
			var dog = (MountedPawn)Npc;
			dog.wantsAttention = false;
			if ( dog.affection == 0 ) dog.LeaveCompanion();
			Npc.Animation.ClearLookTarget();
		}
	}

	sealed class CompanionSchedule : BaseSchedule
	{
		const float NearHero = 450 * Units.InchesPerUnit;
		bool restingHurt, dispersing;
		public bool RespondsToSpeech { get; private set; }

		protected override bool ShouldCancel()
		{
			var dog = (MountedPawn)Npc;
			return !dog.Hero.IsValid() || (restingHurt && !dog.hurtByOwner && dog.Health >= dog.MaxHealth)
				|| ((restingHurt || dispersing) && dog.WorldPosition.DistanceSquared( dog.Hero.WorldPosition ) >= NearHero * NearHero);
		}

		public override int Priority => SchedulePriorities.Ambient;
		protected override void OnStart()
		{
			var dog = (MountedPawn)Npc;
			if ( dog.WorldPosition.DistanceSquared( dog.Hero.WorldPosition ) < NearHero * NearHero )
			{
				RespondsToSpeech = true;
				restingHurt = dog.hurtByOwner || (dog.Health < dog.MaxHealth && dog.HurtIdleDuration > 0 && Game.Random.Float() < 0.4f);
				if ( restingHurt )
				{
					dog.Animation.SetLookTarget( dog.Hero );
					dog.PlayGesture( "limp" );
					if ( dog.Whimper is not null ) dog.PlayVoice( dog.Whimper, false );
				}
				AddTask( new WaitTask( restingHurt ? dog.HurtIdleDuration : 0.5f ) );
				return;
			}

			bool running = dog.excited || dog.affection > 20;
			RespondsToSpeech = running;
			var speed = running ? dog.Movement.RunSpeed
				: dog.affection > 8 ? dog.TrotSpeed : dog.Movement.WalkSpeed;
			AddTask( new FollowHeroTask( this, dog.Hero, Game.Random.Float( 70, 470 ) * Units.InchesPerUnit ) { Speed = speed } );
		}

		sealed class FollowHeroTask( CompanionSchedule follow, GameObject hero, float radius ) : MoveToTask( hero, radius )
		{
			protected override void OnEnd()
			{
				base.OnEnd();
				if ( Status != TaskResult.Success || !hero.IsValid() ) return;
				const float range = 250 * Units.InchesPerUnit;
				var spot = Npc.WorldPosition + Vector3.Random.Normal.WithZ( 0 ) * range;
				if ( ((MountedPawn)Npc).DogWalkPoint( spot, range ) is not { } destination ) return;
				follow.dispersing = true;
				follow.RespondsToSpeech = false;
				follow.AddTask( new MoveToTask( destination, 70 * Units.InchesPerUnit ) { Speed = Npc.Movement.WalkSpeed } );
			}
		}
		protected override void OnEnd()
		{
			dispersing = false;
			((MountedPawn)Npc).hurtByOwner = false;
			if ( !restingHurt ) return;
			restingHurt = false;
			((MountedPawn)Npc).PlayGesture( "gesture_end" );
			Npc.Animation.ClearLookTarget();
		}
	}
}
