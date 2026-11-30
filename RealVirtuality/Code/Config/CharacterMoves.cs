namespace RealVirtuality;

/// <summary>
/// CfgMoves and CfgGestures: the animation file and speed behind each named state of a move set.
/// </summary>
internal sealed class CharacterMoves
{
	internal sealed record Motion( string Path, float Speed );
	sealed record State( string Parent, string File, float Speed );
	sealed class MoveSet
	{
		public string Parent;
		public readonly Dictionary<string, State> States = new( StringComparer.OrdinalIgnoreCase );
	}
	readonly Dictionary<string, MoveSet> sets = new( StringComparer.OrdinalIgnoreCase );

	internal void Add( RvConfig config )
	{
		foreach ( var (name, definition) in config.Classes )
		{
			if ( !name.StartsWith( "CfgMoves", StringComparison.OrdinalIgnoreCase ) && !name.StartsWith( "CfgGestures", StringComparison.OrdinalIgnoreCase ) )
				continue;
			if ( !sets.TryGetValue( name, out var set ) )
				sets[name] = set = new();
			if ( !string.IsNullOrEmpty( definition.Parent ) )
				set.Parent = definition.Parent;
			if ( !definition.Classes.TryGetValue( "States", out var states ) )
				continue;
			foreach ( var (id, entry) in states.Classes )
			{
				var old = set.States.GetValueOrDefault( id );
				set.States[id] = new( string.IsNullOrEmpty( entry.Parent ) ? old?.Parent : entry.Parent,
					entry.Text( "file" ) ?? old?.File, entry.Number( "speed", old?.Speed ?? float.NaN ) );
			}
		}
	}

	internal Motion Find( string setName, string id )
	{
		string file = null;
		float speed = float.NaN;
		for ( int depth = 0; depth < 64 && id is { Length: > 0 }; depth++ )
		{
			string scope = setName;
			State state = null;
			for ( int parent = 0; parent < 64 && scope is not null && sets.TryGetValue( scope, out var set ); parent++ )
			{
				if ( set.States.TryGetValue( id, out state ) )
					break;
				scope = set.Parent;
			}
			if ( state is null )
				break;
			file ??= state.File;
			if ( float.IsNaN( speed ) )
				speed = state.Speed;
			if ( file is not null && !float.IsNaN( speed ) )
				break;
			id = state.Parent;
		}
		if ( string.IsNullOrWhiteSpace( file ) )
			return null;
		file = RvUtility.NormalizePath( file );
		return new( Path.HasExtension( file ) ? file : file + ".rtm", speed );
	}
}
