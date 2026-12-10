using Sandbox;
using System;

namespace UnrealEngine4.Spyro;

/// <summary>
/// Something lying about a level to be picked up: a gem, for the most part. It goes to whoever walks into it, with
/// the sound and the sparkle its own game gives it.
/// </summary>
[Title( "Spyro Loot" ), Category( "Spyro" ), Icon( "diamond" )]
public sealed class Loot : Component, Component.ITriggerListener
{
	/// <summary>What it is worth to whoever takes it.</summary>
	[Property] public int Value { get; set; } = 1;

	/// <summary>The sound event played as it is taken.</summary>
	[Property] public string CollectSound { get; set; }

	/// <summary>The effect left where it lay.</summary>
	[Property] public string CollectEffect { get; set; }

	// How long it takes to fly to its taker.
	const float Flight = 0.25f;

	GameObject taker;
	Vector3 from;
	TimeSince taken;

	void ITriggerListener.OnTriggerEnter( Collider other )
	{
		if ( !Networking.IsHost || taker.IsValid() || !other.GameObject.Tags.Has( "player" ) ) return;
		Take( other.GameObject.Root );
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
