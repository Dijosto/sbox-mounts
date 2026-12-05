using Sandbox;
using System;
using System.Collections.Generic;

namespace Unity.BloonsTD6;

/// <summary>
/// A bloon. It floats along a track to the exit, and pops into the bloons inside it when hit.
/// </summary>
[Title( "Bloon" ), Category( "Bloons TD 6" ), Icon( "circle" )]
public sealed class Bloon : Component, Component.IDamageable
{
	/// <summary>
	/// How much of a weapon's damage pops one layer.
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

	[Sync( SyncFlags.FromHost )] public float Health { get; set; }

	public float MaxHealth => Definition?.Health ?? 0;

	/// <summary>
	/// The track the bloon is on, and how far along it.
	/// </summary>
	public BloonTrack Track { get; set; }
	public float Distance { get; set; }

	/// <summary>
	/// How far the bloon has come in all, for telling which bloon is first.
	/// </summary>
	public float Travelled { get; private set; }

	internal BloonKind Definition => definition ??= BloonKind.Find( Kind );
	BloonKind definition;
	int tracks;

	protected override void OnStart()
	{
		if ( !Networking.IsHost || Definition is null ) return;
		if ( Health <= 0 ) Health = Definition.Health;
		if ( Track.IsValid() ) return;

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

	protected override void OnUpdate()
	{
		if ( Networking.IsHost ) Float();
	}

	void Float()
	{
		if ( Definition is null || !Track.IsValid() ) return;
		float step = Definition.Speed * BloonsTD6Mount.Scale * Time.Delta;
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
		if ( Definition.Blimp ) WorldRotation = Rotation.LookAt( heading.WithZ( 0 ) );
	}

	void IDamageable.OnDamage( in DamageInfo damage )
	{
		if ( !Networking.IsHost ) return;
		float layers = MathF.Max( 1, MathF.Ceiling( damage.Damage / DamagePerLayer ) );
		Hurt( layers, damage.IsExplosion ? DamageKinds.Explosion : DamageKinds.Normal );
	}

	/// <summary>
	/// Takes a hit of so many layers. Returns false if the bloon shrugged it off. The bloons a pop lets out
	/// are added to <paramref name="born"/>, so what hit their parent can leave them be.
	/// </summary>
	public bool Hurt( float layers, DamageKinds kind, List<Bloon> born = null )
	{
		if ( !Networking.IsHost || Definition is null || !GameObject.IsValid() || layers <= 0 ) return false;
		if ( Definition.Resists( kind ) )
		{
			Resisted( WorldPosition );
			return false;
		}
		if ( layers < Health )
		{
			Health -= layers;
			Dented( WorldPosition, Definition.Blimp );
			return true;
		}

		var left = new List<(BloonKind Kind, float Health)>();
		Definition.Hit( Health, layers, kind, left );
		for ( int i = 0; i < left.Count; i++ )
		{
			var prefab = GameObject.GetPrefab( left[i].Kind.Prefab );
			if ( prefab is null ) continue;
			var child = prefab.Clone( new CloneConfig( WorldTransform, startEnabled: false ) );
			var bloon = child.GetComponent<Bloon>( true );
			bloon.Health = left[i].Health;
			bloon.Track = Track;
			bloon.Distance = MathF.Max( Distance - i * Spacing * BloonsTD6Mount.Scale, 0 );
			bloon.Travelled = Travelled - (Distance - bloon.Distance);
			bloon.tracks = tracks;
			child.Tags.Add( "removable" );
			child.Enabled = true;
			child.NetworkSpawn( true, null );
			born?.Add( bloon );
		}
		Popped( WorldPosition, Radius * 2, Definition.Blimp, Definition.Health > 1 && !Definition.Blimp );
		GameObject.Destroy();
		return true;
	}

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
