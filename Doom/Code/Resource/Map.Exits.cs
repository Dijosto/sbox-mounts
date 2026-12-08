using System;

namespace Doom;

partial class MapLoader
{
	private string EndPicturePath()
	{
		var picture = Wads.Info( Map.Name )?.EndPicture ?? (Map.Name switch { "MAP30" => "BOSSBACK", "E1M8" => Wads.Wads[^1].Maps.Get( "E4M1" ) is null ? "HELP2" : "CREDIT", "E2M8" => "VICTORY2", "E3M8" => "PFUB1", "E4M8" => "ENDPIC", _ => null });
		if ( picture is null || Wads.FindPatch( picture ) is null ) return null;
		return Host.Url( GameMount.EndPicturePath( WadName, picture ), "vtex" );
	}

	private string ExitDestination( bool secret )
	{
		var current = Map.Name;
		var info = Wads.Info( current );
		string next = secret ? info?.NextSecret : info?.Next;
		if ( next is null && info?.Finale == true ) return null;
		next ??= DefaultDestination( current, secret );
		if ( next is null || Wads.Wads.Select( wad => wad.Maps.Get( next ) ).FirstOrDefault( map => map is not null )?.Format != Wad.MapFormat.Doom )
			return null;
		return Host.Url( GameMount.MapPath( WadName, next ), "scene" );
	}

	private static string DefaultDestination( string current, bool secret )
	{
		if ( current.Length == 5 && current.StartsWith( "MAP", StringComparison.Ordinal )
			&& int.TryParse( current.AsSpan( 3 ), out var number ) )
		{
			int target = (number, secret) switch
			{
				(15, true) => 31,
				(31, true) => 32,
				(31 or 32, false) => 16,
				(>= 1 and < 30, false) => number + 1,
				_ => 0
			};
			if ( target != 0 ) return $"MAP{target:00}";
		}
		else if ( current is ['E', >= '1' and <= '4', 'M', >= '1' and <= '9'] )
		{
			int target = (current[3], secret) switch
			{
				(_, true) => 9,
				('9', false) => current[1] switch { '1' => 4, '2' => 6, '3' => 7, _ => 3 },
				(< '8', false) => current[3] - '0' + 1,
				_ => 0
			};
			if ( target != 0 ) return $"E{current[1]}M{target}";
		}

		return null;
	}
}
