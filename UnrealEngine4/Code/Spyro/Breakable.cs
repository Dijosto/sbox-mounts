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

	/// <summary>The models of the pieces it breaks into, each where it sits in the whole.</summary>
	[Property] public List<string> Pieces { get; set; } = [];

	/// <summary>The effect let off as it breaks.</summary>
	[Property] public string BreakEffect { get; set; }

	// How fast its pieces are thrown, the fastest its own game lets a piece go; and how long they lie.
	const float Thrown = 400 / 2.54f;
	const float Lying = 3;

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
		if ( BreakEffect is not null && PrefabFile.Load( BreakEffect ) is { } effect )
		{
			var burst = GameObject.Clone( effect, WorldTransform );
			burst.NetworkMode = NetworkMode.Never;
		}

		// Its pieces stand where the whole stood, and are thrown out from its middle.
		var whole = GetComponentInChildren<ModelRenderer>();
		var stood = whole.IsValid() ? whole.WorldTransform : WorldTransform;
		var middle = whole.IsValid() ? whole.Bounds.Center : WorldPosition;
		foreach ( string piece in Pieces )
		{
			var model = Model.Load( piece );
			if ( model is null || model.IsError ) continue;
			var go = new GameObject( true, "Piece" ) { WorldTransform = stood, NetworkMode = NetworkMode.Never };
			go.Tags.Add( "debris" );
			go.AddComponent<ModelRenderer>().Model = model;
			var flung = go.AddComponent<Debris>();
			var out_ = (stood.PointToWorld( model.Bounds.Center ) - middle).Normal;
			flung.Velocity = (out_ + Vector3.Up * 0.8f + Vector3.Random * 0.3f) * Thrown * Game.Random.Float( 0.5f, 1 );
			flung.Spin = Vector3.Random * 400;
			flung.Middle = model.Bounds.Center;
			flung.Lying = Lying;
		}
	}
}


/// <summary>
/// A piece of something broken: thrown, it falls and tumbles, comes to lie on the ground, and after a while shrinks
/// away. It moves by itself, with nothing to push or be pushed by: pieces start out touching one another.
/// </summary>
public sealed class Debris : Component
{
	[Property] public Vector3 Velocity { get; set; }

	/// <summary>How it tumbles, in degrees a second about each axis.</summary>
	[Property] public Vector3 Spin { get; set; }

	/// <summary>Its middle, in its own terms, which is what meets the ground.</summary>
	[Property] public Vector3 Middle { get; set; }
	[Property] public float Lying { get; set; } = 3;

	const float Gravity = 980 / 2.54f;
	const float Going = 0.5f;
	const float Spring = 0.35f;
	float lain;
	bool resting;
	Vector3 size;

	protected override void OnStart() => size = WorldScale;

	protected override void OnUpdate()
	{
		lain += Time.Delta;
		if ( lain > Lying ) WorldScale = size * MathF.Max( 1 - (lain - Lying) / Going, 0.01f );
		if ( lain > Lying + Going )
		{
			GameObject.Destroy();
			return;
		}
		if ( resting ) return;

		Velocity += Vector3.Down * Gravity * Time.Delta;
		var from = WorldTransform.PointToWorld( Middle );
		var to = from + Velocity * Time.Delta;
		var hit = Scene.Trace.Ray( from, to + Velocity.Normal * 2 ).WithoutTags( "player", "npc", "trigger", "debris" ).Run();
		if ( hit.Hit )
		{
			// It comes off what it met with some of its spring, and lies once it has little left.
			Velocity = Vector3.Reflect( Velocity, hit.Normal ) * Spring;
			Spin *= Spring;
			to = hit.HitPosition + hit.Normal * 2;
			if ( Velocity.Length < 30 && hit.Normal.z > 0.5f ) resting = true;
		}
		WorldRotation = Rotation.From( new Angles( Spin.x, Spin.y, Spin.z ) * Time.Delta ) * WorldRotation;
		WorldPosition += to - WorldTransform.PointToWorld( Middle );
	}
}
