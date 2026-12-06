using Sandbox;
using Sandbox.Npcs;
using Sandbox.Npcs.Schedules;
using Sandbox.Npcs.Tasks;

namespace UnrealEngine2.Postal2.Npcs;

public sealed partial class MountedPawn
{
	[Property] public bool AnswersQuestions { get; set; }
	[Property] public float IdleFartChance { get; set; }
	[Property] public string[] FartSounds { get; set; }
	[Property] public VoiceLine[] PleasureResponses { get; set; }
	[Property] public float GrossThingRange { get; set; }
	[Property] public bool NoticesGrossThings { get; set; }
	[Property] public float IdleSneezeChance { get; set; }
	[Property] public VoiceLine[] Sneezes { get; set; }
	[Property] public CatchableCat Cat { get; set; }
	[Property] public float CatScareSpeed { get; set; }
	[Property] public string[] CallCat { get; set; }
	[Property] public string[] HateCat { get; set; }

	internal void BumpedBy( BaseNpc npc )
	{
		var running = ActiveSchedule is EscapeSchedule;
		if ( npc is MountedPawn person )
		{
			if ( !running && Cat.FriendlyCalls )
			{
				if ( Game.Random.Float() < 0.16f ) person.Vocalize( person.CallCat );
			}
			else if ( (person.Police || person.Authority) && Game.Random.Float() < 0.16f )
				person.Vocalize( person.HateCat );
			else if ( Game.Random.Float() < (running ? 0.03f : 0.16f) )
				person.Vocalize( Game.Random.Float() < 0.5f ? person.CallCat : person.HateCat );
		}

		if ( running || danger.IsValid() ) return;
		danger = npc.GameObject;
		EndCurrentSchedule();
	}

	internal bool CanConverse => AnswersQuestions && !vomiting && !kicking && !opponent.IsValid() && !danger.IsValid()
		&& !(ActiveSchedule?.Priority >= SchedulePriorities.Combat);

	[Property] public string Gang { get; set; }
	[Property] public float SafeDistance { get; set; }
	[Property] public float FriendlyDamageRemaining { get; set; }
	GameObject danger;
	const int BurningRun = -1;
	[Sync( SyncFlags.FromHost ), Change( nameof( OnScaredRunChanged ) )] int ScaredRun { get; set; }

	void OnScaredRunChanged( int before, int after )
	{
		if ( !Renderer.IsValid() ) return;
		var parameters = Renderer.Animation.Parameters;
		parameters.TrySet( "scared_run", after != 0 ? 1f : 0f );
		parameters.TrySet( "scared_style", after == BurningRun ? -1f : System.Math.Max( 0, after - 1 ) );
	}

