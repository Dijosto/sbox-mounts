using Sandbox;
using Sandbox.Animation;
using Sandbox.Npcs;
using Sandbox.Npcs.Schedules;
using Sandbox.Npcs.Tasks;

namespace UnrealEngine2.Postal2.Npcs;

public sealed partial class MountedPawn : BaseNpc, Component.IDamageable
{
	[Property] public bool ForbidRagdoll { get; set; }
	[Property] public bool Stationary { get; set; }
	[Property] public string DeathGraph { get; set; }

	[Property] public bool Complains { get; set; }
	[Property] public string[] DeathSounds { get; set; }
	[Property] public string[] IdleSounds { get; set; }
	[Property] public Vector2 IdleInterval { get; set; }
	[Property] public bool UsesZombieController { get; set; }
	[Property] public Vector2 PainInterval { get; set; }
	[Property] public float IdleChance { get; set; }
	[Property] public float HitStrength { get; set; } = 1;
	[Property] public int RandomHitPoses { get; set; }
	[Property] public float AnthraxScale { get; set; } = 1;
	TimeUntil nextIdle, nextPain;
	TimeUntil recoil;
	bool reacting;
	SoundHandle voice;
	bool idleVoice;
	float lastYaw;

	protected override void OnStart()
	{
		base.OnStart();
		inventory = GetComponent<BaseNpcInventory>();
		if ( inventory.IsValid() )
		{
			inventory.ActiveItemChanged += UpdateWeaponPose;
			UpdateWeaponPose( null, inventory.ActiveItem );
		}
		if ( Renderer.IsValid() )
		{
			lastYaw = Renderer.WorldRotation.Yaw();
			// The network object ID gives each bystander the same walk on every peer.
			var style = (uint)GameObject.Id.GetHashCode() % (Zombie ? 10u : 2u);
			Renderer.Animation.Parameters.TrySet( "walk_style", (float)style );
		}
		if ( Zombie ) nextWalkMoan = WalkCheckInterval;
		if ( Networking.IsHost && Zombie && ReportLooksRadius > 0 ) reportZombieAt = 1;
		if ( IdleInterval.y > 0 ) nextIdle = Game.Random.Float( IdleInterval.x, IdleInterval.y );
	}

	protected override void OnDestroy()
	{
		clapping?.Stop();
		runningSound?.Stop();
		if ( inventory.IsValid() ) inventory.ActiveItemChanged -= UpdateWeaponPose;
		base.OnDestroy();
	}

	[Property] public bool Immune { get; set; }
	[Property] public float DamageScale { get; set; } = 1;

	[Property] public string[] FireScreams { get; set; }
	[Property] public GameObject BodyFirePrefab { get; set; }
	internal BodyFire Burning { get; private set; }
	[Property] public float FireScale { get; set; } = 1;
	[Property] public string[] HurtSounds { get; set; }

