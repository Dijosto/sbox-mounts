using Sandbox;
using System;
using System.Collections.Generic;

namespace UnrealEngine4.Spyro;

/// <summary>
/// Something an enemy throws or shoots: it flies as its own game sets it flying, hurts the player it meets, and
/// ends in the effect and the sound it is given for hitting or for running out.
/// </summary>
[Title( "Spyro Projectile" ), Category( "Spyro" ), Icon( "bolt" )]
public sealed class Projectile : Component
{
	[Property, Sync( SyncFlags.FromHost )] public Vector3 Velocity { get; set; }
	[Property] public float TopSpeed { get; set; }
	[Property] public float Life { get; set; } = 5;
	[Property] public float Fall { get; set; }
	[Property] public float Radius { get; set; } = 8;
	[Property] public float Damage { get; set; } = 25;
	[Property] public bool Homing { get; set; }

	/// <summary>
	/// How fast it may turn toward the player, in degrees a second against the time it has flown: to the side, and
	/// up and down. With neither it keeps the line it was let off on, unless it homes with no curve given.
	/// </summary>
	[Property] public List<Vector2> TurnAcross { get; set; } = [];
	[Property] public List<Vector2> TurnUpDown { get; set; } = [];
	[Property] public bool EndsOnHit { get; set; } = true;
	[Property] public bool Bounces { get; set; }
	[Property] public float Bounciness { get; set; }
	[Property] public bool Turns { get; set; }
	[Property, Sync( SyncFlags.FromHost )] public string Trail { get; set; }
	[Property] public string HitEffect { get; set; }
	[Property] public string HitSound { get; set; }
	[Property] public string ExpireEffect { get; set; }
	[Property] public string ExpireSound { get; set; }

	/// <summary>Who let it off: it passes through them.</summary>
	[Property] public GameObject Thrower { get; set; }

	// Things fall as they do in its own game; one that homes comes round this fast.
	const float Gravity = 980 / 2.54f;
	const float HomingTurn = 2;

	float flown;
	bool ended;

	protected override void OnStart()
	{
		// What streams from it as it flies is each player's own to draw.
		if ( Trail is not null && PrefabFile.Load( Trail ) is { } trail )
		{
			var streaming = GameObject.Clone( trail, new CloneConfig { Parent = GameObject, StartEnabled = true, Transform = global::Transform.Zero } );
			streaming.NetworkMode = NetworkMode.Never;
		}
	}

	protected override void OnFixedUpdate()
	{
		if ( IsProxy || ended ) return;
		flown += Time.Delta;
		if ( flown > Life )
		{
			End( false, WorldPosition );
			return;
		}

		var velocity = Velocity + Vector3.Down * Gravity * Fall * Time.Delta;
		if ( (Homing || TurnAcross.Count > 0 || TurnUpDown.Count > 0) && Nearest() is { } target )
		{
			var wanted = target.WorldPosition + Vector3.Up * 24 - WorldPosition;
			if ( TurnAcross.Count == 0 && TurnUpDown.Count == 0 )
				velocity = Vector3.Lerp( velocity, wanted.Normal * velocity.Length, MathF.Min( HomingTurn * Time.Delta, 1 ) ).Normal * velocity.Length;
			else
			{
				var heading = Rotation.LookAt( velocity ).Angles();
				var sought = Rotation.LookAt( wanted ).Angles();
				heading.yaw = Toward( heading.yaw, sought.yaw, At( TurnAcross, flown ) * Time.Delta );
				heading.pitch = Toward( heading.pitch, sought.pitch, At( TurnUpDown, flown ) * Time.Delta );
				velocity = heading.ToRotation().Forward * velocity.Length;
			}
		}
		if ( TopSpeed > 0 && velocity.Length > TopSpeed ) velocity = velocity.Normal * TopSpeed;

		var to = WorldPosition + velocity * Time.Delta;
		var hit = Scene.Trace.Sphere( Radius, WorldPosition, to ).IgnoreGameObjectHierarchy( GameObject ).IgnoreGameObjectHierarchy( Thrower ).WithoutTags( "trigger", "npc" ).Run();
		if ( hit.Hit )
		{
			bool struck = hit.GameObject.IsValid() && hit.GameObject.Tags.Has( "player" );
			if ( struck ) hit.GameObject.GetComponentInParent<IDamageable>()?.OnDamage( new DamageInfo( Damage, Thrower, GameObject ) { Origin = WorldPosition, Position = hit.HitPosition } );
			if ( struck || EndsOnHit || !Bounces )
			{
				End( true, hit.HitPosition );
				return;
			}

			// It comes off what it struck with what spring it has.
			velocity = Vector3.Reflect( velocity, hit.Normal ) * Bounciness;
			to = hit.EndPosition + hit.Normal * 0.5f;
			if ( velocity.Length < 10 )
			{
				End( true, hit.HitPosition );
				return;
			}
		}

		WorldPosition = to;
		Velocity = velocity;
		if ( Turns && velocity.LengthSquared > 1 ) WorldRotation = Rotation.LookAt( velocity );
	}

	GameObject Nearest()
	{
		GameObject nearest = null;
		foreach ( var player in Scene.GetAllComponents<PlayerController>() )
			if ( !nearest.IsValid() || player.WorldPosition.DistanceSquared( WorldPosition ) < nearest.WorldPosition.DistanceSquared( WorldPosition ) ) nearest = player.GameObject;
		return nearest;
	}

	static float Toward( float from, float to, float most )
	{
		float turn = Angles.NormalizeAngle( to - from );
		return from + Math.Clamp( turn, -MathF.Abs( most ), MathF.Abs( most ) );
	}

	/// <summary>
	/// A curve's value at a time: between the keys either side of it, and the end keys' beyond them.
	/// </summary>
	static float At( List<Vector2> keys, float time )
	{
		if ( keys.Count == 0 ) return 0;
		if ( time <= keys[0].x ) return keys[0].y;
		for ( int i = 1; i < keys.Count; i++ )
			if ( time <= keys[i].x ) return MathX.Lerp( keys[i - 1].y, keys[i].y, (time - keys[i - 1].x) / MathF.Max( keys[i].x - keys[i - 1].x, 0.0001f ) );
		return keys[^1].y;
	}

	void End( bool hit, Vector3 at )
	{
		ended = true;
		Ended( hit, at );
		GameObject.Destroy();
	}

	[Rpc.Broadcast]
	void Ended( bool hit, Vector3 at )
	{
		string sound = hit ? HitSound : ExpireSound;
		string effect = hit ? HitEffect : ExpireEffect;
		if ( sound is not null && GameResource.Load<SoundEvent>( sound ) is { } heard ) Sound.Play( heard, at );
		if ( effect is not null && PrefabFile.Load( effect ) is { } burst )
		{
			var spawned = GameObject.Clone( burst, new Transform( at, WorldRotation ) );
			spawned.NetworkMode = NetworkMode.Never;
		}
	}
}
