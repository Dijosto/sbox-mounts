using System;

namespace Doom;

partial class GameMount
{
	/// <summary>The titles the intermission screens and automap give each map.</summary>
	internal static string DefaultMapTitle( string campaign, string mapName ) => campaign switch
	{
		"doom" => mapName.ToUpperInvariant() switch
		{
			// Knee-Deep in the Dead
			"E1M1" => "Hangar",
			"E1M2" => "Nuclear Plant",
			"E1M3" => "Toxin Refinery",
			"E1M4" => "Command Control",
			"E1M5" => "Phobos Lab",
			"E1M6" => "Central Processing",
			"E1M7" => "Computer Station",
			"E1M8" => "Phobos Anomaly",
			"E1M9" => "Military Base",

			// The Shores of Hell
			"E2M1" => "Deimos Anomaly",
			"E2M2" => "Containment Area",
			"E2M3" => "Refinery",
			"E2M4" => "Deimos Lab",
			"E2M5" => "Command Center",
			"E2M6" => "Halls of the Damned",
			"E2M7" => "Spawning Vats",
			"E2M8" => "Tower of Babel",
			"E2M9" => "Fortress of Mystery",

			// Inferno
			"E3M1" => "Hell Keep",
			"E3M2" => "Slough of Despair",
			"E3M3" => "Pandemonium",
			"E3M4" => "House of Pain",
			"E3M5" => "Unholy Cathedral",
			"E3M6" => "Mt. Erebus",
			"E3M7" => "Limbo",
			"E3M8" => "Dis",
			"E3M9" => "Warrens",

			// Thy Flesh Consumed
			"E4M1" => "Hell Beneath",
			"E4M2" => "Perfect Hatred",
			"E4M3" => "Sever the Wicked",
			"E4M4" => "Unruly Evil",
			"E4M5" => "They Will Repent",
			"E4M6" => "Against Thee Wickedly",
			"E4M7" => "And Hell Followed",
			"E4M8" => "Unto the Cruel",
			"E4M9" => "Fear",

			_ => null,
		},

		"sigil" => Sigil.MapTitles.First( mapName ),
		"sigil2" => Sigil.MapTitles.Second( mapName ),

		"doom2" => MapNumber( mapName ) switch
		{
			1 => "Entryway",
			2 => "Underhalls",
			3 => "The Gantlet",
			4 => "The Focus",
			5 => "The Waste Tunnels",
			6 => "The Crusher",
			7 => "Dead Simple",
			8 => "Tricks and Traps",
			9 => "The Pit",
			10 => "Refueling Base",
			11 => "'O' of Destruction!",
			12 => "The Factory",
			13 => "Downtown",
			14 => "The Inmost Dens",
			15 => "Industrial Zone",
			16 => "Suburbs",
			17 => "Tenements",
			18 => "The Courtyard",
			19 => "The Citadel",
			20 => "Gotcha!",
			21 => "Nirvana",
			22 => "The Catacombs",
			23 => "Barrels o' Fun",
			24 => "The Chasm",
			25 => "Bloodfalls",
			26 => "The Abandoned Mines",
			27 => "Monster Condo",
			28 => "The Spirit World",
			29 => "The Living End",
			30 => "Icon of Sin",
			31 => "Wolfenstein",
			32 => "Grosse",
			_ => null,
		},

		"tnt" => FinalDoom.MapTitles.Tnt( MapNumber( mapName ) ),
		"plutonia" => FinalDoom.MapTitles.Plutonia( MapNumber( mapName ) ),
		"nerve" => NoRestForTheLiving.MapTitles.Title( MapNumber( mapName ) ),

		_ => null,
	};

	/// <summary>The number of a MAPxx map, or 0 for any other name.</summary>
	private static int MapNumber( string mapName )
		=> mapName.StartsWith( "MAP", StringComparison.OrdinalIgnoreCase ) && int.TryParse( mapName[3..], out int number ) ? number : 0;
}
