namespace Doom.NoRestForTheLiving;

internal static class MapTitles
{
	internal static string Title( int number ) => number switch
	{
		1 => "The Earth Base",
		2 => "The Pain Labs",
		3 => "Canyon of the Dead",
		4 => "Hell Mountain",
		5 => "Vivisection",
		6 => "Inferno of Blood",
		7 => "Baron's Banquet",
		8 => "Tomb of Malevolence",
		9 => "March of the Demons",
		_ => null,
	};
}