	protected override void OnDamaged( IDamageable.DamageEvent hit )
	{
		if ( hit.AcceptedDamage <= 0 && !(TakesHitsWithoutDamage && hit.DamageInfo.Damage > 0) ) return;
		Armor = System.MathF.Max( 0, Armor - ArmorAbsorption( hit.DamageInfo ) );
		if ( Health <= 0 )
		{
			GetComponent<CarriedAccessories>()?.Drop();
			DropCaughtProjectile();
			if ( DeathSounds is { Length: > 0 } ) PlaySoundAt( Game.Random.FromArray( DeathSounds ), EyePosition );
			return;
		}
		if ( hit.AcceptedDamage > 0 && hit.DamageInfo.Tags.Has( "shock" ) && Cat is not { Whirling: true } )
		{
			bool reacts = Cat.IsValid() || BiteDamage > 0 || ShockCycle > 0;
			if ( Animation.IsGrounded && !PanickingOnFire && IsLiveTarget( hit.Instigator ) )
			{
				if ( CowerRate == 0 && ShockSteamPrefab.IsValid() ) RefreshShockSteam( hit.DamageInfo.Position );
				if ( reacts ) ReceiveShock( hit.Instigator );
			}
			if ( reacts ) return;
		}
		if ( SafeDistance > 0 ) GetComponent<CarriedAccessories>()?.Drop();
		if ( hit.DamageInfo.Tags.Has( "burn" ) && !Burning.IsValid() && BodyFirePrefab.IsValid()
			&& hit.DamageInfo.Weapon.IsValid() && !GetComponentInChildren<FireDamage>().IsValid() )
		{
			var fire = BodyFirePrefab.Clone( new Transform( WorldTransform.PointToLocal( GameObject.GetBounds().Center ) ), GameObject );
			Burning = fire.GetComponent<BodyFire>();
			Burning.Ignite( this, hit.Instigator );
			fire.NetworkSpawn();
			if ( PanickingOnFire ) StartFirePanic( hit.Instigator );
			if ( FireScreams is not null )
			{
				var sounds = FireScreams.Length > 0 && (Screams is not { Length: > 0 } || Game.Random.Float() < 0.5f) ? FireScreams : Screams;
				if ( sounds is { Length: > 0 } )
				{
					PlayVoice( Game.Random.FromArray( sounds ), false, interrupt: true );
					nextPain = Game.Random.Float( PainInterval.x, PainInterval.y );
				}
			}
		}
		if ( flashReaction is { Panic: false } && hit.AcceptedDamage > 0 && IsLiveTarget( hit.Instigator ) && hit.Instigator != GameObject )
		{
			EndCurrentSchedule();
			flashReaction = null;
		}
		if ( UsesZombieController && hit.AcceptedDamage > 0 ) ReactToZombieHit( hit );
		if ( flashReaction is null && !PanickingOnFire ) NoticeAttacker( hit );
		bool ownerHit = LimpsWhenOwnerHits && Hero.IsValid() && hit.Instigator == Hero;
		bool interruptPain = ownerHit || (UsesZombieController && hit.AcceptedDamage > 0);
		if ( interruptPain || nextPain <= 0 )
		{
			if ( BiteDamage > 0 && danger.IsValid() ) PlayVoice( Whimper, false );
			else Vocalize( HurtSounds, interrupt: interruptPain );
			nextPain = Game.Random.Float( PainInterval.x, PainInterval.y );
		}
		if ( hit.DamageInfo.Tags.Has( "burn" ) || (RandomHitPoses == 0 && hit.DamageInfo.Tags.Has( "shock" )) ) return;
		if ( !Renderer.IsValid() || !Renderer.Animation.Parameters.TryGetFloat( "hit_weight", out _ ) ) return;
		var local = WorldTransform.PointToLocal( hit.DamageInfo.Position ) - Vector3.Up * Renderer.LocalPosition.z;
		var direction = local.Normal;
		React( RandomHitPoses > 0 ? Game.Random.Int( 0, RandomHitPoses - 1 ) : direction.x < 0 ? 0 : direction.x > 0.9f || local.z <= 0 ? 1 : direction.y < 0 ? 2 : 3 );
	}

	void Vocalize( string[] sounds, bool idle = false, bool interrupt = false )
	{
		if ( sounds is { Length: > 0 } ) PlayVoice( Game.Random.FromArray( sounds ), idle, interrupt );
	}

	class VoiceLineTask( VoiceLine line, float? duration = null ) : WaitTask( duration ?? line.Duration )
	{
		protected override void OnStart()
		{
			base.OnStart();
			((MountedPawn)Npc).PlayVoice( line.Path, false, interrupt: true );
		}
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void PlayVoice( string path, bool idle, bool interrupt = false )
	{
		if ( Application.IsDedicatedServer || path is null || (!interrupt && voice.IsValid() && voice.IsPlaying && (idle || !idleVoice)) ) return;
		StartVoice( path, idle );
	}

