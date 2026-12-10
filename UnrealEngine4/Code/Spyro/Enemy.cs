using Sandbox;
using Sandbox.Npcs;
using System;
using System.Collections.Generic;

namespace UnrealEngine4.Spyro;

/// <summary>
/// How an enemy gets about while it is in a state.
/// </summary>
public enum EnemyMovement
{
	None,
	FacePlayer,
	SeekPlayer,
	FleeFromPlayer,
	Waypoints,
	WaypointsLooped,
	WaypointsReversed,
	WaypointsReversedLooped,
	ReturnToOrigin,
	Wander,
	Launched
}

/// <summary>
/// What moves an enemy from one state to the next. The kinds are bits, and several may be asked of at once.
/// </summary>
public sealed class EnemyTrigger
{
	/// <summary>The state has lasted <see cref="Time"/> seconds.</summary>
	public const int Timed = 1;
	/// <summary>The player is within <see cref="Distance"/>.</summary>
	public const int Near = 2;
	/// <summary>The player is beyond <see cref="Distance"/>.</summary>
	public const int Far = 4;
	/// <summary>The state's animation has played through.</summary>
	public const int Played = 8;
	/// <summary>The enemy has got where the state sent it.</summary>
	public const int Arrived = 16;
	/// <summary>The enemy has hurt someone in this state.</summary>
	public const int Struck = 32;
	/// <summary>The enemy has been hurt.</summary>
	public const int Hurt = 64;
	/// <summary>Nothing stands between the enemy and the player; or something does.</summary>
	public const int Seen = 8192;
	public const int Unseen = 16384;
	/// <summary>The enemy has <see cref="HitPoints"/> left.</summary>
	public const int Health = 32768;
	/// <summary>The enemy is in the player's view; or out of it.</summary>
	public const int Watched = 65536;
	public const int Unwatched = 131072;
	/// <summary>The enemy has passed the point of its path numbered <see cref="Point"/>.</summary>
	public const int Passed = 524288;
	/// <summary>The player is within <see cref="Distance"/> over the ground, whatever the height between; or beyond it.</summary>
	public const int NearFlat = 2097152;
	public const int FarFlat = 4194304;
	/// <summary>The player has just been hurt.</summary>
	public const int PlayerHurt = 8388608;
	/// <summary>The enemy stands on the ground.</summary>
	public const int Grounded = 16777216;
	/// <summary>The player is not riding a skateboard, which no player here is.</summary>
	public const int OnFoot = 67108864;

	// The rest wait on things of the game's own that are not here: lists of other actors watched, volumes laid in a
	// level, signals, a charge that sends the enemy into the sky, and functions of its blueprint.
	public const int Known = Timed | Near | Far | Played | Arrived | Struck | Hurt | Seen | Unseen | Health | Watched | Unwatched | Passed | NearFlat | FarFlat | PlayerHurt | Grounded | OnFoot;

	public int Kinds { get; set; }

	/// <summary>
	/// Whether every kind asked of must hold, rather than any one.
	/// </summary>
	public bool All { get; set; }
	public string Next { get; set; }

	/// <summary>
	/// States to pick the next from at random, in place of <see cref="Next"/>.
	/// </summary>
	public List<string> Among { get; set; } = [];
	public float Time { get; set; }
	public float Distance { get; set; }

	/// <summary>Whether the distance is the enemy's from where it began, rather than from the player.</summary>
	public bool FromOrigin { get; set; }
	public float HitPoints { get; set; }
	public int Point { get; set; }
}

/// <summary>
/// A sound or an effect an enemy sets off at a moment of a state.
/// </summary>
public sealed class EnemyCue
{
	public float Time { get; set; }
	public string Sound { get; set; }
	public string Effect { get; set; }
	public Vector3 Offset { get; set; }

	/// <summary>The bone the effect is let off from, the offset then being from it; with none, from the enemy.</summary>
	public string Bone { get; set; }

