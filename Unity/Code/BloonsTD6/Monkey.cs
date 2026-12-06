using Sandbox;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Unity.BloonsTD6;

/// <summary>
/// A monkey. It is upgraded down three paths, as far along each as the game lets the three go together:
/// far down one, a little down one other.
/// </summary>
[Title( "Monkey" ), Category( "Bloons TD 6" ), Icon( "pets" )]
public sealed class Monkey : Tower
{
	const int Paths = 3, Furthest = 5;

	[Property, ClientEditable, Group( "Upgrades" ), Range( 0, Furthest ), Step( 1 )]
	public int TopPath
	{
		get => Tier( 0 );
		set => Upgrade( 0, value );
	}

	[Property, ClientEditable, Group( "Upgrades" ), Range( 0, Furthest ), Step( 1 )]
	public int MiddlePath
	{
		get => Tier( 1 );
		set => Upgrade( 1, value );
	}

	[Property, ClientEditable, Group( "Upgrades" ), Range( 0, Furthest ), Step( 1 )]
	public int BottomPath
	{
		get => Tier( 2 );
		set => Upgrade( 2, value );
	}

	/// <summary>
	/// Whether this is the paragon of its kind, which only some kinds have: what the game makes of three of
	/// a kind, one far down each path.
	/// </summary>
	[Property, ClientEditable, Group( "Upgrades" )]
	public bool Paragon
	{
		get => Definition is { } kind && TowerId == kind.Id + GameModel.ParagonOf;
		set
		{
			if ( !Networking.IsHost || Definition is not { } kind || value == Paragon ) return;
			if ( !value ) Variant = null;
			else if ( BloonsTD6Mount.Game.Towers.ContainsKey( kind.Id + GameModel.ParagonOf ) && Pay( PriceOf( kind.Id + GameModel.ParagonOf ) ) ) Variant = kind.Id + GameModel.ParagonOf;
		}
	}

	// What the upgrade that makes a tower costs.
	static int PriceOf( string tower ) => BloonsTD6Mount.Game.Upgrades.TryGetValue( tower, out var upgrade ) && BloonsTD6Mount.Game.Prices.TryGetValue( upgrade, out int price ) ? price : 0;

	// What the steps of a path cost, from one to a further one.
	int Price( int path, int from, int to )
	{
		if ( Definition is not { } kind ) return 0;
		int price = 0;
		Span<char> steps = ['0', '0', '0'];
		for ( int step = from + 1; step <= to; step++ )
		{
			steps[path] = (char)('0' + step);
			price += (int)MathF.Round( PriceOf( $"{kind.Id}-{steps}" ) * (1 - Cheaper( kind.Id, step )) );
		}
		return price;
	}

	// The share of a step's price that towers that make upgrades cheaper take off it.
	float Cheaper( string family, int step )
	{
		float share = 0;
		var had = new HashSet<string>();
		foreach ( var other in Scene.GetAll<Tower>() )
		{
			if ( other.Stats is not { Discounts.Length: > 0 } gives ) continue;
			float apart = other.WorldPosition.WithZ( 0 ).Distance( WorldPosition.WithZ( 0 ) );
			foreach ( var discount in gives.Discounts )
			{
				if ( other == this && !discount.Own ) continue;
				if ( !discount.Everywhere && apart > gives.Range * BloonsTD6Mount.Scale ) continue;
				if ( step > discount.Furthest || (discount.Only is { Length: > 0 } only && !only.Contains( family )) || !had.Add( discount.Id ) ) continue;
				share += discount.Share;
			}
		}
		return Math.Clamp( share, 0, 1 );
	}

	// Takes what an upgrade costs from the cash, if upgrades cost any: they do while a spawner that says so
	// is sending bloons. Without the cash for it there is no upgrade.
	bool Pay( int price )
	{
		if ( price <= 0 || BloonSpawner.Charging( Scene ) is not { } spawner ) return true;
		if ( spawner.Cash < price ) return false;
		spawner.Cash -= price;
		return true;
	}

