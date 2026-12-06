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
			if ( !game.Towers.TryGetValue( family.Id, out var tower ) || BloonsTD6Mount.ModelOf( BloonsTD6Mount.BodyOf( tower ) ) is null ) continue;
			// The game upgrades some things it calls towers that aren't: a crate of bananas, a beacon. A monkey has
			// five steps to a path, and a hero is one whether it attacks itself, sends something out to, or neither.
			if ( !family.Hero && !game.Towers.ContainsKey( $"{family.Id}-500" ) && !game.Towers.Values.Any( t => (t.Attacks.Length > 0 || t.Helpers.Length > 0) && GameModel.FamilyOf( t.Id ) == family.Id ) ) continue;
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
	/// What the game calls the upgrade that takes a monkey to a step of a path. It is named for the monkey
	/// that has only that upgrade and those before it on its path.
	/// </summary>
	public string UpgradeName( int path, int tier )
	{
		Span<char> tiers = ['0', '0', '0'];
		tiers[path] = (char)('0' + tier);
		return BloonsTD6Mount.Game.Upgrades.GetValueOrDefault( $"{Id}-{tiers}" ) ?? $"{tier}";
	}
}