	void NoticeAttacker( IDamageable.DamageEvent hit )
	{
		if ( Zombie )
		{
			if ( !Stationary && hit.AcceptedDamage > 0 && opponent != hit.Instigator && Hunt( hit.Instigator ) )
				EndCurrentSchedule();
			return;
		}
		if ( (SafeDistance <= 0 && BiteDamage <= 0 && FarFirearm is null && !Cat.IsValid() && CowCalmDownChance < 0 && Rearing is null) || Stationary ) return;
		var attacker = hit.Instigator;
		if ( !attacker.IsValid() || attacker == GameObject ) return;
		var player = attacker.GetComponent<PlayerController>();
		var pawn = attacker.GetComponent<BaseNpc>();
		if ( !player.IsValid() && !pawn.IsValid() ) return;
		if ( Rearing is not null )
		{
			if ( hit.AcceptedDamage <= 0 ) return;
			if ( (ActiveSchedule as RearUpSchedule ?? observation as RearUpSchedule) is { } reacting )
			{
				if ( !IsLiveTarget( reacting.Attacker ) ) reacting.Attacker = attacker;
				return;
			}
			if ( ActiveSchedule is ChargeSchedule charge )
			{
				if ( charge.Target == attacker ) return;
				EndCurrentSchedule();
				ChargeAt( attacker );
			}
			else
			{
				EndCurrentSchedule();
				observation = PrepareRearUp( attacker, Rearing.Gesture );
			}
			return;
		}
		if ( CowCalmDownChance >= 0 )
		{
			if ( hit.AcceptedDamage > 0 ) ScareCow();
			return;
		}
		if ( HandleDervishHit( attacker, hit.AcceptedDamage ) ) return;
		if ( ShockCycle > 0 && (shockSource.IsValid() || CowerRate != 0) )
		{
			if ( CowerRate > 0 && hit.AcceptedDamage > 0 && Crying is { Length: > 0 } )
				PlayVoice( Game.Random.FromArray( Crying ).Path, false, interrupt: true );
			return;
		}
		if ( BiteDamage > 0 )
		{
			Retaliate( attacker );
			return;
		}
		if ( player.IsValid() && FriendlyDamageRemaining > 0 )
		{
			FriendlyDamageRemaining -= hit.AcceptedDamage;
			if ( FriendlyDamageRemaining > 0 ) return;
		}
		if ( SameGang( pawn as MountedPawn ) ) return;
		if ( Health >= FleeBelowHealth && HasUsableWeapon )
		{
			if ( (Police || Authority) && pawn is MountedPawn ally && (ally.Authority || ally.FriendOfAuthority) ) return;
			if ( Police && pawn is not MountedPawn { Animal: true } )
			{
				var weapon = hit.DamageInfo.Weapon?.GetComponent<BaseCombatWeapon>();
				bool threat = weapon is Weapons.Weapon postal ? postal.Violent : weapon.IsValid()
					|| hit.DamageInfo.Tags.Has( "bullet" ) || hit.DamageInfo.Tags.Has( "buckshot" );
				if ( !threat ) return;
			}
			if ( opponent == attacker ) return;
			opponent = attacker;
			EndCurrentSchedule();
			return;
		}
		if ( ActiveSchedule is BegSchedule )
		{
			if ( Crying is { Length: > 0 } ) PlayVoice( Game.Random.FromArray( Crying ).Path, false, interrupt: true );
			if ( !hit.DamageInfo.Tags.Has( "shock" ) && Game.Random.Float() >= Health / MaxHealth * 0.25f ) return;
			danger = attacker;
			EndCurrentSchedule();
			return;
		}
		if ( ActiveSchedule is EscapeSchedule escape && escape.Attacker == attacker ) return;
		opponent = null;
		if ( BegChance > 0 && !hit.DamageInfo.Tags.Has( "shock" ) && Game.Random.Float() < BegChance )
		{
			danger = null;
			var beg = GetSchedule<BegSchedule>();
			beg.Attacker = attacker;
			EndCurrentSchedule();
			observation = beg;
			return;
		}
		if ( SafeDistance > 0 && pawn is not MountedPawn { Authority: true } && Game.Random.Float() < 0.1f )
		{
			danger = null;
			EndCurrentSchedule();
			SearchForPolice( attacker, attacker.WorldPosition, SafeDistance );
			return;
		}
		danger = attacker;
		EndCurrentSchedule();
	}