	/// <summary>
	/// For the trail of a swing: the second bone it is stretched to, how far off that bone, and how long the swing lasts.
	/// </summary>
	public string FarBone { get; set; }
	public Vector3 FarOffset { get; set; }
	public float Length { get; set; }
}

/// <summary>
/// Something an enemy lets fly at a moment of a state, as the state sets it up.
/// </summary>
public sealed class EnemyShot
{
	public float Time { get; set; }

	/// <summary>Where it starts, beside the enemy, and the way it goes when it is not aimed.</summary>
	public Vector3 Offset { get; set; }
	public Vector3 Heading { get; set; } = Vector3.Forward;

	/// <summary>The bone it starts from, the offset then being from where that is; with none, from the enemy.</summary>
	public string Bone { get; set; }

	/// <summary>Aimed at the player as it is let off; lobbed, it is thrown up to come down on them.</summary>
	public bool Aimed { get; set; }
	public bool Lobbed { get; set; }
	public bool Homing { get; set; }
	public List<Vector2> TurnAcross { get; set; } = [];
	public List<Vector2> TurnUpDown { get; set; } = [];
	public float Speed { get; set; }
	public float TopSpeed { get; set; }
	public float Life { get; set; } = 5;
	public float Fall { get; set; }
	public float Radius { get; set; } = 8;
	public float Damage { get; set; }
	public bool EndsOnHit { get; set; } = true;
	public bool Bounces { get; set; }
	public float Bounciness { get; set; }
	public bool Turns { get; set; }
	public string Model { get; set; }
	public Vector3 ModelScale { get; set; } = Vector3.One;
	public string Trail { get; set; }
	public string Sound { get; set; }
	public string HitEffect { get; set; }
	public string HitSound { get; set; }
	public string ExpireEffect { get; set; }
	public string ExpireSound { get; set; }
}

/// <summary>
/// Where an enemy's blow lands, and when in the state: a box beside it that hurts who stands in it.
/// </summary>
public sealed class EnemyRegion
{
	public float From { get; set; }
	public float Until { get; set; } = float.MaxValue;
	public Vector3 Center { get; set; }
	public Vector3 Extents { get; set; }
	public float Damage { get; set; }
}

/// <summary>
/// One state of an enemy: the animation it plays, how it moves, and what takes it on to another.
/// </summary>
public sealed class EnemyState
{
	public string Name { get; set; }

	/// <summary>
	/// The animation played through the state. With none the enemy stands or runs as it moves.
	/// </summary>
	public string Sequence { get; set; }
	public float Rate { get; set; } = 1;
	public float Length { get; set; }
	public bool Loops { get; set; }
	public EnemyMovement Movement { get; set; }
	public bool DisableCollision { get; set; }
	public bool DestroyOnExit { get; set; }
	public float WanderRadius { get; set; }
	public float WanderDelay { get; set; }

	/// <summary>
	/// How fast and how steeply a blow flings the enemy, in a state it is flung through.
	/// </summary>
	public float LaunchSpeed { get; set; }
	public float LaunchAngle { get; set; }

	/// <summary>
	/// An effect let off where the enemy is as it leaves the state.
	/// </summary>
	public string ExitEffect { get; set; }
	public List<EnemyTrigger> Triggers { get; set; } = [];
	public List<EnemyCue> Cues { get; set; } = [];
	public List<EnemyRegion> Regions { get; set; } = [];
	public List<EnemyShot> Shots { get; set; } = [];
}

/// <summary>
/// An enemy of Spyro's, run by the states its blueprint gives it: each state plays an animation and moves the
/// enemy in one way, and triggers take it from state to state as the player comes near, time passes or it is hurt.
/// </summary>
[Library( "spyro_enemy" )]
public sealed class Enemy : BaseNpc
{
	[Property] public List<EnemyState> States { get; set; } = [];

	/// <summary>What it leaves behind when it is beaten, as prefabs: the gems it was carrying.</summary>
	[Property] public List<string> Drops { get; set; } = [];
	[Property] public List<EnemyTrigger> GlobalTriggers { get; set; } = [];
	[Property] public string InitialState { get; set; }
	[Property] public string IdleSequence { get; set; }
	[Property] public string MoveSequence { get; set; }
	[Property] public float Speed { get; set; } = 80;