	/// <summary>
	/// The cash there is and what the next step of each path costs, while upgrades cost cash.
	/// </summary>
	[Property, ClientEditable, ReadOnly, Group( "Upgrades" ), Title( "Cash" )]
	public string Costs
	{
		get
		{
			if ( BloonSpawner.Charging( Scene ) is not { } spawner ) return "Upgrades are free";
			string Next( int path ) => Tier( path ) >= Furthest ? "-" : $"${Price( path, Tier( path ), Tier( path ) + 1 )}";
			return $"${spawner.Cash} · next: top {Next( 0 )}, middle {Next( 1 )}, bottom {Next( 2 )}";
		}
	}

	/// <summary>
	/// What the game calls the upgrades this has, a path to a line.
	/// </summary>
	[Property, ClientEditable, ReadOnly, Group( "Upgrades" ), Title( "Has" )]
	public string Upgrades
	{
		get
		{
			if ( Definition is not { } kind ) return "";
			var names = new System.Collections.Generic.List<string>();
			for ( int path = 0; path < Paths; path++ )
			{
				if ( Tier( path ) > 0 ) names.Add( kind.UpgradeName( path, Tier( path ) ) );
			}
			return string.Join( ", ", names );
		}
		set { }
	}

	// A monkey that has upgrades is named for how far down each path it is: DartMonkey-203.
	int Tier( int path ) => Definition is { } kind && TowerId is { } id && id.Length == kind.Id.Length + 1 + Paths ? id[kind.Id.Length + 1 + path] - '0' : 0;

	/// <summary>
	/// Takes a path to a step. The game has only some of the ways the three can go together, so the other
	/// two give way, the further along first, until the game has the monkey asked for.
	/// </summary>
	void Upgrade( int path, int tier )
	{
		if ( !Networking.IsHost || Definition is not { } kind ) return;
		Span<int> tiers = [Tier( 0 ), Tier( 1 ), Tier( 2 )];
		tier = Math.Clamp( tier, 0, Furthest );
		if ( !Pay( Price( path, tiers[path], tier ) ) ) return;
		tiers[path] = tier;
		while ( true )
		{
			string id = tiers[0] + tiers[1] + tiers[2] == 0 ? kind.Id : $"{kind.Id}-{tiers[0]}{tiers[1]}{tiers[2]}";
			if ( BloonsTD6Mount.Game.Towers.ContainsKey( id ) )
			{
				Variant = id == kind.Id ? null : id;
				return;
			}
			int other = -1;
			for ( int i = 0; i < Paths; i++ )
			{
				if ( i != path && tiers[i] > 0 && (other < 0 || tiers[i] > tiers[other]) ) other = i;
			}
			if ( other < 0 ) return;
			tiers[other]--;
		}
	}
}

/// <summary>
/// A hero. It has levels where a monkey has paths.
/// </summary>
[Title( "Hero" ), Category( "Bloons TD 6" ), Icon( "military_tech" )]
public sealed class Hero : Tower
{
	const int Highest = 20;

	[Property, ClientEditable, Range( 1, Highest ), Step( 1 )]
	public int Level
	{
		// A hero past its first level is named for it: Quincy 7.
		get => Definition is { } kind && TowerId is { } id && id.Length > kind.Id.Length && int.TryParse( id.AsSpan( kind.Id.Length + 1 ), out int level ) ? level : 1;
		set
		{
			if ( !Networking.IsHost || Definition is not { } kind ) return;
			for ( int level = Math.Clamp( value, 1, Highest ); level >= 1; level-- )
			{
				string id = level == 1 ? kind.Id : $"{kind.Id} {level}";
				if ( !BloonsTD6Mount.Game.Towers.ContainsKey( id ) ) continue;
				Variant = level == 1 ? null : id;
				return;
			}
		}
	}
}
