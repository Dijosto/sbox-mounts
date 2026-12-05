using Sandbox;
using Sandbox.Npcs;
using System;
using System.Collections.Generic;

namespace Unity.BloonsTD6;

/// <summary>
/// A bloon. It floats along a track to the exit, and pops into the bloons inside it when hit.
/// </summary>
[Title( "Bloon" ), Category( "Bloons TD 6" ), Icon( "circle" )]
public sealed class Bloon : BaseNpc
{
	public const string BloonFaction = "btd6_bloon";

	/// <summary>
	/// How much of a weapon's damage is one point of the game's: what pops one layer.
	/// </summary>
	const float DamagePerLayer = 10;

	// A bloon placed by hand takes to a track this near.
	const float JoinRange = 512;

	// The bloons a popped one lets out follow each other this far apart, in the game's units.
	const float Spacing = 4;

	// A track can lead back into itself: a bloon gives up after this many.
	const int MostTracks = 64;

	[Property] public string Kind { get; set; }
	[Property] public float Radius { get; set; }

	/// <summary>
	/// The bloon this is in the game's model, where it isn't the plain one of its kind: a camo one, say.
	/// </summary>
	[Property] public string Variant { get; set; }

	/// <summary>
	/// The track the bloon is on, and how far along it.
	/// </summary>
	public BloonTrack Track { get; set; }
	public float Distance { get; set; }

	/// <summary>
	/// How far the bloon has come in all, for telling which bloon is first.
	/// </summary>
	public float Travelled { get; private set; }

	internal GameModel.Bloon Stats => stats ??= string.IsNullOrEmpty( Variant ) ? BloonKind.Find( Kind )?.Placed : BloonKind.Stats( Variant );
	GameModel.Bloon stats;

	public bool IsBlimp => Stats?.Has( BloonKind.BlimpTag ) ?? false;
	public bool IsCamo => Stats?.Has( BloonKind.CamoTag ) ?? false;

	// The health a bloon let out of another starts with, where a hit carried over into it.
	float startingHealth;
	int tracks;

	// A hit in the game's own terms, while it is being taken.
	bool gameHit, shruggedOff;
	int stoppedBy;
	List<Bloon> born;

	protected override void OnStart()
	{
		if ( Networking.IsHost && Stats is not null )
		{
			Faction = BloonFaction;
			MaxHealth = Stats.Health * DamagePerLayer;
			Health = startingHealth > 0 ? startingHealth * DamagePerLayer : MaxHealth;
		}
		base.OnStart();
		if ( !Networking.IsHost || Stats is null || Track.IsValid() ) return;

		BloonTrack nearest = null;
		float nearestGap = JoinRange, at = 0;
		foreach ( var track in Scene.GetAll<BloonTrack>() )
		{
			if ( track.Points.Count < 2 ) continue;
			float distance = track.NearestDistance( WorldPosition, out float gap );
			if ( gap >= nearestGap ) continue;
			(nearest, nearestGap, at) = (track, gap, distance);
		}
		(Track, Distance) = (nearest, at);
	}

	protected override void Think()
	{
		if ( Stats is null || !Track.IsValid() ) return;
		float step = Stats.Speed * BloonsTD6Mount.Scale * Time.Delta;
		Distance += step;
		Travelled += step;
		while ( Distance >= Track.Length )
		{
			var next = Track.TakeNext();
			if ( next is null || ++tracks > MostTracks )
			{
				GameObject.Destroy();
				return;
			}
			Distance -= Track.Length;
			Track = next;
		}
		WorldPosition = Track.PointAt( Distance, out var heading ) + Vector3.Up * (Radius + BloonsTD6Mount.Scale * 2);
		if ( IsBlimp ) WorldRotation = Rotation.LookAt( heading.WithZ( 0 ) );
	}

	/// <summary>
	/// Takes a hit of so many of the game's points of damage, from something that can't pop bloons with
	/// any of the given immunities. Returns false if the bloon shrugged it off. The bloons a pop lets out
	/// are added to <paramref name="born"/>, so what hit their parent can leave them be.
	/// </summary>
	public bool Hurt( float damage, int cantPop, GameObject attacker, List<Bloon> born = null )
	{
		if ( !Networking.IsHost || Stats is null || !GameObject.IsValid() || damage <= 0 ) return false;
		(gameHit, shruggedOff, stoppedBy, this.born) = (true, false, cantPop, born);
		try
		{
			((IDamageable)this).OnDamage( new DamageInfo( damage * DamagePerLayer, attacker, attacker ) );
		}
		finally
		{
			(gameHit, this.born) = (false, null);
		}
		return !shruggedOff;
	}