	/// <summary>
	/// How fast the enemy turns to face what it faces, in degrees a second.
	/// </summary>
	[Property] public float TurnRate { get; set; } = 360;

	/// <summary>
	/// The path the enemy walks in the states that send it along one.
	/// </summary>
	[Property] public List<Vector3> Waypoints { get; set; } = [];
	[Property] public GameObject Hull { get; set; }

	// The animation playing, whether it repeats, how fast, and a count that changes when it starts afresh.
	[Sync( SyncFlags.FromHost )] string Playing { get; set; }

	EnemyState state;
	TimeSince entered;
	Vector3 origin;
	Rotation facing;
	int waypoint, cue, shot, starts, passed;
	float playerHealth;
	TimeSince playerHurt = 10;
	bool arrived, struck, hurt, dying;
	Vector3 goal;
	TimeSince sent = 10;
	TimeUntil wander;
	string shown;
	Vector3 velocity, struckFrom, held;
	TimeSince flown;
	bool standing;
	TimeSince still;
	NavMeshAgent agent;
	GameObject player;
	TimeSince looked = 10;

	protected override void OnStart()
	{
		base.OnStart();
		origin = WorldPosition;
		facing = WorldRotation;
		begun = 0;
		if ( Renderer.IsValid() ) Renderer.UseAnimGraph = false;
		if ( Networking.IsHost ) Enter( InitialState is not null && Find( InitialState ) is not null ? InitialState : States.Count > 0 ? States[0].Name : null );
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( Networking.IsHost && state is not null && Grounded() ) Tick();
		Show();
	}

	EnemyState Find( string name ) => name is null ? null : States.Find( s => string.Equals( s.Name, name, StringComparison.OrdinalIgnoreCase ) );

	/// <summary>
	/// Plays what the host says is playing, from its start when it is newly begun.
	/// </summary>
	void Show()
	{
		if ( Playing == shown || !Renderer.IsValid() ) return;
		shown = Playing;
		var parts = (shown ?? "").Split( '|' );
		if ( parts.Length < 4 || parts[0].Length == 0 ) return;
		Renderer.Sequence.Name = parts[0];
		Renderer.Sequence.Looping = parts[1] == "1";
		Renderer.Sequence.Time = 0;
		Renderer.PlaybackRate = float.TryParse( parts[2], System.Globalization.CultureInfo.InvariantCulture, out float rate ) ? rate : 1;
	}

	void Play( string sequence, bool loops, float rate )
	{
		string wanted = $"{sequence}|{(loops ? 1 : 0)}|{rate.ToString( System.Globalization.CultureInfo.InvariantCulture )}|";
		if ( Playing is not null && Playing.StartsWith( wanted ) && Playing.EndsWith( $"|{starts}" ) ) return;
		Playing = $"{wanted}{starts}";
	}