	void StartVoice( string path, bool idle )
	{
		if ( !Renderer.IsValid() || SoundFile.Load( path ) is not { } sound ) return;
		voice?.Stop();
		idleVoice = idle;
		voice = PawnVoice.Speak( this, sound, Mouth );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	internal static void PlaySoundAt( string path, Vector3 position, float volume = 1, float distance = 0, float pitch = 1 )
	{
		if ( Application.IsDedicatedServer || SoundFile.Load( path ) is not { } sound ) return;
		var handle = Sound.PlayFile( sound );
		if ( !handle.IsValid() ) return;
		handle.Position = position;
		handle.Volume = volume;
		handle.Pitch = pitch;
		if ( distance > 0 ) handle.Distance = distance;
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void React( int direction )
	{
		if ( !Renderer.IsValid() || !Renderer.Animation.Parameters.TrySet( "hit_direction", (float)direction ) ) return;
		recoil = 0.3f;
		reacting = true;
	}

	protected override GameObject CreateRagdoll()
	{
		if ( Cat is { Whirling: true } ) Cat.SpinPhase = CatchableCat.DervishPhase.Idle;
		if ( DeathGraph is null || !Renderer.IsValid() || Graph.Load( DeathGraph ) is not { } graph ) return null;
		var body = Renderer.GameObject.Clone( Renderer.WorldTransform, startEnabled: false, name: $"{DisplayName} corpse" );
		body.Tags.Add( "removable", "corpse" );
		foreach ( var hitbox in body.GetComponentsInChildren<ManualHitbox>( true ) ) hitbox.Destroy();
		var renderer = body.GetComponent<SkinnedModelRenderer>( true );
		if ( !ForbidRagdoll && renderer.Model.Physics is { Parts.Count: > 0 } )
		{
			body.Tags.Add( "ragdoll" );
			renderer.UseAnimGraph = false;
			var physics = body.AddComponent<ModelPhysics>();
			physics.Model = renderer.Model;
			physics.Renderer = renderer;
			using ( Scene.BatchGroup() ) body.Enabled = true;
			physics.CopyBonesFrom( Renderer, true );
		}
		else
		{
			renderer.Animation.Graph = graph;
			body.Enabled = true;
		}
		if ( BodyNoticeRadius > 0 && BodyNoticeInterval > 0 )
		{
			var marker = body.AddComponent<DeadBodyMarker>();
			marker.Range = BodyNoticeRadius;
			marker.Interval = BodyNoticeInterval;
		}
		body.NetworkSpawn( true, null );
		return body;
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( reportZombieAt is { } report && report <= 0 )
		{
			reportZombieAt = null;
			if ( Networking.IsHost && Health > 0 ) ReportZombie();
		}
		if ( Networking.IsHost && Zombie && Health > 0 && ActiveSchedule is Sandbox.Npcs.Schedules.WanderSchedule ) CheckWalkMoan();
		if ( coveringShooter is not null ) UpdateCoveringCrouch();
		if ( Networking.IsHost && Cat.IsValid() ) CheckForCat();
		if ( Networking.IsHost && Talkative > 0 ) CheckForPasserby();
		if ( Networking.IsHost && !Zombie && Hero is not null ) UpdateCompanion();
		if ( Networking.IsHost && Health > 0 && IdleInterval.y > 0 && nextIdle <= 0 && ActiveSchedule is not (StandingCatSchedule or RestNearPersonSchedule or IdleDogSchedule) )
		{
			nextIdle = Game.Random.Float( IdleInterval.x, IdleInterval.y );
			if ( IdleChance == 0 || (Animation.IsValid() && Animation.MoveVelocity.Length < 1 && Game.Random.Float() < IdleChance) ) Vocalize( IdleSounds, idle: true );
		}
		if ( reacting && Renderer.IsValid() )
		{
			float remaining = recoil;
			Renderer.Animation.Parameters.TrySet( "hit_weight", HitStrength * (1 - System.MathF.Abs( remaining / 0.15f - 1 )).Clamp( 0, 1 ) );
			reacting = remaining > 0;
		}
		if ( !Stationary && Renderer.IsValid() && Animation.IsValid() )
		{
			Renderer.Animation.Parameters.TrySet( "move_groundspeed", Animation.MoveVelocity.WithZ( 0 ).Length );
			float yaw = Renderer.WorldRotation.Yaw();
			float delta = Angles.NormalizeAngle( yaw - lastYaw );
			lastYaw = yaw;
			Renderer.Animation.Parameters.TrySet( "move_rotationspeed", Time.Delta > 0 ? System.MathF.Abs( delta ) / Time.Delta : 0 );
		}
	}
}
