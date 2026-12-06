using Sandbox;
using Sandbox.Npcs;
using Sandbox.Npcs.Layers;
using Sandbox.Npcs.Schedules;
using Sandbox.Npcs.Tasks;
using System.Linq;

namespace UnrealEngine2.Postal2.Npcs;

public sealed partial class MountedPawn
{
	[Property] public int BiteDamage { get; set; }
	[Property] public string[] Barks { get; set; }
	[Property] public float BarkDuration { get; set; }
	[Property] public string SniffSound { get; set; }
	[Property] public float PounceSpeed { get; set; }
	[Property] public string[] PounceSounds { get; set; }
	[Property] public float JumpDuration { get; set; }
	[Property] public float PounceDuration { get; set; }
	[Property] public float BiteDuration { get; set; }
	[Property] public string Whimper { get; set; }
	[Property] public string BiteSound { get; set; }
	[Property] public bool DogFriend { get; set; }
	[Property] public string HateGangTag { get; set; }
	bool HatesGang( GameObject other ) => HateGangTag is { Length: > 0 } && other.GetComponent<MountedPawn>()?.Gang == HateGangTag;
	[Property] public bool FleesAttackingCats { get; set; }
	[Property] public bool SparesDogFriends { get; set; }
	[Property] public bool CannotTrain { get; set; }
	[Property] public GameObject Hero { get; set; }
	GameObject quarry, pounceTarget;
	bool pouncing;

	[Property] public float TrotSpeed { get; set; }
	[Property] public string AnimalClass { get; set; }
	[Property] public GameObject Mouth { get; set; }
	[Property] public GameObject FoodCrumbs { get; set; }
	BaseInventoryItem fetchTarget;
	GameObject fetchPartner;
	GameObject prospectiveHero;
	(GameObject Partner, bool ReturnedItem) readyForThrow;

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void PlayFoodCrumbs()
	{
		if ( !Application.IsDedicatedServer && Mouth.IsValid() ) FoodCrumbs?.Clone( global::Transform.Zero, Mouth );
	}

	internal static void OnPickupCollision( BaseInventoryItem item, Collision collision, ref GameObject thrower )
	{
		if ( !Networking.IsHost || !thrower.IsValid() || collision.Other.IsTrigger ) return;
		if ( collision.Contact.Point.z >= item.WorldPosition.z || System.MathF.Abs( collision.Contact.Normal.z ) < 0.7f ) return;
		var support = collision.Other.GameObject;
		if ( support.GetComponentInParent<BaseNpc>().IsValid() || support.GetComponentInParent<PlayerController>().IsValid() ) return;

		MountedPawn closest = null;
		var food = item as FoodPickup;
		float range = food?.NoticeRadius ?? 2048 * Units.InchesPerUnit;
		float rangeSquared = range * range;
		foreach ( var dog in item.Scene.GetAllComponents<MountedPawn>() )
		{
			if ( !dog.Mouth.IsValid() || dog.Health <= 0 ) continue;
			if ( item is Weapons.Weapon weapon && !string.Equals( dog.AnimalClass, weapon.FetchAnimalClass, System.StringComparison.OrdinalIgnoreCase ) ) continue;
			var distance = dog.WorldPosition.DistanceSquared( item.WorldPosition );
			if ( distance >= rangeSquared ) continue;
			if ( food is not null ) dog.ConsiderPickup( item, thrower );
			else
			{
				closest = dog;
				rangeSquared = distance;
			}
		}
		closest?.ConsiderPickup( item, thrower );
		thrower = null;
	}

	void ConsiderPickup( BaseInventoryItem item, GameObject thrower )
	{
		if ( affection <= 0 && ActiveSchedule is AskForAttentionSchedule ) EndCurrentSchedule();
		if ( Hero.IsValid() && Hero != thrower || ActiveSchedule is FetchSchedule { StartedPickup: true } || danger.IsValid() ) return;
		var attacker = ActiveSchedule is DogAttackSchedule attack ? attack.Target : quarry;
		if ( attacker.IsValid() )
		{
			if ( item is not FoodPickup || attacker != thrower ) return;
		}
		else if ( ActiveSchedule?.Priority >= SchedulePriorities.Combat ) return;
		readyForThrow = default;
		EndCurrentSchedule();
		quarry = attacker;
		fetchTarget = item;
		fetchPartner = thrower;
		if ( !Hero.IsValid() && (!prospectiveHero.IsValid() || thrower.GetComponent<PlayerController>().IsValid()) ) prospectiveHero = thrower;
		Vocalize( Barks );
	}

