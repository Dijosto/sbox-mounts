using Sandbox;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Unity.BloonsTD6;

/// <summary>
/// Sends rounds of bloons down every track that starts in the scene, each round stronger than the last.
/// Pressing it starts and stops it.
/// </summary>
[Title( "Bloon Spawner" ), Category( "Bloons TD 6" ), Icon( "play_circle" )]
public sealed class BloonSpawner : Component, Component.IPressable
{
	// A round has a strongest bloon, one step stronger every other round, and more bloons each round.
	const int RoundsPerStep = 2, FirstRoundBloons = 12, MoreBloonsEachRound = 3;

	// Blimps come one for every so many rounds past the first that brought one.
	const int RoundsPerBlimp = 3;

	const float BetweenBloons = 0.45f, BetweenBlimps = 2.5f, BetweenRounds = 4;

	[Sync( SyncFlags.FromHost )] public bool Running { get; set; }
	[Sync( SyncFlags.FromHost )] public int Round { get; set; }

	readonly Queue<BloonKind> waiting = new();
	readonly List<Bloon> sent = [];
	TimeUntil next;
	int turn;

	bool IPressable.Press( IPressable.Event e )
	{
		Toggle();
		return true;
	}

	IPressable.Tooltip? IPressable.GetTooltip( IPressable.Event e ) => new IPressable.Tooltip(
		Running ? $"Round {Round}" : "Bloon Spawner", Running ? "stop_circle" : "play_circle",
		Running ? "Stop the bloons" : Starts().Any() ? "Send the bloons" : "Needs a track: place a Bloon Start" );

	[Rpc.Host]
	void Toggle()
	{
		Running = !Running;
		waiting.Clear();
		if ( !Running )
		{
			foreach ( var bloon in Scene.GetAll<Bloon>().ToArray() )
			{
				if ( bloon.Track.IsValid() ) bloon.GameObject.Destroy();
			}
			sent.Clear();
			return;
		}
		Round = 0;
		next = 0;
	}

	IEnumerable<BloonTrack> Starts() => Scene.GetAll<BloonTrack>().Where( t => t.Starts && t.Points.Count > 1 );

	protected override void OnUpdate()
	{
		if ( !Networking.IsHost || !Running || !next ) return;

		if ( waiting.Count == 0 )
		{
			// The next round waits for the last bloon of this one.
			sent.RemoveAll( b => !b.IsValid() );
			if ( sent.Count > 0 && Scene.GetAll<Bloon>().Any( b => b.Track.IsValid() ) ) return;
			sent.Clear();
			Fill( ++Round );
			next = Round > 1 ? BetweenRounds : 0;
			return;
		}

		var starts = Starts().ToArray();
		if ( starts.Length == 0 )
		{
			Running = false;
			return;
		}
		var kind = waiting.Dequeue();
		var track = starts[turn++ % starts.Length];
		var prefab = GameObject.GetPrefab( kind.Prefab );
		next = kind.Blimp ? BetweenBlimps : BetweenBloons;
		if ( prefab is null ) return;

		var made = prefab.Clone( new CloneConfig( new Transform( track.Points[0] ), startEnabled: false ) );
		var bloon = made.GetComponent<Bloon>( true );
		bloon.Track = track;
		made.Tags.Add( "removable" );
		made.Enabled = true;
		made.NetworkSpawn( true, null );
		sent.Add( bloon );
	}

	/// <summary>
	/// Lines up a round: mostly its strongest bloon and the two below it, or a few blimps with an escort.
	/// </summary>
	void Fill( int round )
	{
		var kinds = BloonKind.All;
		int strongest = Math.Min( (round - 1) / RoundsPerStep, kinds.Length - 1 );
		int firstBlimp = Array.FindIndex( kinds, k => k.Blimp );
		int bloons = FirstRoundBloons + MoreBloonsEachRound * (round - 1);
		if ( strongest >= firstBlimp )
		{
			int firstBlimpRound = firstBlimp * RoundsPerStep + 1;
			int blimps = 1 + (round - firstBlimpRound) / RoundsPerBlimp;
			for ( int i = 0; i < bloons; i++ ) waiting.Enqueue( kinds[firstBlimp - 1 - i % 3] );
			for ( int i = 0; i < blimps; i++ ) waiting.Enqueue( kinds[Math.Max( strongest - i % 2, firstBlimp )] );
			return;
		}
		for ( int i = 0; i < bloons; i++ ) waiting.Enqueue( kinds[Math.Max( strongest - i % 3, 0 )] );
	}
}
