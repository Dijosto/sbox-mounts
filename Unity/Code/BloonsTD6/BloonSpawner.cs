using Sandbox;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Unity.BloonsTD6;

/// <summary>
/// Sends the game's rounds of bloons down every track that starts in the scene, one after another.
/// Pressing it starts it; the select tool's inspector stops it (holding use frees the cursor for its panel, so a press
/// mustn't stop it).
/// </summary>
[Title( "Bloon Spawner" ), Category( "Bloons TD 6" ), Icon( "play_circle" )]
public sealed class BloonSpawner : Component, Component.IPressable
{
	// The game waits for the player between rounds. Here the next starts this long after the last bloon goes.
	const float BetweenRounds = 2;

	[Sync( SyncFlags.FromHost )] public bool Running { get; set; }
	[Sync( SyncFlags.FromHost )] public int Round { get; set; }

	// What the game starts a player with on its middle difficulty: cash and lives.
	const int GameCash = 650, GameLives = 150;

	/// <summary>
	/// Whether it is sending bloons: ticking it starts them from the round chosen, clearing it stops them.
	/// </summary>
	[Property, ClientEditable, Group( "Rounds" ), Title( "Sending Bloons" )]
	public bool Sending
	{
		get => Running;
		set { if ( value != Running ) Toggle(); }
	}

	/// <summary>
	/// The round the bloons start from when they are next sent.
	/// </summary>
	[Property, ClientEditable, Group( "Rounds" ), Range( 1, 140 ), Step( 1 ), ShowIf( nameof( Running ), false ), Sync( SyncFlags.FromHost )] public int FirstRound { get; set; } = 1;

	/// <summary>
	/// Whether each round follows the last by itself. If not, the next waits to be sent.
	/// </summary>
	[Property, ClientEditable, Group( "Rounds" ), Sync( SyncFlags.FromHost )] public bool RoundsFollow { get; set; } = true;

	/// <summary>
	/// Ticking it sends the next round now, when rounds wait to be sent: a button.
	/// </summary>
	[Property, ClientEditable, Group( "Rounds" ), Title( "Send Next Round Now" ), ShowIf( nameof( Running ), true )]
	public bool SendNext
	{
		get => false;
		set { if ( value ) AskNext(); }
	}

	[Rpc.Host]
	void AskNext() => asked = true;

	bool asked;

	/// <summary>
	/// How fast the bloons go and come, as the game's fast forward: one is its usual speed.
	/// </summary>
	[Property, ClientEditable, Group( "Rounds" ), Range( 0.25f, 4 ), Step( 0.25f ), Sync( SyncFlags.FromHost )] public float Speed { get; set; } = 1;

	/// <summary>
	/// The round it is sending, and how many there are.
	/// </summary>
	[Property, ReadOnly, Group( "Rounds" ), Title( "Round" )]
	public string RoundNow => Running ? $"{Round} of {Math.Max( BloonsTD6Mount.Game.Rounds.Count, Round )}" : "Not sending";

	/// <summary>
	/// The cash a game starts with, and how much each bloon popped gives.
	/// </summary>
	[Property, ClientEditable, Group( "Cash" ), Sync( SyncFlags.FromHost )] public int StartingCash { get; set; } = GameCash;
	[Property, ClientEditable, Group( "Cash" ), Range( 0, 5 ), Step( 0.25f ), Sync( SyncFlags.FromHost )] public float CashPerPop { get; set; } = 1;

	/// <summary>
	/// Whether bloons that reach the end of the track cost lives, and the bloons stop when none are left.
	/// </summary>
	[Property, ClientEditable, Group( "Lives" ), Sync( SyncFlags.FromHost )] public bool BloonsCostLives { get; set; } = true;
	[Property, ClientEditable, Group( "Lives" ), ShowIf( nameof( BloonsCostLives ), true ), Sync( SyncFlags.FromHost )] public int StartingLives { get; set; } = GameLives;
	[Property, ClientEditable, Group( "Lives" ), ShowIf( nameof( BloonsCostLives ), true ), Sync( SyncFlags.FromHost )] public int Lives { get; set; } = GameLives;

	/// <summary>
	/// How much faster a spawner that is sending bloons has them go.
	/// </summary>
	internal static float Pace( Scene scene ) => scene.GetAll<BloonSpawner>().FirstOrDefault( s => s.Running )?.Speed ?? 1;

	/// <summary>
	/// A bloon got to the end of its track: it costs as many lives as it would have taken pops.
	/// </summary>
	// Until when bloons that get to the end cost no lives: an ability keeps them from it.
	TimeUntil shielded;

	/// <summary>
	/// Has bloons that get to the end of their track cost no lives for a while.
	/// </summary>
	internal static void Shield( Scene scene, float seconds )
	{
		if ( !Networking.IsHost ) return;
		foreach ( var spawner in scene.GetAll<BloonSpawner>() ) spawner.shielded = MathF.Max( spawner.shielded, seconds );
	}

	internal static void Leaked( Scene scene, GameModel.Bloon bloon )
	{
		if ( !Networking.IsHost || scene.GetAll<BloonSpawner>().FirstOrDefault( s => s.Running && s.BloonsCostLives ) is not { } spawner || !spawner.shielded ) return;
		spawner.Lives -= (int)MathF.Ceiling( BloonKind.Strength( bloon ) );
		if ( spawner.Lives > 0 ) return;
		spawner.Lives = 0;
		spawner.Toggle();
	}

	/// <summary>
	/// Whether upgrades cost cash while the bloons are being sent. Placing towers costs nothing.
	/// </summary>
	[Property, ClientEditable, Group( "Cash" ), Sync( SyncFlags.FromHost )] public bool UpgradesCostCash { get; set; } = true;