	sealed class FetchSchedule : BaseSchedule
	{
		BaseInventoryItem target;
		GameObject partner, mouth;
		public bool StartedPickup { get; private set; }
		public bool Carrying => target.IsValid() && mouth.IsValid() && target.GameObject.Parent == mouth;
		public bool IsFetchingFoodFrom( GameObject attacker ) => partner == attacker && target is FoodPickup;
		public override int Priority => SchedulePriorities.Ambient;
		protected override bool ShouldCancel() => !partner.IsValid() || !mouth.IsValid()
			|| (target is not null && (!target.IsValid() || target.Inventory.IsValid()));

		protected override void OnStart()
		{
			var dog = (MountedPawn)Npc;
			StartedPickup = false;
			target = dog.fetchTarget;
			partner = dog.fetchPartner;
			mouth = dog.Mouth;
			dog.fetchTarget = null;
			dog.fetchPartner = null;
			if ( ShouldCancel() ) return;
			AddTask( new MoveToTask( target.GameObject, dog.GetComponent<NavMeshAgent>().Radius ) { Speed = dog.Movement.RunSpeed } );
			AddTask( new CollectTask( this ) );
		}

		protected override void OnEnd()
		{
			if ( !Carrying ) return;
			target.GameObject.SetParent( null, true );
			if ( target.GetComponent<Rigidbody>() is { } body ) body.Velocity = Vector3.Down * (200 * Units.InchesPerUnit);
		}

		sealed class ReturnPickupTask( GameObject partner, float radius ) : MoveToTask( partner, radius )
		{
			protected override void OnEnd()
			{
				base.OnEnd();
				if ( Status == TaskResult.Success ) ((MountedPawn)Npc).readyForThrow = (partner, true);
			}
		}

		sealed class CollectTask( FetchSchedule fetch ) : BaseTask
		{
			TimeUntil grab;
			protected override void OnStart()
			{
				fetch.StartedPickup = true;
				((MountedPawn)Npc).PlayGesture( "fetch_pickup" );
				grab = 0.2f;
			}

			protected override TaskResult OnUpdate()
			{
				if ( grab > 0 ) return TaskResult.Running;
				var item = fetch.target;
				var bone = fetch.mouth;
				var partner = fetch.partner;
				if ( !bone.IsValid() || !item.IsValid() || item.Inventory.IsValid() || item is BaseCombatWeapon { IsHeld: true } ) return TaskResult.Failed;
				var dog = (MountedPawn)Npc;
				var agent = dog.GetComponent<NavMeshAgent>();
				var center = dog.WorldPosition + Vector3.Up * (agent.Height * 0.5f);
				float reach = agent.Radius + 70 * Units.InchesPerUnit;
				if ( item.GameObject.GetBounds().ClosestPoint( center ).DistanceSquared( center ) > reach * reach )
				{
					// The throw can roll away during the grab. Take the nearest loose pickup still within reach.
					item = null;
					float nearest = float.MaxValue;
					foreach ( var obj in dog.Scene.FindInPhysics( new Sphere( center, reach ) ) )
					{
						var pickup = obj.GetComponentInParent<BaseInventoryItem>();
						if ( pickup is not (Weapons.Weapon or FoodPickup) || pickup.Inventory.IsValid()
							|| pickup.GetComponentInParent<MountedPawn>().IsValid() ) continue;
						float distance = pickup.WorldPosition.DistanceSquared( center );
						if ( distance >= nearest ) continue;
						nearest = distance;
						item = pickup;
					}
					if ( item is null ) return TaskResult.Failed;
					fetch.target = item;
				}
				if ( item is FoodPickup )
				{
					dog.PlayFoodCrumbs();
					dog.meals = System.Math.Min( 10, dog.meals + 1 );
					dog.Health = dog.MaxHealth;
					dog.RewardCompanion( partner, 15 );
					if ( !dog.quarry.IsValid() ) dog.readyForThrow = (partner, false);
					dog.PlayGesture( "fetch_pickup" );
					dog.Vocalize( dog.Barks );
					fetch.target = null; // Finish eating after the pickup has been consumed.
					item.GameObject.Destroy();
					fetch.AddTask( new WaitTask( 0.3f ) );
					return TaskResult.Success;
				}
				var scale = item.WorldScale;
				item.GameObject.SetParent( bone, false );
				item.LocalPosition = Vector3.Zero;
				item.LocalRotation = Rotation.FromPitch( -16000 * (360f / 65536) );
				item.WorldScale = scale;
				dog.RewardCompanion( partner, 5 );
				if ( partner.GetComponent<PlayerController>() is { } player )
					fetch.AddTask( new ReturnPickupTask( partner, agent.Radius + player.BodyRadius ) { Speed = dog.TrotSpeed } );
				return TaskResult.Success;
			}
		}
	}

