using Sandbox;

namespace UnrealEngine2.Postal2.Weapons;

public sealed class GaryHead : Component, Component.IDamageable
{
	public record struct Guidance( float StartDelay, float Interval, Vector3 Adjust, float Speed, float Thrust, float RandomChance, float RandomThrust, float Rebound, float SpinDamping );
	[Property] public Guidance Seeking { get; set; }
	[Property] public GameObject FlightAudio { get; set; }
	[Property] public GameObject Blast { get; set; }
	[Property] public float Speed { get; set; }
	[Property] public float MaximumSpeed { get; set; }
	[Property] public float Spin { get; set; }
	[Property] public float Radius { get; set; }
	GameObject attacker, target;
	Vector3 velocity, acceleration;
	Angles spin;
	float spinRate;
	[Sync( SyncFlags.FromHost )] TimeSince launched { get; set; }
	TimeUntil nextTurn;

	internal void Launch( GameObject owner )
	{
		attacker = owner;
		var direction = WorldRotation.Forward;
		velocity = direction * Speed;
		launched = 0;
		SetSpin( Spin );
		if ( Seeking.Interval <= 0 ) return;
		const float range = 1500 * Units.InchesPerUnit;
		var trace = Scene.Trace.Ray( WorldPosition + direction * (2 * Radius), WorldPosition + direction * range )
			.IgnoreGameObjectHierarchy( owner ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger" ).Run();
		target = SeekingRocket.FindTarget( GameObject, owner, trace.GameObject, trace.EndPosition, range );
		nextTurn = Seeking.StartDelay + Seeking.Interval;
	}

	protected override void OnUpdate()
	{
		if ( !Application.IsDedicatedServer && !FlightAudio.Enabled && launched >= Seeking.StartDelay ) FlightAudio.Enabled = true;
	}

	void SetSpin( float rate )
	{
		spinRate = rate;
		float Roll() => Game.Random.Float( -rate, rate );
		spin = new( Roll(), Roll(), Roll() );
	}

	void Bounce( Vector3 normal )
	{
		velocity = Vector3.Reflect( velocity, normal );
		if ( Seeking.Interval <= 0 ) return;
		velocity *= Seeking.Rebound;
		SetSpin( spinRate * Seeking.SpinDamping );
	}

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost || GameObject.IsDestroyed ) return;
		if ( target.IsValid() && nextTurn <= 0 )
		{
			nextTurn = Seeking.Interval;
			var aim = (target.WorldPosition - WorldPosition).Normal;
			velocity = ((Vector3.One - Seeking.Adjust) * velocity.Normal + Seeking.Adjust * aim) * Seeking.Speed;
			acceleration = Seeking.Adjust * aim * Seeking.Thrust;
			if ( Game.Random.Float() < Seeking.RandomChance ) acceleration.z += Seeking.RandomThrust * (Game.Random.Float() - 0.5f);
		}
		velocity = (velocity + acceleration * Time.Delta).ClampLength( MaximumSpeed );
		var end = WorldPosition + velocity * Time.Delta;
		var trace = Scene.Trace.Ray( WorldPosition, end ).Radius( Radius ).WithoutTags( "trigger" ).IgnoreGameObjectHierarchy( GameObject );
		if ( attacker.IsValid() ) trace = trace.IgnoreGameObjectHierarchy( attacker );
		var hit = trace.Run();
		WorldRotation *= Rotation.From( spin * Time.Delta );
		if ( hit.Hit )
		{
			bool pawn = SeekingRocket.TargetFor( hit.GameObject, attacker ).IsValid();
			bool wall = hit.Body?.BodyType == PhysicsBodyType.Static;
			if ( pawn || wall )
			{
				WorldPosition = hit.EndPosition;
				if ( !pawn && wall && (target.IsValid() || Seeking.Interval <= 0 && hit.Normal.z < -0.5f && System.MathF.Abs( velocity.Normal.Dot( hit.Normal ) ) < 0.4f) )
				{
					Bounce( hit.Normal );
					WorldPosition += hit.Normal * 0.1f;
				}
				else Explode( hit.HitPosition, hit.Normal, pawn );
				return;
			}
		}
		WorldPosition = end;
	}

	void IDamageable.OnDamage( in DamageInfo damage )
	{
		if ( !Networking.IsHost || GameObject.IsDestroyed || damage.Damage <= 0 ) return;
		if ( damage.Tags.Has( "burn" ) || damage.Tags.Has( "shock" ) || damage.Tags.Has( "vomit" ) || damage.Tags.Has( "anthrax" ) ) return;
		if ( damage.Tags.Has( "blunt" ) && (Seeking.Interval <= 0 || target.IsValid()) )
		{
			var origin = damage.Attacker.IsValid() ? damage.Attacker.WorldPosition : damage.Position;
			Bounce( (origin - WorldPosition).Normal );
			return;
		}
		Explode( damage.Position, Vector3.Up, false );
	}

	void Explode( Vector3 position, Vector3 normal, bool pawn )
	{
		var blast = Blast.Clone( position, Rotation.FromToRotation( Vector3.Up, normal ) );
		blast.GetComponent<Explosion>().Ignite( attacker, pawn, !pawn && normal.z > 0.8f && Scene.Trace.Ray( position + Vector3.Up, position + Vector3.Down * (22 * Units.InchesPerUnit) ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger" ).Run().Hit );
		blast.NetworkSpawn();
		GameObject.Destroy();
	}
}
