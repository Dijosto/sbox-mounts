using Sandbox;
using Unity.Base;
using System;
using System.Linq;

namespace Unity.BloonsTD6;

/// <summary>
/// A tower another keeps, or makes, that stands on the ground: a beast, a sentry. It is an object of its own,
/// so it can be picked up and put where it is wanted, as the game has the player place it. The tower it
/// belongs to attacks with it from wherever it stands.
/// </summary>
public sealed class Companion : Component
{
	[Property] public SkinnedModelRenderer Renderer { get; set; }

	// How fast it comes to rest after it is let go, how slow counts as at rest, and how long it must rest
	// before it is fixed where it is.
	const float Settles = 10, Still = 1, Fixes = 1;

	// How much the air slows one that falls, and how fast one moves that is still in the air.
	const float Falls = 0.5f;
	internal const float Airborne = 20;

	TimeSince moved;

	string idle, attack;
	bool attacking;

	// How thin a model is that is a picture and no shape, and how far off the ground a picture is held.
	const float Flat = 0.01f, Hovers = 8;

	/// <summary>
	/// How far up a model is held: a picture, which the game draws flat under its camera, is held clear of
	/// the ground. A shape stands where it is.
	/// </summary>
	internal static float Lift( Model model ) => model.Bounds.Size.x < Flat ? Hovers - model.Bounds.Mins.z : 0;

	/// <summary>
	/// Stands one in the scene, with a model, for everyone.
	/// </summary>
	internal static GameObject Stand( string name, Model model, Vector3 at, Rotation facing )
	{
		var stood = new GameObject( false, name ) { WorldPosition = at, WorldRotation = facing, NetworkMode = NetworkMode.Object };
		stood.Flags |= GameObjectFlags.NotSaved;
		stood.Tags.Add( "removable" );
		var bounds = model.Bounds;
		float lift = Lift( model );
		var drawn = stood;
		if ( lift > 0 )
		{
			// A picture is held up off the ground and turned to whoever looks at it.
			drawn = new GameObject( stood, true, "Picture" ) { LocalPosition = Vector3.Up * lift };
			drawn.AddComponent<FaceCamera>();
		}
		var renderer = drawn.AddComponent<SkinnedModelRenderer>();
		renderer.Model = model;
		renderer.UseAnimGraph = false;
		UnityMotionPlayer.Follow( renderer );

		var collider = stood.AddComponent<BoxCollider>();
		collider.Center = bounds.Center + Vector3.Up * lift;
		collider.Scale = lift > 0 ? new Vector3( bounds.Size.y, bounds.Size.y, bounds.Size.z ) : bounds.Size;
		Fix( stood );
		stood.AddComponent<Companion>().Renderer = renderer;
		stood.Enabled = true;
		stood.NetworkSpawn( true, null );
		return stood;
	}

	/// <summary>
	/// Gives an object a body to be picked up by. It stays upright, and is fixed where it stands until
	/// something picks it up: let go, it falls to the ground.
	/// </summary>
	internal static void Fix( GameObject placed )
	{
		var body = placed.AddComponent<Rigidbody>();
		body.Locking = new PhysicsLock { Pitch = true, Roll = true };
		body.Gravity = true;
		body.LinearDamping = Falls;
		body.AngularDamping = Settles;
		body.MotionEnabled = false;
	}

	/// <summary>
	/// Once picked up an object is loose. Let go, it comes to rest and is fixed again where it was left, so
	/// that passing bloons don't push it about.
	/// </summary>
	internal static void Settle( Component placed, ref TimeSince moved, ref bool loose )
	{
		if ( placed.IsProxy ) return;
		if ( placed.GetComponent<Rigidbody>() is not { MotionEnabled: true } body )
		{
			loose = false;
			return;
		}
		// Just let loose, it has yet to start to fall.
		if ( !loose || body.Velocity.Length > Still ) moved = 0;
		else if ( moved > Fixes ) body.MotionEnabled = false;
		loose = true;
	}

	protected override void OnStart()
	{
		if ( !Renderer.IsValid() || Renderer.Model is not { } model ) return;
		static bool Has( string name, string part ) => name.Contains( part, StringComparison.OrdinalIgnoreCase );
		var names = Enumerable.Range( 0, model.AnimationCount ).Select( model.GetAnimationName ).ToArray();
		attack = names.FirstOrDefault( n => Has( n, "Attack" ) && !Has( n, "Idle" ) );
		idle = names.FirstOrDefault( n => Has( n, "Idle" ) && !Has( n, "Attack" ) ) ?? names.FirstOrDefault( n => Has( n, "Idle" ) ) ?? names.FirstOrDefault();
		Rest();
	}

	void Rest()
	{
		attacking = false;
		if ( idle is null ) return;
		Renderer.Sequence.Name = idle;
		Renderer.Sequence.Looping = true;
	}

	bool loose;

	protected override void OnFixedUpdate() => Settle( this, ref moved, ref loose );

	OutlineMark outlineMark;

	protected override void OnUpdate()
	{
		outlineMark ??= new( GameObject );
		outlineMark.Update();
		if ( attacking && Renderer.IsValid() && Renderer.Sequence.IsFinished ) Rest();
	}

	[Rpc.Broadcast( NetFlags.HostOnly | NetFlags.Unreliable )]
	internal void Attacked()
	{
		if ( attack is null || !Renderer.IsValid() ) return;
		Renderer.Sequence.Name = attack;
		Renderer.Sequence.Looping = false;
		Renderer.Sequence.Time = 0;
		attacking = true;
	}
}
