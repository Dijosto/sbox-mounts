using static Doom.ThingTypeFlags;

namespace Doom.LegacyOfRust;

internal static class Actors
{
	private static ThingType Tyrant( int id, string name ) => new( id, name, ThingCategory.Monster, "CYB2", "ABCDEFG", 10, 40, 110, Solid, Health: 1000, Death: new( "CYB2", "HIJKLMNOPPPP", 10 ) );

	internal static readonly ThingType[] All =
	[
		new( 3009, "mindweaver", ThingCategory.Monster, "CSPI", "ABCDEFGHI", 10, 64, 64, Solid, Health: 500, Death: new( "CSPI", ThingTypes.SpiderDeath, 1 ) ),
		new( 3007, "ghoul", ThingCategory.Monster, "GHUL", "ABCDEFGIK", 10, 16, 40, Solid, Health: 50, Death: new( "GHUL", "LMNOPQRS", 5 ) ),
		new( 3008, "banshee", ThingCategory.Monster, "BSHE", "ABCD", 10, 20, 56, Solid | Bright, Health: 100, Death: new( "BSHE", "DDEEEFFFFGGGHH", 2 ) ),
		new( 3010, "shocktrooper", ThingCategory.Monster, "PPOS", "ABCDEFG", 10, 20, 56, Solid, Health: 100, Death: new( "PPOS", "HIJKLM", 5 ) ),
		new( 3011, "vassago", ThingCategory.Monster, "VASS", "ABCDEFGHI", 10, 24, 64, Solid, Health: 1000, Death: new( "VASS", "JJJJJJJJKKKKKKKKLLLLLLLMMMMMMNNNNNNOOOOOOPPPPPPPQ", 1 ) ),
		Tyrant( 3012, "tyrant" ), Tyrant( 3013, "tyrant_boss_1" ), Tyrant( 3014, "tyrant_boss_2" ),
		BreakableLamp.Type,
	];

	internal static int SpawnMenuId( int id ) => id is 3013 or 3014 ? 3012 : id;

	internal static bool Supports( int id ) => id is >= 3007 and <= 3014;
	internal static bool Flies( int id ) => id is 3007 or 3008;

	internal static Monster Create( GameObject go, int id ) => id switch
	{
		3012 or 3013 or 3014 => go.AddComponent<Tyrant>(),
		3009 => go.AddComponent<Mindweaver>(),
		3007 => go.AddComponent<Ghoul>(),
		3008 => go.AddComponent<Banshee>(),
		3010 => go.AddComponent<Shocktrooper>(),
		3011 => go.AddComponent<Vassago>(),
		_ => null
	};

	internal static float? WalkSpeed( int id ) => id switch
	{
		3008 => 8 / 2f,
		3010 => 10 / 2f,
		3007 or 3009 => 12 / 3f,
		3012 or 3013 or 3014 => 16 / 3f,
		3011 => 8 / 3f,
		_ => null
	};

	internal static (string Frames, int Tics) RaiseSequence( int id ) => id switch
	{
		3011 => ("PONMLKJ", 8),
		3010 => ("MLKJIH", 5),
		3009 => ("PONMLKJ", 5),
		_ => default
	};
}
