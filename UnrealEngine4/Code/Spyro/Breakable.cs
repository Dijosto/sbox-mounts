using Sandbox;
using System;
using System.Collections.Generic;

namespace UnrealEngine4.Spyro;

/// <summary>
/// Something that breaks when it is hit and gives up what it held: a treasure chest.
/// </summary>
[Title( "Spyro Breakable" ), Category( "Spyro" ), Icon( "inventory_2" )]
public sealed class Breakable : Component, Component.IDamageable
{
	/// <summary>The items that spring out of it, as prefabs.</summary>
	[Property] public List<string> Holds { get; set; } = [];

	/// <summary>The sound event of its breaking.</summary>
	[Property] public string BreakSound { get; set; }

	/// <summary>Whether anything a player does breaks it at all.</summary>
	[Property] public bool Breaks { get; set; } = true;

	bool broken;

	void IDamageable.OnDamage( in DamageInfo damage )
	{
		if ( !Networking.IsHost || broken || !Breaks ) return;
		broken = true;
		Broke();

		// What it held springs out through where it stood.
		foreach ( var solid in GetComponentsInChildren<Collider>() ) solid.Enabled = false;
		Loot.Spill( Holds, WorldPosition + Vector3.Up * 8 );
		GameObject.Destroy();
	}

	[Rpc.Broadcast]
	void Broke()
	{
		if ( BreakSound is not null && GameResource.Load<SoundEvent>( BreakSound ) is { } sound ) Sound.Play( sound, WorldPosition );
	}
}
