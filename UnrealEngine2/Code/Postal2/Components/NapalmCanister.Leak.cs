using Sandbox;
using Sandbox.Npcs;
using System.Linq;

namespace UnrealEngine2.Postal2.Weapons;

public sealed partial class NapalmCanister
{
	[Property] public GameObject LeakPrefab { get; set; }
	[Property] public float PourSpeed { get; set; }
	[Property] public float PourLift { get; set; }
	[Property] public float PourVariance { get; set; }
	[Property] public float DripInterval { get; set; }
	[Property] public int ArcSamples { get; set; }
	[Property] public Vector3 StreamAcceleration { get; set; }
	[Property] public GameObject TrailPrefab { get; set; }
	FuelTrail trail;
	ParticleEffect[] stream;
	PlayerController shooter;
	(Vector3 Position, Vector3 Velocity)[] arc;
	int newest;
	float dripTime;

	Vector3 StreamVelocity()
	{
		var dir = (-WorldRotation.Forward + Vector3.Down * 0.3f).Normal;
		var motion = shooter.IsValid() ? shooter.Velocity : Vector3.Zero;
		return FluidPour.Velocity( dir, motion, PourSpeed, PourLift );
	}

	void TraceStream( float dt )
	{
		if ( arc is null )
		{
			arc = new (Vector3, Vector3)[ArcSamples];
			for ( int i = 0; i < arc.Length; i++ ) arc[i].Position = WorldPosition;
		}
		dripTime += dt;
		while ( dripTime > DripInterval )
		{
			newest = (newest + arc.Length - 1) % arc.Length;
			arc[newest] = (WorldPosition, StreamVelocity());
			dripTime -= DripInterval;
		}
		var start = WorldPosition;
		bool obstructed = false;
		for ( int i = 0; i < arc.Length; i++ )
		{
			ref var sample = ref arc[(newest + i) % arc.Length];
			sample.Velocity += StreamAcceleration * dt;
			sample.Position += sample.Velocity * dt;
			if ( obstructed || start == sample.Position ) continue;
			var trace = Scene.Trace.Ray( start, sample.Position ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger" );
			if ( owner.IsValid() ) trace = trace.IgnoreGameObjectHierarchy( owner );
			var hit = trace.Run();
			obstructed = hit.Hit;
			start = sample.Position;
			if ( hit.Hit && hit.Body?.BodyType == PhysicsBodyType.Static )
			{
				if ( !trail.IsValid() || !trail.Extend( hit.HitPosition, hit.Normal ) )
				{
					if ( trail.IsValid() ) trail.Ignite( trail.WorldPosition );
					var patch = TrailPrefab.Clone( hit.HitPosition, Rotation.FromToRotation( Vector3.Up, hit.Normal ) );
					trail = patch.GetComponent<FuelTrail>();
					trail.Begin( owner );
					patch.NetworkSpawn();
				}
				continue;
			}
			if ( !hit.GameObject.IsValid() ) continue;
			var pawn = hit.GameObject.GetComponentInParent<BaseNpc>()?.GameObject ?? hit.GameObject.GetComponentInParent<PlayerController>()?.GameObject;
			if ( pawn?.GetComponent<IDamageable>() is not { } target ) continue;
			var damage = new DamageInfo( 10, owner, GameObject ) { Origin = WorldPosition, Position = hit.HitPosition };
			damage.Tags.Add( "burn" );
			target.OnDamage( damage );
		}
	}

	protected override void OnUpdate()
	{
		if ( !leaking || Application.IsDedicatedServer ) return;
		if ( stream is null )
		{
			var leak = LeakPrefab.Clone( global::Transform.Zero, GameObject );
			stream = leak.GetComponentsInChildren<ParticleEffect>().ToArray();
			shooter = owner?.GetComponent<PlayerController>();
		}
		FluidPour.SetVelocity( stream, StreamVelocity(), PourVariance );
	}
}