	protected override BaseSchedule SelectSchedule()
	{
		if ( shockSource.IsValid() ) return GetSchedule<ShockedSchedule>();
		if ( PanickingOnFire ) return GetSchedule<RunOnFireSchedule>();
		if ( flashReaction is not null ) return flashReaction;
		if ( caughtPickup.IsValid() ) return GetSchedule<CatchProjectileSchedule>();
		if ( blockingUntil > 0 ) return GetSchedule<BlockMeleeSchedule>();
		if ( scaredCowRuns > 0 ) return GetSchedule<ScaredCowSchedule>();
		if ( SelectStartleReaction() is { } reaction ) return reaction;
		if ( Zombie && !Stationary && SelectZombiePursuit() is { } pursuit ) return pursuit;
		if ( SelectGunfight() is { } gunfight ) return gunfight;
		if ( Cat.IsValid() && ActiveSchedule is not RestNearPersonSchedule && !danger.IsValid() && Senses.VisibleThreats.Count > 0 )
		{
			var runner = Senses.VisibleThreats[0];
			return EscapeOrFightDog( EscapeFrom( runner, Senses.SightRange ) );
		}
		if ( danger.IsValid() )
		{
			float distance = BiteDamage > 0 ? (WorldPosition - danger.WorldPosition).WithZ( 0 ).Length + Game.Random.Float( 300, 600 ) * Units.InchesPerUnit : SafeDistance;
			if ( Police ) distance = WitnessSafeDistance;
			var escape = EscapeFrom( danger, distance );
			if ( Cat.IsValid() )
			{
				if ( !IsLiveTarget( danger ) ) escape.NoisePosition = danger.GetBounds().Center;
				escape.Distance = WorldPosition.Distance( escape.NoisePosition ?? danger.WorldPosition ) + Senses.SightRange;
			}
			danger = null;
			return EscapeOrFightDog( escape );
		}
		if ( insultedBy.IsValid() ) return GetSchedule<InsultSchedule>();
		if ( lookForTrouble ) return GetSchedule<LookForTroubleSchedule>();
		if ( WitnessReaction() is { } alert ) return alert;
		if ( RecognitionRange > 0 && ActiveSchedule is not RecognizePlayerSchedule && retryRecognition <= 0 && Senses?.FindBestTarget() is { } target && target.GetComponent<PlayerController>().IsValid() )
		{
			var recognize = GetSchedule<RecognizePlayerSchedule>();
			recognize.Player = target;
			return recognize;
		}
		if ( PlayerIsEnemy && SafeDistance > 0 && Senses?.FindNearestVisible( Disposition.Fearful )?.GetComponent<PlayerController>() is { } player
			&& !HasViolentWeapon )
		{
			var offset = (WorldPosition - player.WorldPosition).WithZ( 0 );
			if ( GiveSpace( player.GameObject, player.EyeTransform.Rotation.Forward, offset, SafeDistance ) is { } shy ) return shy;
		}
		if ( hurtByOwner && Hero.IsValid() ) return GetSchedule<CompanionSchedule>();
		if ( fetchTarget.IsValid() && !fetchTarget.Inventory.IsValid() && (!IsLiveTarget( quarry ) || fetchTarget is FoodPickup && fetchPartner == quarry) )
			return GetSchedule<FetchSchedule>();
		if ( IsLiveTarget( quarry ) )
		{
			if ( ActiveSchedule is FetchSchedule fetch && fetch.IsFetchingFoodFrom( quarry ) ) return fetch;
			return GetSchedule<DogAttackSchedule>();
		}
		if ( HateGangTag is { Length: > 0 } && Senses.FindBestTarget() is { } enemy && HatesGang( enemy ) )
		{
			quarry = enemy;
			return GetSchedule<DogAttackSchedule>();
		}
		if ( IsLiveTarget( watchTarget ) ) return WatchPerson( watchTarget );
		if ( readyForThrow.Partner.IsValid() ) return GetSchedule<ReadyForThrowSchedule>();
		if ( ListeningToRequest ) return GetSchedule<ConversationSchedule>();
		if ( passerby.IsValid() ) return GetSchedule<GreetingSchedule>();
		if ( Hero.IsValid() && wantsAttention ) return GetSchedule<AskForAttentionSchedule>();
		if ( Hero.IsValid() && affection > 0 ) return GetSchedule<CompanionSchedule>();
		if ( kickBody.IsValid() ) return GetSchedule<KickBodySchedule>();
		if ( searchBody.IsValid() ) return GetSchedule<SearchBodySchedule>();
		if ( Cat is { Resting: true } ) return GetSchedule<RestNearPersonSchedule>();
		if ( catPartner.IsValid() ) return GetSchedule<InvestigateCatSchedule>();
		if ( ActiveSchedule is null && !Stationary && !Hero.IsValid() && RestDurations.Loop > 0 && Game.Random.Float() < 0.4f )
			return GetSchedule<IdleDogSchedule>();
		if ( ActiveSchedule is null )
		{
			remainingPatience = null;
			if ( DrawWeaponWhenIdle || RiotMode ) DrawFirearm();
			else if ( HolsterFrequency > 0 && inventory.IsValid() && inventory.ActiveItem is BaseCombatWeapon
				&& Game.Random.Float() <= HolsterFrequency ) inventory.Switch( null, allowHolster: true );
			ReportDrawnWeapon();
		}
		if ( ActiveSchedule is PhoneCallSchedule ongoing ) return ongoing;
		if ( Stationary ) return GetSchedule<IdleSchedule>();
		if ( ActiveSchedule is null && Phone.IsValid() && Game.Random.Float() < Call.Chance ) return GetSchedule<PhoneCallSchedule>();
		if ( ActiveSchedule is null && Grazing is not null && ChooseGrazing() is { } grazing ) return grazing;
		return Animal || Zombie ? GetSchedule<WanderSchedule>() : GetSchedule<BystanderWanderSchedule>();
	}

	Vector3? FindStepDestination( Vector3 goal, GameObject ignore = null )
	{
		var agent = GetComponent<NavMeshAgent>();
		if ( !agent.IsValid() ) return null;
		var center = Vector3.Up * (agent.Height * 0.5f);
		var ray = Scene.Trace.Ray( WorldPosition + center, goal + center ).Radius( agent.Radius )
			.IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger" );
		if ( ignore.IsValid() ) ray = ray.IgnoreGameObjectHierarchy( ignore );
		var trace = ray.Run();
		return trace.StartedSolid ? null : Scene.NavMesh.GetClosestPoint( trace.EndPosition - center, agent.Radius );
	}

