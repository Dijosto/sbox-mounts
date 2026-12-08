namespace Doom.Sigil;

internal static class MapTitles
{
	internal static string First( string mapName ) => mapName.ToUpperInvariant() switch
	{
		"E5M1" => "Baphomet's Demesne",
		"E5M2" => "Sheol",
		"E5M3" => "Cages of the Damned",
		"E5M4" => "Paths of Wretchedness",
		"E5M5" => "Abaddon's Void",
		"E5M6" => "Unspeakable Persecution",
		"E5M7" => "Nightmare Underworld",
		"E5M8" => "Halls of Perdition",
		"E5M9" => "Realm of Iblis",
		_ => null,
	};

	internal static string Second( string mapName ) => mapName.ToUpperInvariant() switch
	{
		"E6M1" => "Cursed Darkness",
		"E6M2" => "Violent Hatred",
		"E6M3" => "Twilight Desolation",
		"E6M4" => "Fragments of Sanity",
		"E6M5" => "Wrath of Reason",
		"E6M6" => "Vengeance Unleashed",
		"E6M7" => "Descent Into Terror",
		"E6M8" => "Abyss of Despair",
		"E6M9" => "Shattered Homecoming",
		_ => null,
	};
}
