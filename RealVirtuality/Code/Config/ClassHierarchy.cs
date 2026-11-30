namespace RealVirtuality;

/// <summary>
/// Parent links between config classes. Addons patch single fields of a class, so every field
/// keeps its own table and is resolved through the hierarchy when it is needed.
/// </summary>
internal sealed class ClassHierarchy
{
	const int MaxDepth = 64;

	public Dictionary<string, string> Parents { get; } = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>
	/// The class itself, then each of its bases.
	/// </summary>
	public IEnumerable<string> Lineage( string name )
	{
		for ( int depth = 0; depth < MaxDepth; depth++ )
		{
			yield return name;

			if ( !Parents.TryGetValue( name, out name ) )
				yield break;
		}
	}

	/// <summary>
	/// Each base of the class, nearest first.
	/// </summary>
	public IEnumerable<string> Ancestors( string name )
	{
		for ( int depth = 0; depth < MaxDepth && Parents.TryGetValue( name, out name ); depth++ )
			yield return name;
	}

	/// <summary>
	/// The value set on the class or on its nearest base. An entry that was explicitly
	/// stored as null ends the search, so a class can clear what it would have inherited.
	/// </summary>
	public T Inherited<T>( Dictionary<string, T> values, string name )
	{
		for ( int depth = 0; depth < MaxDepth; depth++ )
		{
			if ( values.TryGetValue( name, out var value ) )
				return value;

			if ( !Parents.TryGetValue( name, out name ) )
				break;
		}

		return default;
	}
}