	/// <summary>
	/// The cash there is for upgrades: what the game starts with, and what popping bloons and picking up
	/// what farms make has added to it.
	/// </summary>
	[Property, ClientEditable, Group( "Cash" ), Sync( SyncFlags.FromHost )] public int Cash { get; set; } = GameCash;

	/// <summary>
	/// The spawner whose cash upgrades are paid from, if they cost any: one that is sending bloons.
	/// </summary>
	internal static BloonSpawner Charging( Scene scene ) => scene.GetAll<BloonSpawner>().FirstOrDefault( s => s.Running && s.UpgradesCostCash );

	/// <summary>
	/// Adds to the cash, for what was picked up or popped.
	/// </summary>
	internal static void Earn( Scene scene, float cash )
	{
		if ( !Networking.IsHost || cash <= 0 || Charging( scene ) is not { } spawner ) return;
		// A share of it pays back what was lent.
		float pays = MathF.Min( cash * spawner.repaid, spawner.owed );
		spawner.owed -= pays;
		spawner.Cash += (int)MathF.Round( cash - pays );
	}

	// The cash an ability lent that isn't paid back yet, and the share of what is earned that pays it.
	float owed, repaid;

	/// <summary>
	/// An ability gives cash: so much of it is owed, and is paid back by a share of what is earned after.
	/// </summary>
	internal static void Lend( Scene scene, float cash, float owed, float share )
	{
		if ( !Networking.IsHost || Charging( scene ) is not { } spawner ) return;
		spawner.Cash += (int)MathF.Round( cash );
		if ( owed <= 0 ) return;
		spawner.owed += owed;
		spawner.repaid = share;
	}

	/// <summary>
	/// An ability gives lives.
	/// </summary>
	internal static void Spare( Scene scene, float lives )
	{
		if ( Networking.IsHost && scene.GetAll<BloonSpawner>().FirstOrDefault( s => s.Running && s.BloonsCostLives ) is { } spawner ) spawner.Lives += (int)MathF.Round( lives );
	}

	internal static void Popped( Scene scene, int pops ) => Earn( scene, pops * (Charging( scene )?.CashPerPop ?? 0) );

	// The bloons of the round, by when each is sent, and how many of them have been.
	readonly List<(float At, string Bloon)> round = [];
	int sent, turn;
	TimeSince began;
	TimeUntil next;

	bool IPressable.Press( IPressable.Event e )
	{
		if ( Running ) return false;
		Toggle();
		return true;
	}

	IPressable.Tooltip? IPressable.GetTooltip( IPressable.Event e ) => new IPressable.Tooltip(
		Running ? $"Round {Round}{(UpgradesCostCash ? $" · ${Cash}" : "")}{(BloonsCostLives ? $" · {Lives} lives" : "")}" : "Bloon Spawner", Running ? "tune" : "play_circle",
		Running ? "Stop with the select tool's Sending Bloons" : Starts().Any() ? "Send the bloons" : "Needs a track: place a Bloon Start" );

	// How much faster the game's fast forward runs it.
	const float FastForward = 3;

	// What the game's go button does: sends the first round, then speeds the game up or lets it slow again.
	[Rpc.Host]
	internal void AskGo()
	{
		if ( !Running ) Toggle();
		else Speed = Speed > 1 ? 1 : FastForward;
	}

	[Rpc.Host]
	internal void AskNextRound() => AskNext();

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
		Round = Math.Max( FirstRound, 1 ) - 1;
		next = 0;
		asked = false;
		owed = 0;
		Cash = StartingCash;
		Lives = StartingLives;
	}

	/// <summary>
	/// How far through sending its round a spawner that is running is, from nothing to all of it.
	/// </summary>
	internal float Through => !Running || round.Count == 0 ? 0 : sent >= round.Count ? 1 : Math.Clamp( began * Speed / Math.Max( round[^1].At, 1 ), 0, 1 );

	IEnumerable<BloonTrack> Starts() => Scene.GetAll<BloonTrack>().Where( t => t.Starts && t.Points.Count > 1 );

	protected override void OnUpdate()
	{
		GameMenu.Ensure( Scene );
		if ( !Networking.IsHost || !Running ) return;

		if ( sent >= round.Count )
		{
			// The next round waits for the last bloon of this one, unless it was asked for: then it is sent at once.
			if ( !asked && Scene.GetAll<Bloon>().Any( b => b.Track.IsValid() ) )
			{
				next = BetweenRounds;
				return;
			}
			if ( !next && !asked ) return;
			// The first round is sent at once: those after wait to be asked for, if rounds don't follow by themselves.
			if ( !RoundsFollow && !asked && Round >= Math.Max( FirstRound, 1 ) ) return;
			asked = false;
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
		while ( sent < round.Count && round[sent].At <= began * Speed ) Send( round[sent++].Bloon, starts[turn++ % starts.Length] );
	}

	void Send( string id, BloonTrack track )
	{
		var stats = BloonKind.Stats( id );
		if ( BloonKind.Showing( stats ) is not { } kind || GameObject.GetPrefab( kind.Prefab ) is not { } prefab ) return;
		var made = prefab.Clone( new CloneConfig( new Transform( track.Points[0] ), startEnabled: false ) );
		var bloon = made.GetComponent<Bloon>( true );
		bloon.Variant = stats.Id;
		bloon.Track = track;
		// A Phayze's portal on the track sends them out where it is.
		if ( Bloon.Portal( Scene, track ) is { } portal )
		{
			bloon.Distance = portal;
			made.WorldPosition = track.PointAt( portal, out _ );
		}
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
