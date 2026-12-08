using System;
using System.Text;

namespace Doom.Wad;

internal sealed class MapInfo
{
	public string Title, Next, NextSecret, Sky, Music, EndPicture;
	public bool Finale;
	public string Ending, InterText, InterTextSecret, InterBackdrop, InterMusic;
	public List<(string Actor, int Special, int Tag)> BossActions;

	internal static Dictionary<string, MapInfo> Read( IReadOnlyList<WadFile> layers )
	{
		var maps = new Dictionary<string, MapInfo>( StringComparer.OrdinalIgnoreCase );
		foreach ( var wad in layers.Reverse() )
		{
			if ( wad.FindLump( "UMAPINFO" ) is not { } lump ) continue;
			var tokens = new Tokens( Encoding.UTF8.GetString( lump.ReadAllBytes() ) );
			while ( tokens.Next() is { } token )
			{
				if ( !token.Equals( "map", StringComparison.OrdinalIgnoreCase ) || tokens.Next() is not { } name || tokens.Next() != "{" ) continue;
				if ( !maps.TryGetValue( name, out var info ) ) maps[name] = info = new();
				while ( tokens.Next() is { } key && key != "}" )
				{
					if ( tokens.Next() != "=" || tokens.Next() is not { } value ) break;
					switch ( key.ToLowerInvariant() )
					{
						case "bossaction":
							info.BossActions ??= [];
							if ( value.Equals( "clear", StringComparison.OrdinalIgnoreCase ) ) info.BossActions.Clear();
							else if ( tokens.TryComma() && int.TryParse( tokens.Next(), out int special )
								&& tokens.TryComma() && int.TryParse( tokens.Next(), out int tag ) )
								info.BossActions.Add( (value, special, tag) );
							break;
						case "skytexture": info.Sky = value.ToUpperInvariant(); break;
						case "music": info.Music = value.ToUpperInvariant(); break;
						case "levelname": info.Title = value; break;
						case "next": info.Next = value.ToUpperInvariant(); break;
						case "nextsecret": info.NextSecret = value.ToUpperInvariant(); break;
						case "endgame" or "endcast" or "endbunny":
							info.Finale = value.Equals( "true", StringComparison.OrdinalIgnoreCase );
							info.Ending = info.Finale ? key.ToLowerInvariant() : null;
							info.EndPicture = null;
							break;
						case "intertext" or "intertextsecret":
							{
								var lines = new StringBuilder( value );
								while ( tokens.TryComma() ) lines.Append( '\n' ).Append( tokens.Next() );
								var story = value.Equals( "clear", StringComparison.OrdinalIgnoreCase ) ? "" : lines.ToString();
								if ( key.Equals( "intertext", StringComparison.OrdinalIgnoreCase ) ) info.InterText = story;
								else info.InterTextSecret = story;
							}
							break;
						case "interbackdrop": info.InterBackdrop = value.ToUpperInvariant(); break;
						case "intermusic": info.InterMusic = value.ToUpperInvariant(); break;
						case "endpic":
							info.EndPicture = value.Equals( "clear", StringComparison.OrdinalIgnoreCase ) ? null : value.ToUpperInvariant();
							info.Finale = info.EndPicture is not null;
							info.Ending = null;
							break;
					}
					while ( tokens.TryComma() ) tokens.Next();
				}
			}
		}
		return maps;
	}

	private ref struct Tokens( string text )
	{
		private int index;

		private void Skip()
		{
			while ( index < text.Length )
			{
				if ( char.IsWhiteSpace( text[index] ) ) { index++; continue; }
				if ( text.AsSpan( index ).StartsWith( "//" ) )
				{
					while ( index < text.Length && text[index] is not ('\r' or '\n') ) index++;
					continue;
				}
				if ( text.AsSpan( index ).StartsWith( "/*" ) )
				{
					int end = text.IndexOf( "*/", index + 2, StringComparison.Ordinal );
					index = end < 0 ? text.Length : end + 2;
					continue;
				}
				break;
			}
		}

		public bool TryComma()
		{
			Skip();
			if ( index >= text.Length || text[index] != ',' ) return false;
			index++;
			return true;
		}

		public string Next()
		{
			Skip();
			if ( index >= text.Length ) return null;
			int start = index;
			char first = text[index++];
			if ( first == '"' )
			{
				while ( index < text.Length && text[index] != '"' )
				{
					if ( text[index] == '\\' && index + 1 < text.Length ) index++;
					index++;
				}
				var value = text[(start + 1)..index];
				if ( index < text.Length ) index++;
				return value.Replace( "\\\"", "\"" );
			}
			if ( first is '{' or '}' or '=' or ',' ) return first.ToString();
			while ( index < text.Length && !char.IsWhiteSpace( text[index] ) && text[index] is not ('{' or '}' or '=' or ',' or '"' or '/') ) index++;
			return text[start..index];
		}
	}
}