	void Enter( string name )
	{
		var next = Find( name );
		if ( state?.ExitEffect is { } burst ) Burst( burst, WorldPosition );
		if ( state is { Movement: EnemyMovement.Launched } && GetComponent<Rigidbody>() is { } landed ) landed.GravityScale = 1;

		// A dying enemy is done when its states would stand it up again, or leave it waiting on the player to go away.
		if ( state is { DestroyOnExit: true } || dying && (next is null || next == Find( InitialState ) || !next.Triggers.Exists( t => (t.Kinds & (EnemyTrigger.Timed | EnemyTrigger.Played | EnemyTrigger.Arrived)) != 0 )) )
		{
			Leave();
			return;
		}
		if ( next is null ) return;
		state = next;
		entered = 0;
		cue = 0;
		shot = 0;
		passed = -1;
		starts++;
		arrived = struck = false;
		sent = 10;
		still = 0;
		held = WorldPosition;
		wander = 0;
		Movement?.Stop();
		// Flung, it still has the ground to come down on.
		if ( Hull.IsValid() ) Hull.Enabled = !state.DisableCollision || state.Movement == EnemyMovement.Launched;
		if ( state.Movement == EnemyMovement.Launched )
		{
			// Flung up and away from what struck it.
			var away = (WorldPosition - struckFrom).WithZ( 0 );
			away = away.LengthSquared < 1 ? WorldRotation.Backward : away.Normal;
			float angle = state.LaunchAngle * MathF.PI / 180;
			velocity = away * MathF.Cos( angle ) * state.LaunchSpeed + Vector3.Up * MathF.Sin( angle ) * state.LaunchSpeed;

			// It falls as things fall in its own game, whatever pulls at the scene it is in.
			if ( GetComponent<Rigidbody>() is { } flung )
			{
				standing = false;
				flung.Locking = new PhysicsLock { Pitch = true, Roll = true };
				if ( MathF.Abs( Scene.PhysicsWorld.Gravity.z ) > 1 ) flung.GravityScale = Gravity / MathF.Abs( Scene.PhysicsWorld.Gravity.z );
			}
			Launch( velocity );
			flown = 0;
		}
		if ( state.Movement is >= EnemyMovement.Waypoints and <= EnemyMovement.WaypointsReversedLooped && Waypoints.Count > 0 )
		{
			// A path is joined at the point of it nearest by.
			waypoint = 0;
			for ( int i = 1; i < Waypoints.Count; i++ )
				if ( Waypoints[i].DistanceSquared( WorldPosition ) < Waypoints[waypoint].DistanceSquared( WorldPosition ) ) waypoint = i;
		}
	}

	/// <summary>
	/// The enemy is done with: dead, if it was dying, and gone either way.
	/// </summary>
	void Leave()
	{
		state = null;
		if ( dying ) FinishDeath();
		else GameObject.Destroy();
	}

	bool grounded;
	TimeSince begun;

	/// <summary>
	/// Whether there is ground laid out to walk on yet. A level works its navigation out after it has loaded, and
	/// an enemy sent off before then walks whatever part of it is there, which may be under the world.
	/// </summary>
	bool Grounded()
	{
		if ( grounded ) return true;
		if ( Scene.NavMesh.IsEnabled && Scene.NavMesh.IsGenerating && begun < 60 ) return false;

		// Its game sets an enemy down on the floor under where it was put, which is a little way up as often as not.
		var floor = Scene.Trace.Ray( origin + Vector3.Up * 16, origin - Vector3.Up * 64 ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "player", "npc", "trigger" ).Run();
		if ( floor.Hit && !floor.StartedSolid )
		{
			origin = floor.HitPosition;
			WorldPosition = origin;
		}
		return grounded = true;
	}

