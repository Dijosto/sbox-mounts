using Sandbox;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Unity.BloonsTD6;

/// <summary>
/// Sends the game's rounds of bloons down every track that starts in the scene, one after another.
/// Pressing it starts and stops it.
/// </summary>
[Title( "Bloon Spawner" ), Category( "Bloons TD 6" ), Icon( "play_circle" )]
public sealed class BloonSpawner : Component, Component.IPressable
{
	// The game waits for the player between rounds. Here the next starts this long after the last bloon goes.
	const float BetweenRounds = 2;

	[Sync( SyncFlags.FromHost )] public bool Running { get; set; }
	[Sync( SyncFlags.FromHost )] public int Round { get; set; }

	// What the game starts a player with, and gives for each bloon popped.
	const int StartingCash = 650, CashPerPop = 1;

	/// <summary>
	/// Whether upgrades cost cash while the bloons are being sent. Placing towers costs nothing.
	/// </summary>
	[Property, ClientEditable, Sync( SyncFlags.FromHost )] public bool UpgradesCostCash { get; set; } = true;

	/// <summary>
	/// The cash there is for upgrades: what the game starts with, and what popping bloons and picking up
	/// what farms make has added to it.
	/// </summary>
	[Property, ClientEditable, Sync( SyncFlags.FromHost )] public int Cash { get; set; } = StartingCash;

	/// <summary>
	/// The spawner whose cash upgrades are paid from, if they cost any: one that is sending bloons.
	/// </summary>
	internal static BloonSpawner Charging( Scene scene ) => scene.GetAll<BloonSpawner>().FirstOrDefault( s => s.Running && s.UpgradesCostCash );

	/// <summary>
	/// Adds to the cash, for what was picked up or popped.
	/// </summary>
	internal static void Earn( Scene scene, float cash )
	{
		if ( Networking.IsHost && cash > 0 && Charging( scene ) is { } spawner ) spawner.Cash += (int)MathF.Round( cash );
	}

	internal static void Popped( Scene scene, int pops ) => Earn( scene, pops * CashPerPop );

	// The bloons of the round, by when each is sent, and how many of them have been.
	readonly List<(float At, string Bloon)> round = [];
	int sent, turn;
	TimeSince began;
	TimeUntil next;

	bool IPressable.Press( IPressable.Event e )
	{
		Toggle();
		return true;
	}

	IPressable.Tooltip? IPressable.GetTooltip( IPressable.Event e ) => new IPressable.Tooltip(
		Running ? (UpgradesCostCash ? $"Round {Round} · ${Cash}" : $"Round {Round}") : "Bloon Spawner", Running ? "stop_circle" : "play_circle",
		Running ? "Stop the bloons" : Starts().Any() ? "Send the bloons" : "Needs a track: place a Bloon Start" );

	[Rpc.Host]
	void Toggle()
	{
		Running = !Running;
		round.Clear();
		sent = 0;
		if ( !Running )
		{
			foreach ( var bloon in Scene.GetAll<Bloon>().ToArray() )
			{
				if ( bloon.Track.IsValid() ) bloon.GameObject.Destroy();
			}
			return;
		}
		Round = 0;
		next = 0;
		Cash = StartingCash;
	}

	/// <summary>
	/// How far through sending its round a spawner that is running is, from nothing to all of it.
	/// </summary>
	internal float Through => !Running || round.Count == 0 ? 0 : sent >= round.Count ? 1 : Math.Clamp( began / Math.Max( round[^1].At, 1 ), 0, 1 );

	IEnumerable<BloonTrack> Starts() => Scene.GetAll<BloonTrack>().Where( t => t.Starts && t.Points.Count > 1 );

	protected override void OnUpdate()
	{
		if ( !Networking.IsHost || !Running ) return;

		if ( sent >= round.Count )
		{
			// The next round waits for the last bloon of this one.
			if ( Scene.GetAll<Bloon>().Any( b => b.Track.IsValid() ) )
			{
				next = BetweenRounds;
				return;
			}
			if ( !next ) return;
			if ( !Fill( Round + 1 ) )
			{
				Running = false;
				return;
			}
			Round++;
			sent = 0;
			began = 0;
			return;
		}

		var starts = Starts().ToArray();
		if ( starts.Length == 0 )
		{
			Running = false;
			return;
		}
		while ( sent < round.Count && round[sent].At <= began ) Send( round[sent++].Bloon, starts[turn++ % starts.Length] );
	}

	void Send( string id, BloonTrack track )
	{
		var stats = BloonKind.Stats( id );
		if ( BloonKind.Showing( stats ) is not { } kind || GameObject.GetPrefab( kind.Prefab ) is not { } prefab ) return;
		var made = prefab.Clone( new CloneConfig( new Transform( track.Points[0] ), startEnabled: false ) );
		var bloon = made.GetComponent<Bloon>( true );
		bloon.Variant = stats.Id;
		bloon.Track = track;
		made.Tags.Add( "removable" );
		made.Enabled = true;
		made.NetworkSpawn( true, null );
	}

	/// <summary>
	/// Lines up a round as the game sends it: each of its groups of bloons spread evenly over its time.
	/// Returns false when the game has no such round.
	/// </summary>
	bool Fill( int number )
	{
		round.Clear();
		var rounds = BloonsTD6Mount.Game.Rounds;
		if ( rounds.Count == 0 ) return FillStock( number );
		if ( number > rounds.Count ) return false;
		foreach ( var group in rounds[number - 1] )
		{
			for ( int i = 0; i < group.Count; i++ )
				round.Add( (group.Start + (group.Count > 1 ? group.Duration * i / (group.Count - 1) : 0), group.Bloon) );
		}
		round.Sort( ( a, b ) => a.At.CompareTo( b.At ) );
		return true;
	}

	// For a game whose rounds can't be read: a strongest bloon, one step stronger every other round, and more
	// bloons each round.
	const int RoundsPerStep = 2, FirstRoundBloons = 12, MoreBloonsEachRound = 3;
	const float BetweenBloons = 0.45f;

	bool FillStock( int number )
	{
		var kinds = BloonKind.All;
		int strongest = (number - 1) / RoundsPerStep;
		if ( strongest >= kinds.Length ) return false;
		int bloons = kinds[strongest].Stock.Has( BloonKind.BlimpTag ) ? 1 + (number - 1) % RoundsPerStep : FirstRoundBloons + MoreBloonsEachRound * (number - 1);
		for ( int i = 0; i < bloons; i++ ) round.Add( (i * BetweenBloons, kinds[Math.Max( strongest - i % 3, 0 )].Id) );
		return true;
	}
}
