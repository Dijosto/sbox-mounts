using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace Unity.BloonsTD6;

/// <summary>
/// One of the game's towers that can be upgraded: a monkey, or a hero. What it is at each step, how it
/// attacks and what it looks like are all read from the game.
/// </summary>
internal sealed record MonkeyKind( string Name, string Title, string Id, bool Hero )
{
	public string Prefab => BloonsTD6Mount.EntityPath( "npcs", Name );

	/// <summary>
	/// The paths a monkey is upgraded along, top to bottom. A hero has one, its levels.
	/// </summary>
	public int Paths => Hero ? 1 : 3;

	public static List<MonkeyKind> All { get; } = [];
	static readonly Dictionary<string, MonkeyKind> byName = new( StringComparer.OrdinalIgnoreCase );

	public static MonkeyKind Find( string name ) => name is null ? null : byName.GetValueOrDefault( name );

	/// <summary>
	/// Lists the towers the game's model holds whose model is among the game's assets.
	/// </summary>
	public static void List( GameModel game )
	{
		All.Clear();
		byName.Clear();
		foreach ( var family in game.Families )
		{
			if ( !game.Towers.TryGetValue( family.Id, out var tower ) || BloonsTD6Mount.ModelOf( tower.Display ) is null ) continue;
			// The game upgrades some things it calls towers that aren't: a crate of bananas, a beacon. A monkey has
			// five steps to a path, and a hero attacks at some level, if not its first.
			if ( !game.Towers.ContainsKey( $"{family.Id}-500" ) && !game.Towers.Values.Any( t => t.Attacks.Length > 0 && GameModel.FamilyOf( t.Id ) == family.Id ) ) continue;
			var kind = new MonkeyKind( Words( family.Id, '_' ).ToLowerInvariant(), Words( family.Id, ' ' ), family.Id, family.Hero );
			All.Add( kind );
			byName[kind.Name] = kind;
		}
	}

	// DartMonkey is Dart Monkey.
	static string Words( string id, char between )
	{
		var words = new StringBuilder();
		for ( int i = 0; i < id.Length; i++ )
		{
			if ( i > 0 && char.IsUpper( id[i] ) && char.IsLower( id[i - 1] ) ) words.Append( between );
			words.Append( id[i] );
		}
		return words.ToString();
	}

	/// <summary>
	/// The tower one step further along a path than a tower is, or null if the game has none: a monkey can
	/// go far down one path only, and down two at all.
	/// </summary>
	public string Upgraded( string from, int path )
	{
		var towers = BloonsTD6Mount.Game.Towers;
		string next;
		if ( Hero )
		{
			int level = from.Length > Id.Length && int.TryParse( from.AsSpan( Id.Length + 1 ), out int at ) ? at : 1;
			next = $"{Id} {level + 1}";
		}
		else
		{
			Span<char> tiers = ['0', '0', '0'];
			if ( from.Length == Id.Length + 4 ) from.AsSpan( Id.Length + 1 ).CopyTo( tiers );
			tiers[path]++;
			next = $"{Id}-{tiers}";
		}
		return towers.ContainsKey( next ) ? next : null;
	}

	/// <summary>
	/// What the game calls the upgrade that takes a tower to another along a path.
	/// </summary>
	public string UpgradeName( string to, int path )
	{
		if ( Hero ) return $"Level {to[(Id.Length + 1)..]}";
		// The upgrade is named for the tower that has only it and those before it on its path.
		Span<char> tiers = ['0', '0', '0'];
		tiers[path] = to[Id.Length + 1 + path];
		return BloonsTD6Mount.Game.Upgrades.GetValueOrDefault( $"{Id}-{tiers}" ) ?? BloonsTD6Mount.Game.Upgrades.GetValueOrDefault( to ) ?? "Upgrade";
	}
}