	void Tick()
	{
		if ( looked > 0.25f )
		{
			looked = 0;
			player = null;
			// The tag is on every part of a player; it is the whole of one that is meant.
			foreach ( var part in Scene.FindAllWithTag( "player" ) )
			{
				var candidate = part.Root;
				if ( !player.IsValid() || candidate.WorldPosition.DistanceSquared( WorldPosition ) < player.WorldPosition.DistanceSquared( WorldPosition ) ) player = candidate;
			}
		}
		float distance = player.IsValid() ? player.WorldPosition.Distance( WorldPosition ) : float.MaxValue;

		// A player whose health has dropped has just been hurt, by whatever it was.
		float health = player.IsValid() && player.GetComponentInChildren<IDamageable>() is { } living ? living.Health : 0;
		if ( health < playerHealth - 0.01f ) playerHurt = 0;
		playerHealth = health;

		// Fallen out of the world, it is put back where it began.
		if ( WorldPosition.z < origin.z - 2000 )
		{
			WorldPosition = origin;
			GetComponent<NavMeshAgent>()?.SetAgentPosition( origin );
			if ( GetComponent<Rigidbody>() is { } body ) body.Velocity = default;
		}

		Move();
		bool moving = Movement is { IsMoving: true };

		// Standing, it stays where it stands: a body left to itself creeps down whatever slope it is on.
		bool stands = state.Movement != EnemyMovement.Launched && IsOnGround && !moving;
		if ( stands != standing && GetComponent<Rigidbody>() is { } weight )
		{
			standing = stands;
			weight.Locking = new PhysicsLock { X = stands, Y = stands, Pitch = true, Roll = true };
		}
		if ( state.Sequence is not null ) Play( state.Sequence, state.Loops, state.Rate );
		else if ( (moving ? MoveSequence ?? IdleSequence : IdleSequence ?? MoveSequence) is { } standing ) Play( standing, true, 1 );

		while ( cue < state.Cues.Count && state.Cues[cue].Time <= entered )
		{
			Cue( States.IndexOf( state ), cue );
			cue++;
		}

		for ( ; shot < state.Shots.Count && state.Shots[shot].Time <= entered; shot++ ) Fire( state.Shots[shot] );

		if ( !struck && player.IsValid() )
		{
			foreach ( var region in state.Regions )
			{
				if ( entered < region.From || entered > region.Until ) continue;
				var within = WorldTransform.PointToLocal( player.WorldPosition + Vector3.Up * 24 ) - region.Center;
				if ( MathF.Abs( within.x ) > region.Extents.x + 16 || MathF.Abs( within.y ) > region.Extents.y + 16 || MathF.Abs( within.z ) > region.Extents.z + 32 ) continue;
				struck = true;
				player.GetComponentInParent<IDamageable>()?.OnDamage( new DamageInfo( region.Damage, GameObject, GameObject ) { Origin = WorldPosition, Position = player.WorldPosition } );
				break;
			}
		}

		var fired = Fired( state.Triggers, distance ) ?? Fired( GlobalTriggers, distance );
		hurt = false;
		if ( fired is null )
		{
			// A death that nothing ends is over when it has played.
			if ( dying && entered > MathF.Max( state.Length, 1 ) + 4 ) Leave();
			return;
		}
		Enter( fired.Among.Count > 0 ? fired.Among[Game.Random.Int( 0, fired.Among.Count - 1 )] : fired.Next );
	}

	/// <summary>
	/// Whether nothing of the world stands between the enemy and the player.
	/// </summary>
	bool Sees()
	{
		var eye = WorldPosition + Vector3.Up * 24;
		var hit = Scene.Trace.Ray( eye, player.WorldPosition + Vector3.Up * 24 ).IgnoreGameObjectHierarchy( GameObject ).IgnoreGameObjectHierarchy( player ).WithoutTags( "player", "npc", "trigger" ).Run();
		return !hit.Hit;
	}

	/// <summary>
	/// Whether the enemy is where the player is looking.
	/// </summary>
	bool InView()
	{
		var looking = (player.GetComponentInParent<PlayerController>() ?? player.GetComponentInChildren<PlayerController>()) is { } controller ? controller.EyeAngles.ToRotation() : player.WorldRotation;
		var toward = (WorldPosition + Vector3.Up * 24 - (player.WorldPosition + Vector3.Up * 48)).Normal;
		return Vector3.Dot( looking.Forward, toward ) > 0.55f;
	}