	sealed class BystanderWanderSchedule : WanderSchedule
	{
		protected override void OnStart()
		{
			var pawn = (MountedPawn)Npc;
			if ( pawn.FartSounds is { Length: > 0 } sounds && Game.Random.Float() < pawn.IdleFartChance )
			{
				pawn.Movement.Stop();
				pawn.NotifyGrossThing();
				PlaySoundAt( Game.Random.FromArray( sounds ), pawn.WorldPosition, distance: 128 * Units.InchesPerUnit, pitch: Game.Random.Float( 0.96f, 1.04f ) );
				AddTask( new WaitTask( 1 ) );
				if ( pawn.PleasureResponses is { Length: > 0 } responses )
					AddTask( new VoiceLineTask( Game.Random.FromArray( responses ) ) );
				AddTask( new WaitTask( Game.Random.Float() ) );
				return;
			}
			if ( pawn.IdleSneezeChance > 0 && Game.Random.Float() < pawn.IdleSneezeChance )
			{
				bool walking = Game.Random.Float() < 0.5f;
				pawn.PlayGesture( walking ? "pl_walk_sneeze" : "pl_s_sneeze" );
				var line = pawn.Sneezes is { Length: > 0 } lines ? Game.Random.FromArray( lines ) : default;
				if ( line.Path is not null ) pawn.PlayVoice( line.Path, false );
				if ( !walking )
				{
					AddTask( new WaitTask( line.Duration + Game.Random.Float() ) );
					return;
				}
			}
			base.OnStart();
			if ( !Npc.Renderer.Animation.Parameters.TryGetFloat( "glance_direction", out _ ) ) return;
			int roll = Game.Random.Int( 0, 9 );
			if ( roll < 4 ) AddTask( new GlanceTask( System.Math.Min( roll, 2 ) ) );
		}
	}

	sealed class GlanceTask( int direction ) : BaseTask
	{
		protected override TaskResult OnUpdate()
		{
			((MountedPawn)Npc).Glance( direction );
			return TaskResult.Success;
		}
	}

	internal bool CanCatchCat => !(ActiveSchedule?.Priority >= SchedulePriorities.Survival)
		|| ActiveSchedule is EscapeSchedule { Hissing: true };

	EscapeSchedule EscapeFrom( GameObject attacker, float distance )
	{
		var escape = GetSchedule<EscapeSchedule>();
		escape.Attacker = attacker;
		escape.NoisePosition = null;
		escape.Distance = distance;
		return escape;
	}

	sealed class HissTask( EscapeSchedule escape, float duration ) : WaitTask( duration )
	{
		protected override void OnStart()
		{
			base.OnStart();
			escape.Hissing = true;
			Npc.Animation.SetLookTarget( escape.Attacker );
			((MountedPawn)Npc).PlayHiss();
		}

		protected override void OnEnd()
		{
			escape.Hissing = false;
			Npc.Animation.ClearLookTarget();
		}
	}

	class EscapeSchedule : BaseSchedule
	{
		public GameObject Attacker { get; set; }
		public bool Hissing { get; set; }
		public Vector3? NoisePosition { get; set; }
		public float Distance { get; set; }
		public override int Priority => SchedulePriorities.Survival;
		public override bool Interruptible => false;
		protected override bool ShouldCancel() => !NoisePosition.HasValue && !IsLiveTarget( Attacker );

		protected override void OnEnd()
		{
			NoisePosition = null;
			((MountedPawn)Npc).ScaredRun = 0;
		}

		protected override void OnStart()
		{
			if ( ShouldCancel() ) return;
			if ( Npc is MountedPawn { SafeDistance: > 0, Animal: false } bystander )
			{
				bystander.GetComponent<CarriedAccessories>()?.Drop();
				bystander.TossWeapon();
			}
			if ( Npc is MountedPawn { Cat: not null } cat )
			{
				if ( cat.hissBeforeEscape )
				{
					cat.hissBeforeEscape = false;
					AddTask( new HissTask( this, cat.Cat.HissDuration ) );
				}
				else cat.Vocalize( cat.HurtSounds );
			}
			var origin = NoisePosition ?? Attacker.WorldPosition;
			var offset = (GameObject.WorldPosition - origin).WithZ( 0 );
			float distance = Distance;
			if ( offset.Length >= distance ) return;
			var away = offset.Length > 0 ? offset.Normal : GameObject.WorldRotation.Forward;
			var point = GameObject.WorldPosition + away * (distance - offset.Length);
			if ( Npc.Movement.ProjectPoint( point ) is { } target )
			{
				var pawn = (MountedPawn)Npc;
				if ( pawn.Renderer.Animation.Parameters.TryGetFloat( "scared_run", out _ ) )
				{
					var threat = (origin - pawn.WorldPosition).Normal;
					pawn.ScaredRun = pawn.Animal || threat.Dot( pawn.WorldRotation.Forward ) < -0.5f ? 1 : Game.Random.Int( 2, 3 );
				}
				AddEscapeMove( new MoveToTask( target ) { Speed = Npc.Movement.RunSpeed } );
			}
		}

		protected virtual void AddEscapeMove( MoveToTask move ) => AddTask( move );
	}
}
