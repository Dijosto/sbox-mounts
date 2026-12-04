using System;
using System.Text.RegularExpressions;
using Doom.Wad;

namespace Doom;

/// <summary>Where a map's exits lead (G_DoCompleted, G_SecretExitLevel).</summary>
partial class GameMount
{
	/// <summary>
	/// The scene an exit from <paramref name="scene"/> leads to, or null when the scene isn't one of
	/// this mount's maps, at the end of an episode, or when no mounted WAD has the next map.
	/// </summary>
	public static string ExitScene( Scene scene, bool secret )
	{
		var path = scene?.Source?.ResourcePath;
		if ( !Sandbox.Mounting.MountUtility.TryParse( path, out var ident ) ) return null;
		if ( Sandbox.Mounting.Directory.Get( ident ) is not GameMount mount ) return null;

		var match = Regex.Match( path, @"^mount://[^/]+/([^/]+)/maps/([^/.]+)\.scene$", RegexOptions.IgnoreCase );
		if ( !match.Success || mount.GetWads( match.Groups[1].Value ) is not { } wads ) return null;

		if ( mount.NextMap( wads, match.Groups[2].Value.ToUpperInvariant(), secret ) is not { } next ) return null;

		var owner = wads.Wads.FirstOrDefault( w => w.Maps.Contains( next ) );
		return owner is null ? null : mount.Url( MapPath( owner.Name, next ), "scene" );
	}

	private string NextMap( WadStack wads, string map, bool secret )
	{
		bool Has( string name ) => wads.Wads.Any( w => w.Maps.Contains( name ) );

		var episode = Regex.Match( map, @"^E(\d)M(\d)$" );
		if ( episode.Success )
		{
			int e = int.Parse( episode.Groups[1].Value ), m = int.Parse( episode.Groups[2].Value );

			if ( secret && m != 9 && Has( $"E{e}M9" ) ) return $"E{e}M9";
			if ( m == 9 ) return $"E{e}M{SecretSource( wads, e ) + 1}";
			return m >= 8 ? null : $"E{e}M{m + 1}";
		}

		var numbered = Regex.Match( map, @"^MAP(\d\d)$" );
		if ( !numbered.Success ) return null;

		int n = int.Parse( numbered.Groups[1].Value );
		static string Name( int n ) => $"MAP{n:00}";

		// No Rest for the Living: MAP04's secret exit leads to MAP09, which returns to MAP05; MAP08 ends it.
		if ( wads.Primary.Name.Equals( "nerve", StringComparison.OrdinalIgnoreCase ) )
		{
			if ( secret && n == 4 ) return Name( 9 );
			return n switch { 9 => Name( 5 ), >= 8 => null, _ => Name( n + 1 ) };
		}

		int secretMap = !secret ? 0 : n switch { 15 => 31, 31 => 32, _ => 0 };
		if ( secretMap != 0 && Has( Name( secretMap ) ) ) return Name( secretMap );

		return n switch { 31 or 32 => Name( 16 ), >= 30 => null, _ => Name( n + 1 ) };
	}

	/// <summary>The episode's map with a secret exit line, which ExM9 returns after; vanilla's if none is found.</summary>
	private int SecretSource( WadStack wads, int episode )
	{
		for ( int m = 1; m <= 8; m++ )
		{
			var data = wads.Wads.Select( w => w.Maps.Get( $"E{episode}M{m}" ) ).FirstOrDefault( d => d is not null );
			if ( data is not null && data.Linedefs.Any( l => LineSpecialTable.TryGetValue( l.Special, out var s ) && s.Action == SectorAction.SecretExit ) )
				return m;
		}

		return episode switch { 1 => 3, 2 => 5, 3 => 6, 4 => 2, _ => 8 };
	}
}