	EnemyTrigger Fired( List<EnemyTrigger> triggers, float distance )
	{
		foreach ( var trigger in triggers )
		{
			int held = 0;
			float away = trigger.FromOrigin ? WorldPosition.Distance( origin ) : distance;
			float flat = trigger.FromOrigin ? WorldPosition.WithZ( 0 ).Distance( origin.WithZ( 0 ) ) : player.IsValid() ? player.WorldPosition.WithZ( 0 ).Distance( WorldPosition.WithZ( 0 ) ) : float.MaxValue;
			if ( entered >= trigger.Time ) held |= EnemyTrigger.Timed;
			if ( away <= trigger.Distance ) held |= EnemyTrigger.Near;
			if ( away >= trigger.Distance && away < float.MaxValue ) held |= EnemyTrigger.Far;
			if ( flat <= trigger.Distance ) held |= EnemyTrigger.NearFlat;
			if ( flat >= trigger.Distance && flat < float.MaxValue ) held |= EnemyTrigger.FarFlat;
			if ( (trigger.Kinds & (EnemyTrigger.Seen | EnemyTrigger.Unseen)) != 0 && player.IsValid() ) held |= Sees() ? EnemyTrigger.Seen : EnemyTrigger.Unseen;
			if ( (trigger.Kinds & (EnemyTrigger.Watched | EnemyTrigger.Unwatched)) != 0 && player.IsValid() ) held |= InView() ? EnemyTrigger.Watched : EnemyTrigger.Unwatched;
			if ( MathF.Abs( Health - trigger.HitPoints ) < 0.5f ) held |= EnemyTrigger.Health;
			if ( passed >= trigger.Point ) held |= EnemyTrigger.Passed;
			if ( playerHurt < 0.5f ) held |= EnemyTrigger.PlayerHurt;
			if ( IsOnGround ) held |= EnemyTrigger.Grounded;
			held |= EnemyTrigger.OnFoot;
			if ( !state.Loops && entered >= state.Length ) held |= EnemyTrigger.Played;
			if ( arrived ) held |= EnemyTrigger.Arrived;
			if ( struck ) held |= EnemyTrigger.Struck;
			if ( hurt && !dying ) held |= EnemyTrigger.Hurt;

			// A kind this does not know of never holds.
			bool fires = trigger.All ? trigger.Kinds != 0 && (trigger.Kinds & held) == trigger.Kinds : (trigger.Kinds & held & EnemyTrigger.Known) != 0;
			if ( !fires ) continue;
			if ( trigger.Among.Count == 0 && Find( trigger.Next ) is null && !(dying || state.DestroyOnExit) ) continue;
			return trigger;
		}
		return null;
	}

	void Move()
	{
		switch ( state.Movement )
		{
			case EnemyMovement.FacePlayer:
				if ( player.IsValid() ) Face( player.WorldPosition );
				break;
			case EnemyMovement.SeekPlayer:
				if ( player.IsValid() ) Go( player.WorldPosition, 24 );
				break;
			case EnemyMovement.FleeFromPlayer:
				if ( player.IsValid() ) Go( WorldPosition + (WorldPosition - player.WorldPosition).WithZ( 0 ).Normal * 400, 8 );
				break;
			case EnemyMovement.Launched:
				// The throw is the body's own: it has got there when it is down again.
				if ( !arrived && ((flown > 0.2f && IsOnGround) || flown > 6) ) arrived = true;
				break;
			case EnemyMovement.ReturnToOrigin:
				if ( arrived ) WorldRotation = Rotation.Slerp( WorldRotation, facing, Time.Delta * 6 );
				else Go( origin, 8 );
				break;
			case EnemyMovement.Wander:
				if ( arrived && wander )
				{
					arrived = false;
					sent = 10;
					goal = origin + new Vector3( Game.Random.Float( -1, 1 ), Game.Random.Float( -1, 1 ), 0 ).Normal * Game.Random.Float( 0, state.WanderRadius );
				}
				bool was = arrived;
				if ( !arrived ) Go( goal == default ? origin : goal, 8 );
				if ( arrived && !was ) wander = state.WanderDelay;
				break;
			case EnemyMovement.Waypoints or EnemyMovement.WaypointsLooped or EnemyMovement.WaypointsReversed or EnemyMovement.WaypointsReversedLooped:
				{
					if ( Waypoints.Count == 0 )
					{
						arrived = true;
						break;
					}
					if ( arrived ) break;
					waypoint = Math.Clamp( waypoint, 0, Waypoints.Count - 1 );
					if ( WorldPosition.WithZ( 0 ).Distance( Waypoints[waypoint].WithZ( 0 ) ) > 20 )
					{
						Go( Waypoints[waypoint], 8 );
						bool reached = arrived;
						arrived = false;
						if ( !reached ) break;
					}
					bool back = state.Movement is EnemyMovement.WaypointsReversed or EnemyMovement.WaypointsReversedLooped;
					bool loops = state.Movement is EnemyMovement.WaypointsLooped or EnemyMovement.WaypointsReversedLooped;
					int next = waypoint + (back ? -1 : 1);
					if ( next < 0 || next >= Waypoints.Count )
					{
						if ( !loops )
						{
							arrived = true;
							Movement?.Stop();
							break;
						}
						next = back ? Waypoints.Count - 1 : 0;
					}
					passed = waypoint;
					waypoint = next;
					sent = 10;
					break;
				}
		}
	}