	Vector3? DogWalkPoint( Vector3 goal, float range )
	{
		var agent = GetComponent<NavMeshAgent>();
		var height = Vector3.Up * (agent.Height * 0.5f);
		var start = WorldPosition + height;
		Vector3 Check( Vector3 from, Vector3 to, out Vector3 normal )
		{
			var hit = Scene.Trace.Ray( from, to ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger" ).Run();
			normal = hit.Normal.WithZ( 0 ).Normal;
			if ( hit.StartedSolid ) return from;
			return hit.Hit ? hit.EndPosition + normal * (1.3f * agent.Radius) : to;
		}

		var end = Check( start, goal + height, out var wall );
		float remaining = range - start.Distance( end );
		if ( wall.LengthSquared > 0 && remaining > 70 * Units.InchesPerUnit + agent.Radius )
		{
			var side = new Vector3( wall.y, -wall.x, 0 ) * remaining;
			var right = Check( end, end + side, out _ );
			var left = Check( end, end - side, out _ );
			float difference = right.DistanceSquared( end ) - left.DistanceSquared( end );
			end = difference > 0 || (difference == 0 && Game.Random.Int( 0, 1 ) == 0) ? right : left;
		}
		return Scene.NavMesh.GetClosestPoint( end - height, agent.Radius );
	}

	sealed class ReadyForThrowSchedule : BaseSchedule
	{
		GameObject partner;
		public bool Waiting { get; private set; }
		public override int Priority => SchedulePriorities.Ambient;
		protected override bool ShouldCancel() => !IsLiveTarget( partner );

		protected override void OnStart()
		{
			var dog = (MountedPawn)Npc;
			partner = dog.readyForThrow.Partner;
			if ( dog.readyForThrow.ReturnedItem )
			{
				const float range = 400 * Units.InchesPerUnit;
				var ahead = partner.WorldPosition + partner.WorldRotation.Forward * range;
				if ( dog.DogWalkPoint( ahead, range ) is { } point )
					AddTask( new MoveToTask( point, 70 * Units.InchesPerUnit ) { Speed = dog.TrotSpeed } );
			}
			dog.readyForThrow = default;
			AddTask( new JumpForThrowTask( this, dog.JumpDuration ) );
			int barks = Game.Random.Int( 2, 4 );
			for ( int i = 0; i < barks; i++ )
				AddTask( new PlayTask( "bark", dog.BarkDuration ) );
			AddTask( new PlayTask( null, 2 ) );
		}
		sealed class JumpForThrowTask( ReadyForThrowSchedule fetch, float duration ) : PlayTask( "fetch_jump", duration )
		{
			protected override void OnStart()
			{
				fetch.Waiting = true;
				Npc.Animation.SetLookTarget( fetch.partner );
				base.OnStart();
			}
		}

		protected override void OnEnd()
		{
			Waiting = false;
			Npc.Animation.ClearLookTarget();
		}
	}

	class PlayTask( string gesture, float duration ) : WaitTask( duration )
	{
		protected override void OnStart()
		{
			base.OnStart();
			var dog = (MountedPawn)Npc;
			if ( gesture is not null ) dog.PlayGesture( gesture );
			if ( gesture == "bark" ) dog.Vocalize( dog.Barks, interrupt: true );
			if ( gesture is null ) dog.Vocalize( dog.IdleSounds );
		}
		protected override TaskResult OnUpdate()
		{
			var result = base.OnUpdate();
			if ( result != TaskResult.Success || gesture is null ) return result;
			var dog = (MountedPawn)Npc;
			if ( dog.ActiveSchedule is not ReadyForThrowSchedule || !dog.Hero.IsValid() ) return result;
			const float range = 900 * Units.InchesPerUnit;
			if ( dog.WorldPosition.DistanceSquared( dog.Hero.WorldPosition ) > range * range )
				return TaskResult.Failed;
			var trace = dog.Scene.Trace.Ray( dog.EyePosition, dog.Hero.GetBounds().Center )
				.IgnoreGameObjectHierarchy( dog.GameObject ).IgnoreGameObjectHierarchy( dog.Hero ).WithoutTags( "trigger" ).Run();
			return trace.Hit ? TaskResult.Failed : TaskResult.Success;
		}
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void PlayGesture( string gesture ) => Renderer.Animation.Parameters.TryTrigger( gesture );

	public record struct DogRestDurations( float Down, float Loop, float Up );
	[Property] public DogRestDurations RestDurations { get; set; }
	[Sync( SyncFlags.FromHost ), Change( nameof( OnDogRestingChanged ) )] bool DogResting { get; set; }

	void OnDogRestingChanged( bool before, bool after ) => Renderer?.Animation.Parameters.TrySet( "resting", after );

	sealed class IdleDogSchedule : BaseSchedule
	{
		public override int Priority => SchedulePriorities.Ambient;
		protected override void OnStart()
		{
			var dog = (MountedPawn)Npc;
			if ( Game.Random.Float() < 0.5f )
			{
				do
				{
					AddTask( new WaitTask( dog.StandDuration ) );
					AddTask( new StandingDogTask( dog ) );
				} while ( Game.Random.Float() < 0.1f );
				return;
			}
			dog.DogResting = true;
			AddTask( new WaitTask( dog.RestDurations.Down ) );
			do AddTask( new PlayTask( null, dog.RestDurations.Loop ) );
			while ( Game.Random.Float() < 0.15f );
			AddTask( new StandUpTask( dog ) );
		}
		protected override void OnEnd() => ((MountedPawn)Npc).DogResting = false;
	}

	sealed class StandingDogTask( MountedPawn dog ) : BaseTask
	{
		TimeUntil sniffTime;

		protected override void OnStart()
		{
			if ( Game.Random.Float() < 0.5f ) dog.Vocalize( dog.IdleSounds, idle: true );
			if ( Game.Random.Float() < 0.4f )
			{
				if ( dog.SniffSound is not null ) dog.PlayVoice( dog.SniffSound, false, interrupt: true );
				sniffTime = dog.StandDuration;
			}
		}

		protected override TaskResult OnUpdate() => sniffTime > 0 ? TaskResult.Running : TaskResult.Success;
	}

	sealed class StandUpTask( MountedPawn dog ) : WaitTask( dog.RestDurations.Up )
	{
		protected override void OnStart()
		{
			base.OnStart();
			dog.DogResting = false;
		}
	}

	GameObject watchTarget;
	[Property] public float StandDuration { get; set; }
	[Property] public string[] Growls { get; set; }

	void NoticeCat( MountedPawn cat )
	{
		if ( Health <= 0 || ActiveSchedule is not (WanderSchedule or CompanionSchedule or IdleDogSchedule)
			|| danger.IsValid() || quarry.IsValid() || fetchTarget.IsValid() || Game.Random.Float() >= 0.75f ) return;
		EndCurrentSchedule();
		quarry = cat.GameObject;
	}

	internal void DogBumped( GameObject person, float height )
	{
		if ( Health <= 0 || person == prospectiveHero || !IsLiveTarget( person ) || GetComponent<Collider>() is not { } hull || height < hull.GetWorldBounds().Size.z ) return;
		if ( ActiveSchedule is WanderSchedule or CompanionSchedule or IdleDogSchedule && person != Hero
			&& person.GetComponent<MountedPawn>() is { } bystander && bystander.IsUnarmedUnderAttack() )
		{
			EndCurrentSchedule();
			quarry = person;
			return;
		}
		if ( Hero.IsValid() )
		{
			if ( Hero != person || affection <= 0 || ActiveSchedule is not CompanionSchedule ) return;
		}
		else if ( ActiveSchedule is not (WanderSchedule or IdleDogSchedule) || fetchTarget.IsValid() || quarry.IsValid() || danger.IsValid() ) return;

		EndCurrentSchedule();
		if ( GunCrazy ) quarry = person;
		else watchTarget = person;
	}

	bool IsUnarmedUnderAttack()
	{
		var attacker = ActiveSchedule is EscapeSchedule escape ? escape.Attacker : opponent ?? danger;
		return IsLiveTarget( attacker ) && !HasViolentWeapon;
	}

	internal void ReactToKickedBody( GameObject kicker )
	{
		if ( Health <= 0 || Hero.IsValid() || danger.IsValid() || quarry.IsValid() || observation is not null
			|| ActiveSchedule is not (WanderSchedule or IdleDogSchedule) ) return;
		if ( !IsLiveTarget( kicker ) ) kicker = null;
		bool growl = kicker?.GetComponent<MountedPawn>() is { Animal: true } || Game.Random.Float() < 0.6f;
		if ( !growl && kicker is null ) return;
		EndCurrentSchedule();
		if ( growl ) observation = WatchPerson( kicker );
		else quarry = kicker;
	}

	void ReactToDogSplash( GameObject source )
	{
		if ( !Networking.IsHost || Health <= 0 || !IsLiveTarget( source ) || source == GameObject
			|| ActiveSchedule is DogAttackSchedule or WatchPersonSchedule { Staring: false } or EscapeSchedule ) return;
		EndCurrentSchedule();
		watchTarget = source == Hero ? source : null;
		quarry = source == Hero ? null : source;
	}

	WatchPersonSchedule WatchPerson( GameObject target, bool alerted = false )
	{
		var watch = GetSchedule<WatchPersonSchedule>();
		watch.Person = target;
		watch.Alerted = alerted;
		return watch;
	}

	sealed class WatchPersonSchedule : BaseSchedule
	{
		public GameObject Person;
		public bool Alerted;
		public bool Staring { get; private set; }
		public override int Priority => Alerted ? SchedulePriorities.Alert : SchedulePriorities.Ambient;
		protected override bool ShouldCancel() => (Person is not null && !IsLiveTarget( Person )) || ((MountedPawn)Npc).observation == this;

		protected override void OnStart()
		{
			var dog = (MountedPawn)Npc;
			dog.watchTarget = null;
			Staring = false;
			if ( Person.IsValid() ) AddTask( new LookAtTask( Person ) );
			if ( !Alerted && (Person is null || Person != dog.Hero) )
			{
				AddTask( new WaitTask( Game.Random.Float( 0, 2 ) ) );
				AddTask( new GrowlTask( dog ) );
				return;
			}
			if ( Game.Random.Float() > 0.7f )
			{
				Staring = true;
				AddTask( new WaitTask( dog.StandDuration ) );
				return;
			}
			do
			{
				AddTask( new WaitTask( Game.Random.Float() ) );
				AddTask( new PlayTask( "bark", dog.BarkDuration ) );
			} while ( Game.Random.Float() < 0.5f );
		}

		protected override void OnEnd() => Npc.Animation.ClearLookTarget();
	}

	sealed class GrowlTask( MountedPawn dog ) : WaitTask( dog.StandDuration )
	{
		protected override void OnStart()
		{
			base.OnStart();
			dog.Vocalize( dog.Growls );
		}
	}

	void Retaliate( GameObject attacker )
	{
		if ( FleesAttackingCats && attacker.Tags.Has( "postal2_awcat" ) )
		{
			quarry = null;
			if ( ActiveSchedule is EscapeSchedule escape && escape.Attacker == attacker ) return;
			danger = attacker;
			EndCurrentSchedule();
			return;
		}
		if ( LimpsWhenOwnerHits && attacker == Hero )
		{
			if ( hurtByOwner ) return;
			EndCurrentSchedule();
			danger = quarry = null;
			hurtByOwner = true;
			return;
		}
		if ( SparesDogFriends && attacker.GetComponent<MountedPawn>() is { DogFriend: true } friend && friend.opponent != GameObject )
		{
			if ( !quarry.IsValid() && ActiveSchedule is not DogAttackSchedule )
			{
				Vocalize( HurtSounds );
				danger = attacker;
				EndCurrentSchedule();
			}
			return;
		}
		bool retreat = attacker == Hero || Game.Random.Float() < 0.25f;
		if ( !retreat && (quarry == attacker || ActiveSchedule is DogAttackSchedule attack && attack.Target == attacker) ) return;
		EndCurrentSchedule();
		danger = retreat ? attacker : null;
		quarry = attacker == Hero ? null : attacker;
	}

	sealed class DogAttackSchedule : BaseSchedule
	{
		public GameObject Target { get; private set; }
		public override int Priority => SchedulePriorities.Combat;
		public override bool Interruptible => false;
		protected override bool ShouldCancel() => !IsLiveTarget( Target );

		protected override void OnStart()
		{
			var dog = (MountedPawn)Npc;
			Target = dog.quarry;
			dog.quarry = null;
			dog.PlayVoice( dog.BiteSound, false, interrupt: true );
			AddTask( new BiteTask( Target ) );
		}
	}

	sealed class BiteTask( GameObject target ) : BaseTask
	{
		TimeUntil nextBite;
		float pounceRange;
		float radius;
		Vector3 destination;
		bool chasing;
		protected override void OnStart()
		{
			radius = Npc.GetComponent<NavMeshAgent>().Radius;
			pounceRange = Game.Random.Float( 200, 600 ) * Units.InchesPerUnit;
		}
		protected override TaskResult OnUpdate()
		{
			var dog = (MountedPawn)Npc;
			if ( nextBite > 0 ) return TaskResult.Running;
			if ( dog.pouncing )
			{
				dog.pounceTarget = null;
				dog.pouncing = false;
				if ( dog.caughtPickup.IsValid() ) return TaskResult.Success;
				chasing = false;
			}
			if ( dog.TryBite( target ) )
			{
				dog.Movement.Stop();
				chasing = false;
				nextBite = dog.BiteDuration;
				return TaskResult.Running;
			}

			var offset = target.WorldPosition - dog.WorldPosition;
			if ( dog.PounceSpeed > 0 && offset.LengthSquared <= pounceRange * pounceRange && !dog.Scene.Trace.Ray( dog.EyePosition, target.GetBounds().Center )
				.IgnoreGameObjectHierarchy( dog.GameObject ).IgnoreGameObjectHierarchy( target ).WithoutTags( "trigger" ).Run().Hit )
			{
				dog.pounceTarget = target;
				dog.pouncing = true;
				dog.PlayGesture( "pounce" );
				if ( dog.PounceSounds is { Length: > 0 } )
					dog.PlayVoice( Game.Random.FromArray( dog.PounceSounds ), false, interrupt: true );
				// Commit to the charge so crowd avoidance cannot steer around the intended contact.
				dog.Movement.Stop();
				dog.Launch( offset.WithZ( 0 ).Normal * dog.PounceSpeed );
				nextBite = dog.PounceDuration;
				return TaskResult.Running;
			}

			// Equipped models can extend well beyond the body the dog needs to reach.
			if ( !chasing || destination.DistanceSquared( target.WorldPosition ) > radius * radius )
			{
				chasing = true;
				destination = target.WorldPosition;
				dog.Movement.MoveTo( destination, radius, dog.Movement.RunSpeed, target );
				return TaskResult.Running;
			}
			return dog.Movement.Status == MovementLayer.MovementStatus.Moving ? TaskResult.Running : TaskResult.Failed;
		}
		protected override void OnEnd()
		{
			var dog = (MountedPawn)Npc;
			dog.pouncing = false;
			dog.pounceTarget = null;
			Npc.Movement.Stop();
		}
	}

	internal void PounceContact( GameObject other, Vector3 point )
	{
		if ( !pounceTarget.IsValid() || other.GetComponentInParent<IDamageable>() is not { } victim
			|| victim != pounceTarget.GetComponentInChildren<IDamageable>() ) return;
		pounceTarget = null;
		DamageBite( victim, point );
	}

	bool TryBite( GameObject victim )
	{
		if ( !IsLiveTarget( victim ) ) return false;
		var start = EyePosition;
		var collider = victim.GetComponentInChildren<Collider>();
		if ( !collider.IsValid() ) return false;
		var bounds = collider.GetWorldBounds();
		var aim = bounds.Center.WithZ( start.z.Clamp( bounds.Mins.z, bounds.Maxs.z ) );
		var reach = Renderer.Model.Bounds.Maxs.x * Renderer.WorldScale.x;
		if ( bounds.ClosestPoint( start ).DistanceSquared( start ) > reach * reach ) return false;
		var end = start + (aim - start).Normal * reach;
		var hit = Scene.Trace.Ray( start, end ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger" ).Run();
		if ( !hit.Hit || hit.GameObject.GetComponentInParent<IDamageable>() is not { } target || target != victim.GetComponentInChildren<IDamageable>() ) return false;
		PlayBite();
		DamageBite( target, hit.EndPosition );
		return true;
	}

	void DamageBite( IDamageable target, Vector3 point )
	{
		var damage = new DamageInfo( BiteDamage, GameObject, GameObject ) { Position = point };
		damage.Tags.Add( "slash" );
		target.OnDamage( damage );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void PlayBite()
	{
		Renderer.Animation.Parameters.TryTrigger( "bite" );
		if ( !Application.IsDedicatedServer && BiteSound is not null ) StartVoice( BiteSound, false );
	}
}
