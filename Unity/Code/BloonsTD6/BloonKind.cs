using System;
using System.Collections.Generic;

namespace Unity.BloonsTD6;

/// <summary>
/// One of the game's bloons that can be placed: its model, and the bloon it is in the game's own model.
/// What a bloon does is read from the game. <see cref="Stock"/> is what the game said when this was
/// written, for a game whose model can't be read.
/// </summary>
internal sealed record BloonKind( string Name, string Title, string Model, GameModel.Bloon Stock )
{
	/// <summary>
	/// The name the game knows the bloon by. Its camo, regrow and fortified kinds are shown as it is.
	/// </summary>
	public string Id => Stock.BaseId;

	public string Prefab => BloonsTD6Mount.EntityPath( "npcs", Name );

	const string Sprites = "Assets/Bloons/Graphics/Prefabs", Blimps = "Assets/Bloons/Graphics/PrefabsMoabs3D";
	const int Lead = GameModel.Lead, Black = GameModel.Black, White = GameModel.White, Purple = GameModel.Purple;

	static GameModel.Bloon Bloon( string id, float speed, float health, int immune, params string[] children ) => new( id, id, speed, health, immune, [id], children );
	static GameModel.Bloon Blimp( string id, float speed, float health, int immune, params string[] children ) => new( id, id, speed, health, immune, [id, BlimpTag], children );

	/// <summary>
	/// The tags the game gives the MOAB class, and a bloon monkeys can't see without help.
	/// </summary>
	public const string BlimpTag = "Moabs", CamoTag = "Camo", ShellTag = "Ceramic";

	public static readonly BloonKind[] All =
	[
		new( "red_bloon", "Red Bloon", $"{Sprites}/Red", Bloon( "Red", 25, 1, 0 ) ),
		new( "blue_bloon", "Blue Bloon", $"{Sprites}/Blue", Bloon( "Blue", 35, 1, 0, "Red" ) ),
		new( "green_bloon", "Green Bloon", $"{Sprites}/Green", Bloon( "Green", 45, 1, 0, "Blue" ) ),
		new( "yellow_bloon", "Yellow Bloon", $"{Sprites}/Yellow", Bloon( "Yellow", 80, 1, 0, "Green" ) ),
		new( "pink_bloon", "Pink Bloon", $"{Sprites}/Pink", Bloon( "Pink", 87.5f, 1, 0, "Yellow" ) ),
		new( "black_bloon", "Black Bloon", $"{Sprites}/Black", Bloon( "Black", 45, 1, Black, "Pink", "Pink" ) ),
		new( "white_bloon", "White Bloon", $"{Sprites}/White", Bloon( "White", 50, 1, White, "Pink", "Pink" ) ),
		new( "purple_bloon", "Purple Bloon", $"{Sprites}/Purple", Bloon( "Purple", 75, 1, Purple, "Pink", "Pink" ) ),
		new( "lead_bloon", "Lead Bloon", $"{Sprites}/Lead", Bloon( "Lead", 25, 1, Lead, "Black", "Black" ) ),
		new( "zebra_bloon", "Zebra Bloon", $"{Sprites}/Zebra", Bloon( "Zebra", 45, 1, Black | White, "Black", "White" ) ),
		new( "rainbow_bloon", "Rainbow Bloon", $"{Sprites}/Rainbow", Bloon( "Rainbow", 55, 1, 0, "Zebra", "Zebra" ) ),
		new( "ceramic_bloon", "Ceramic Bloon", $"{Sprites}/Ceramic", Bloon( "Ceramic", 62.5f, 10, 0, "Rainbow", "Rainbow" ) ),
		new( "moab", "MOAB", $"{Blimps}/Moab3D", Blimp( "Moab", 25, 200, 0, "Ceramic", "Ceramic", "Ceramic", "Ceramic" ) ),
		new( "bfb", "BFB", $"{Blimps}/Bfb3D", Blimp( "Bfb", 6.25f, 700, 0, "Moab", "Moab", "Moab", "Moab" ) ),
		new( "zomg", "ZOMG", $"{Blimps}/Zomg3D", Blimp( "Zomg", 4.5f, 4000, 0, "Bfb", "Bfb", "Bfb", "Bfb" ) ),
		// The game only ever sends the camo kind of this one.
		new( "ddt", "DDT", $"{Blimps}/Ddt3D", Blimp( "Ddt", 66, 400, Lead | Black, "Ceramic", "Ceramic", "Ceramic", "Ceramic" ) with { Tags = ["Ddt", BlimpTag, CamoTag] } ) { Sent = "DdtCamo" },
		new( "bad", "BAD", $"{Blimps}/Bad3D", Blimp( "Bad", 4.5f, 20000, 0, "Zomg", "Zomg", "Ddt", "Ddt", "Ddt" ) ),

		// The bosses, each at the first of its five tiers: the inspector picks the tier and whether it is the elite.
		MakeBoss( "bloonarius", "Bloonarius", "Bloonarius", 1.25f, 20000 ),
		MakeBoss( "lych", "Lych", "Lych", 2, 14000 ),
		MakeBoss( "vortex", "Vortex", "Vortex", 3.6f, 20000 ),
		MakeBoss( "dreadbloon", "Dreadbloon", "Dreadbloon", 1.25f, 7500 ),
		MakeBoss( "phayze", "Phayze", "Phayze", 0.8f, 9500 ),
		MakeBoss( "blastapopoulos", "Blastapopoulos", "Blastapopoulos", 1, 17500 ),
		MakeBoss( "diamondback", "Diamondback", "Diamondback", 2, 20000 ),

		// What the bosses let loose.
		new( "lych_soul", "Lych Soul", $"{Bosses}/Lych/Prefabs/LychMini", new( "MiniLych1", "MiniLych", 17, 750, 0, ["Moabs", GameModel.BossTag, "Miniboss"], [] ) ) { Sent = "MiniLych1" },
		new( "lych_tombstone", "Lych Tombstone", $"{Bosses}/Lych/Prefabs/TombstoneSpawnMMM",
			new( Tombstone, Tombstone, 1, 1120, 0, ["Moabs", GameModel.BossTag], ["UndeadMoab", "UndeadMoab", "UndeadMoab"] ) ),
		new( "dread_rock_bloon", "Dread Rock Bloon", $"{Sprites}/DreadRockBloonStandard", new( "DreadRockBloonStandard1", "DreadRockBloon", 18, 250, 0, ["DreadRockBloon", "Moabs", GameModel.BossTag], [] ) ) { Sent = "DreadRockBloonStandard1" },
		new( "diamond_bloon", "Diamond Bloon", $"{Sprites}/DiamondBloon", new( "DiamondbackDiamondBloon1", "DiamondBloon", 20, 20, 0, [GameModel.BossTag], ["CeramicFortified"] ) ) { Sent = "DiamondbackDiamondBloon1" },
	];

