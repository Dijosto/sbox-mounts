using Sandbox;
using System;
using System.Collections.Generic;

namespace UnrealEngine4.Spyro;

/// <summary>
/// Something lying about a level to be picked up: a gem, for the most part. It goes to whoever walks into it, with
/// the sound and the sparkle its own game gives it.
/// </summary>
[Title( "Spyro Loot" ), Category( "Spyro" ), Icon( "diamond" )]
public sealed class Loot : Component, Component.ITriggerListener
{
	/// <summary>What it is called.</summary>
	[Property] public string Title { get; set; }

	/// <summary>What it is worth to whoever takes it.</summary>
	[Property] public int Value { get; set; } = 1;

	/// <summary>The sound event played as it is taken.</summary>
	[Property] public string CollectSound { get; set; }

	/// <summary>The effect left where it lay.</summary>
	[Property] public string CollectEffect { get; set; }

	/// <summary>How long after it lands it can first be taken.</summary>
	[Property] public float Wait { get; set; } = 0.3f;

	/// <summary>
	/// Throws items out of something broken or beaten: each springs up and comes down a little way off. Host only.
	/// </summary>
	public static void Spill( List<string> items, Vector3 from )
	{
		if ( !Networking.IsHost || items is null ) return;
		for ( int i = 0; i < items.Count; i++ )
		{
			if ( PrefabFile.Load( items[i] ) is not { } prefab ) continue;
			var go = GameObject.Clone( prefab, new Transform( from, Rotation.FromYaw( Game.Random.Float( 0, 360 ) ) ) );
			float turn = (i + Game.Random.Float( 0, 1 )) / items.Count * MathF.PI * 2;
			go.Name = go.GetComponent<Loot>()?.Title ?? go.Name;
			if ( go.GetComponent<Loot>() is { } loot ) loot.Toss( new Vector3( MathF.Cos( turn ), MathF.Sin( turn ), 0 ) * Game.Random.Float( 25, 45 ) + Vector3.Up * 190 );
			go.NetworkSpawn();
		}
	}

	// It falls as things fall in its own game.
	const float Gravity = 980 / 2.54f;

	Vector3 thrown;
	bool flying;
	TimeSince landed = 10;

	void Toss( Vector3 velocity )
	{
		thrown = velocity;
		flying = true;
	}

	protected override void OnFixedUpdate()
	{
		if ( IsProxy ) return;
		if ( waited && !flying && landed >= Wait )
		{
			waited = false;
			foreach ( var other in GetComponent<SphereCollider>()?.Touching ?? [] ) Reach( other );
		}
		if ( !flying ) return;
		thrown += Vector3.Down * Gravity * Time.Delta;
		var to = WorldPosition + thrown * Time.Delta;
		var hit = Scene.Trace.Ray( WorldPosition + Vector3.Up * 2, to ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "player", "npc", "trigger" ).Run();
		if ( !hit.Hit )
		{
			WorldPosition = to;
			return;
		}

		// It stays where it comes down; a wall only stops it going on.
		if ( hit.Normal.z > 0.5f && thrown.z <= 0 )
		{
			WorldPosition = hit.HitPosition;
			flying = false;
			landed = 0;
		}
		else
		{
			thrown = thrown.WithX( 0 ).WithY( 0 ).WithZ( MathF.Min( thrown.z, 0 ) );
		}
	}

	// How long it takes to fly to its taker.
	const float Flight = 0.25f;

	GameObject taker;
	Vector3 from;
	TimeSince taken;

	void ITriggerListener.OnTriggerEnter( Collider other )
	{
		Reach( other );
	}

	// Someone stood in it before it could be taken, and may be standing there still.
	bool waited;

	void Reach( Collider other )
	{
		if ( !Networking.IsHost || taker.IsValid() || !other.GameObject.Tags.Has( "player" ) ) return;
		if ( flying || landed < Wait ) waited = true;
		else Take( other.GameObject.Root );
	}

	[Rpc.Broadcast]
	void Take( GameObject by )
	{
		if ( taker.IsValid() || !by.IsValid() ) return;
		taker = by;
		from = WorldPosition;
		taken = 0;
		if ( CollectSound is not null && GameResource.Load<SoundEvent>( CollectSound ) is { } sound ) Sound.Play( sound, WorldPosition );
		if ( CollectEffect is not null && PrefabFile.Load( CollectEffect ) is { } effect )
		{
			var spawned = GameObject.Clone( effect, new Transform( WorldPosition, WorldRotation ) );
			spawned.NetworkMode = NetworkMode.Never;
		}
	}

	protected override void OnUpdate()
	{
		if ( !taker.IsValid() ) return;

		// It flies to whoever took it, shrinking as it goes, and is gone when it gets there.
		float along = MathF.Min( taken / Flight, 1 );
		WorldPosition = Vector3.Lerp( from, taker.WorldPosition + Vector3.Up * 16, along );
		LocalScale = MathF.Max( 1 - along, 0.01f );
		if ( along >= 1 && Networking.IsHost ) GameObject.Destroy();
	}
}