	/// <summary>
	/// Heads for a place, and knows when it is there.
	/// </summary>
	void Go( Vector3 target, float reach )
	{
		if ( WorldPosition.WithZ( 0 ).Distance( target.WithZ( 0 ) ) <= reach + 4 )
		{
			arrived = true;
			return;
		}

		// Somewhere it cannot get to is as good as got to once it has stopped getting nearer.
		if ( WorldPosition.Distance( held ) > 6 )
		{
			held = WorldPosition;
			still = 0;
		}
		else if ( still > 1.5f )
		{
			still = 0;
			arrived = true;
			return;
		}
		if ( sent < 0.3f && goal.Distance( target ) < 24 ) return;
		sent = 0;
		goal = target;
		if ( Movement.IsValid() ) Movement.MoveTo( target, reach, Speed );
	}

	void Face( Vector3 target )
	{
		var toward = (target - WorldPosition).WithZ( 0 );
		if ( toward.LengthSquared < 1 ) return;
		float from = WorldRotation.Yaw(), turn = Rotation.LookAt( toward ).Yaw() - from;
		turn -= MathF.Round( turn / 360 ) * 360;
		WorldRotation = Rotation.FromYaw( from + Math.Clamp( turn, -TurnRate * Time.Delta, TurnRate * Time.Delta ) );
	}

	// What falls in Spyro's worlds falls as fast as anything of Unreal's: 980 centimetres a second, each second.
	const float Gravity = 980 / 2.54f;

	[Rpc.Broadcast]
	void Burst( string effect, Vector3 at )
	{
		if ( PrefabFile.Load( effect ) is not { } prefab ) return;
		var spawned = GameObject.Clone( prefab, new Transform( at, WorldRotation ) );
		spawned.NetworkMode = NetworkMode.Never;
	}

	/// <summary>
	/// Lets a shot off: from beside the body, at the player or the way the state points it.
	/// </summary>
	void Fire( EnemyShot made )
	{
		var from = WorldTransform.PointToWorld( made.Offset );
		if ( made.Bone is not null && Renderer.IsValid() && Renderer.TryGetBoneTransform( made.Bone, out var bone ) ) from = bone.Position + WorldRotation * made.Offset;
		var aim = player.IsValid() ? player.WorldPosition + Vector3.Up * 24 : from + WorldRotation.Forward * 200;
		var velocity = (made.Aimed || made.Lobbed ? (aim - from).Normal : WorldRotation * made.Heading) * made.Speed;
		float fall = made.Fall;
		if ( made.Lobbed && made.Speed > 1 )
		{
			// Thrown to come down where the player stands: as long in the air as it would take to get there flat.
			fall = MathF.Max( fall, 1 );
			float time = MathF.Max( (aim - from).WithZ( 0 ).Length / made.Speed, 0.3f );
			velocity = (aim - from).WithZ( 0 ) / time + Vector3.Up * ((aim.z - from.z) / time + 0.5f * Gravity * fall * time);
		}

		var go = new GameObject( true, "Projectile" ) { WorldPosition = from, WorldRotation = velocity.LengthSquared > 1 ? Rotation.LookAt( velocity ) : WorldRotation };
		if ( made.Model is not null )
		{
			var drawn = new GameObject( go, true, "Model" ) { LocalScale = made.ModelScale };
			drawn.AddComponent<ModelRenderer>().Model = Model.Load( made.Model );
		}
		var thrown = go.AddComponent<Projectile>();
		thrown.Velocity = velocity;
		thrown.TopSpeed = made.TopSpeed;
		thrown.Life = made.Life;
		thrown.Fall = fall;
		thrown.Radius = made.Radius;
		thrown.Damage = made.Damage;
		thrown.Homing = made.Homing;
		thrown.TurnAcross = made.TurnAcross;
		thrown.TurnUpDown = made.TurnUpDown;
		thrown.EndsOnHit = made.EndsOnHit;
		thrown.Bounces = made.Bounces;
		thrown.Bounciness = made.Bounciness;
		thrown.Turns = made.Turns;
		thrown.Trail = made.Trail;
		thrown.HitEffect = made.HitEffect;
		thrown.HitSound = made.HitSound;
		thrown.ExpireEffect = made.ExpireEffect;
		thrown.ExpireSound = made.ExpireSound;
		thrown.Thrower = GameObject;
		go.NetworkSpawn();
		if ( made.Sound is not null ) Heard( made.Sound, from );
	}