	protected override void OnDamaging( IDamageable.DamageEvent e )
	{
		if ( Stats is null ) return;

		// Any other weapon pops a layer at least, and a blast is stopped by what stops the game's.
		float damage = gameHit ? e.DamageInfo.Damage / DamagePerLayer : MathF.Max( 1, MathF.Ceiling( e.DamageInfo.Damage / DamagePerLayer ) );
		int cantPop = gameHit ? stoppedBy : e.DamageInfo.IsExplosion ? GameModel.Black : 0;
		if ( (Stats.Immune & cantPop) != 0 )
		{
			e.Cancelled = true;
			shruggedOff = true;
			Resisted( WorldPosition );
			return;
		}

		float health = Health / DamagePerLayer;
		if ( damage < health )
		{
			e.AcceptedDamage = damage * DamagePerLayer;
			Dented( WorldPosition, IsBlimp );
			return;
		}

		var left = new List<(GameModel.Bloon Bloon, float Health)>();
		foreach ( var child in Stats.Children ) Release( BloonKind.Stats( child ), IsBlimp ? 0 : damage - health, cantPop, left );
		for ( int i = 0; i < left.Count; i++ )
		{
			if ( BloonKind.Showing( left[i].Bloon ) is not { } kind || GameObject.GetPrefab( kind.Prefab ) is not { } prefab ) continue;
			var child = prefab.Clone( new CloneConfig( WorldTransform, startEnabled: false ) );
			var bloon = child.GetComponent<Bloon>( true );
			bloon.Variant = left[i].Bloon.Id;
			bloon.startingHealth = left[i].Health;
			bloon.Track = Track;
			bloon.Distance = MathF.Max( Distance - i * Spacing * BloonsTD6Mount.Scale, 0 );
			bloon.Travelled = Travelled - (Distance - bloon.Distance);
			bloon.tracks = tracks;
			child.Tags.Add( "removable" );
			child.Enabled = true;
			child.NetworkSpawn( true, null );
			born?.Add( bloon );
		}
		e.AcceptedDamage = Health;
	}

	/// <summary>
	/// What is left of a bloon let out by a pop, once the damage that popped its parent has carried over
	/// into it: itself, or what it lets out in turn. A blimp passes none of it on.
	/// </summary>
	static void Release( GameModel.Bloon bloon, float damage, int cantPop, List<(GameModel.Bloon, float)> left )
	{
		if ( bloon is null ) return;
		if ( (bloon.Immune & cantPop) != 0 || damage < bloon.Health )
		{
			left.Add( (bloon, (bloon.Immune & cantPop) != 0 ? bloon.Health : bloon.Health - damage) );
			return;
		}
		foreach ( var child in bloon.Children ) Release( BloonKind.Stats( child ), bloon.Has( BloonKind.BlimpTag ) ? 0 : damage - bloon.Health, cantPop, left );
	}

	protected override void OnDeath( IDamageable.DeathEvent e ) => Popped( WorldPosition, Radius * 2, IsBlimp, Stats is { Health: > 1 } && !IsBlimp );

	protected override GameObject CreateRagdoll() => null;

	[Rpc.Broadcast( NetFlags.HostOnly | NetFlags.Unreliable )]
	static void Popped( Vector3 position, float size, bool blimp, bool ceramic )
	{
		var sounds = blimp ? Sounds.BlimpDestroyed : ceramic ? Sounds.CeramicDestroyed : Sounds.Pop;
		Sounds.Play( sounds, position );
		if ( !blimp ) PopEffect.Show( position, size );
	}

	[Rpc.Broadcast( NetFlags.HostOnly | NetFlags.Unreliable )]
	static void Dented( Vector3 position, bool blimp ) => Sounds.Play( blimp ? Sounds.BlimpHit : Sounds.CeramicHit, position );

	[Rpc.Broadcast( NetFlags.HostOnly | NetFlags.Unreliable )]
	static void Resisted( Vector3 position ) => Sounds.Play( Sounds.Resisted, position );
}