	const string Bosses = "Assets/BossBloons";

	/// <summary>
	/// The name the mount gives the tombstone a Lych raises, which the game draws but doesn't list as a bloon.
	/// </summary>
	public const string Tombstone = "LychTombstone";

	static BloonKind MakeBoss( string name, string title, string folder, float speed, float health ) =>
		new( name, title, $"{Bosses}/{folder}/Prefabs/{folder}{(folder == "Diamondback" ? "StandardHead" : "Standard")}Lvl1",
			new( folder + "1", folder, speed, health, 0, ["Moabs", GameModel.BossTag, "Bad"], [] ) ) { Sent = folder + "1", Boss = folder };

	/// <summary>
	/// For a boss, the folder of its models, which is its name in the game.
	/// </summary>
	public string Boss { get; init; }

	/// <summary>
	/// The kind of the bloon that the game sends, where that isn't the plain one.
	/// </summary>
	public string Sent { get; init; }

	static readonly Dictionary<string, BloonKind> byName = new( StringComparer.OrdinalIgnoreCase );
	static readonly Dictionary<string, BloonKind> byId = new( StringComparer.OrdinalIgnoreCase );

	public static BloonKind Find( string name )
	{
		if ( byName.Count == 0 )
		{
			foreach ( var kind in All ) byName[kind.Name] = kind;
		}
		return name is null ? null : byName.GetValueOrDefault( name );
	}

	/// <summary>
	/// The bloon placed to show one of the game's, or null if it is one the mount has no model for.
	/// </summary>
	public static BloonKind Showing( GameModel.Bloon bloon )
	{
		if ( byId.Count == 0 )
		{
			foreach ( var kind in All ) byId[kind.Id] = kind;
		}
		if ( bloon is null ) return null;
		if ( byId.GetValueOrDefault( bloon.BaseId ) is { } exact ) return exact;
		// A boss's minion is named for its tier, as a rock of the Dreadbloon's.
		foreach ( var one in All )
		{
			if ( one.Boss is null && one.Stock.Has( GameModel.BossTag ) && bloon.BaseId.StartsWith( one.Id, StringComparison.OrdinalIgnoreCase ) ) return one;
		}
		// One of the Lych's undead blimps is drawn as the blimp it was.
		return bloon.BaseId.StartsWith( "Undead", StringComparison.Ordinal ) && bloon.Tags.Length > 0 ? byId.GetValueOrDefault( bloon.Tags[0] ) : null;
	}

	/// <summary>
	/// What the game says of a bloon, by the name the game knows it by.
	/// </summary>
	static readonly Dictionary<string, float> strengths = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>
	/// How strong a bloon is: the damage it takes to pop it and all that comes out of it.
	/// </summary>
	public static float Strength( GameModel.Bloon bloon, int depth = 0 )
	{
		if ( bloon is null || depth > 16 ) return 0;
		if ( strengths.TryGetValue( bloon.Id, out float known ) ) return known;
		float strength = bloon.Health;
		foreach ( var child in bloon.Children ) strength += Strength( Stats( child ), depth + 1 );
		if ( depth == 0 ) strengths[bloon.Id] = strength;
		return strength;
	}

	public static GameModel.Bloon Stats( string id )
	{
		if ( id is null ) return null;
		if ( BloonsTD6Mount.Game.Bloons.TryGetValue( id, out var bloon ) ) return bloon;
		foreach ( var kind in All )
		{
			if ( string.Equals( kind.Id, id, StringComparison.OrdinalIgnoreCase ) || string.Equals( kind.Sent, id, StringComparison.OrdinalIgnoreCase ) ) return kind.Stock;
		}
		return null;
	}

	/// <summary>
	/// What the game says of the bloon a kind is placed as.
	/// </summary>
	public GameModel.Bloon Placed => Stats( Sent ?? Id );
}