	[Rpc.Broadcast]
	void Heard( string sound, Vector3 at )
	{
		if ( GameResource.Load<SoundEvent>( sound ) is { } heard ) Sound.Play( heard, at );
	}

	[Rpc.Broadcast]
	void Cue( int stateIndex, int cueIndex )
	{
		if ( stateIndex < 0 || stateIndex >= States.Count || cueIndex < 0 || cueIndex >= States[stateIndex].Cues.Count ) return;
		var made = States[stateIndex].Cues[cueIndex];
		if ( made.Sound is not null && GameResource.Load<SoundEvent>( made.Sound ) is { } sound ) Sound.Play( sound, WorldPosition );
		if ( made.Effect is not null && PrefabFile.Load( made.Effect ) is { } effect )
		{
			// An effect is as large as the body it comes from, and comes from the bone it is given where it is given one.
			var size = Renderer.IsValid() ? Renderer.WorldScale : Vector3.One;
			var at = new Transform( WorldTransform.PointToWorld( made.Offset ), WorldRotation, size );
			if ( made.Bone is not null && Renderer.IsValid() && Renderer.TryGetBoneTransform( made.Bone, out var bone ) ) at = new Transform( bone.PointToWorld( made.Offset ), bone.Rotation, size );
			var spawned = GameObject.Clone( effect, at );
			spawned.NetworkMode = NetworkMode.Never;
			if ( made.FarBone is not null && Renderer.IsValid() )
				foreach ( var ribbon in spawned.GetComponentsInChildren<UnrealEngine4.Ribbon>( true ) )
					if ( ribbon.Swung ) ribbon.Swing( Renderer, made.Bone, made.Offset, made.FarBone, made.FarOffset, made.Length );
		}
	}

	// Whatever hits an enemy takes one of its hit points, as a charge or a flame does.
	protected override void OnDamaging( IDamageable.DamageEvent e ) => e.AcceptedDamage = MathF.Min( e.AcceptedDamage, 1 );

	protected override void OnDamaged( IDamageable.DamageEvent e )
	{
		hurt = true;
		struckFrom = e.Instigator.IsValid() ? e.Instigator.WorldPosition : WorldPosition + WorldRotation.Forward;
	}

	protected override bool BeginDeathSequence( IDamageable.DeathEvent death )
	{
		if ( state is null ) return false;

		// The state it dies in is the one its being hurt leads to.
		EnemyState last = null;
		foreach ( var list in new[] { state.Triggers, GlobalTriggers } )
			foreach ( var trigger in list )
				if ( last is null && (trigger.Kinds & EnemyTrigger.Hurt) != 0 ) last = Find( trigger.Next );
		last ??= States.Find( s => s.Name is not null && s.Name.Contains( "Death", StringComparison.OrdinalIgnoreCase ) );
		if ( last is null ) return false;
		if ( state.ExitEffect is { } burst ) Burst( burst, WorldPosition );
		struckFrom = death.Instigator.IsValid() ? death.Instigator.WorldPosition : struckFrom;
		Loot.Spill( Drops, WorldPosition + Vector3.Up * 16 );
		state = null;
		Enter( last.Name );
		dying = true;
		return true;
	}

	protected override GameObject CreateRagdoll() => null;
}
