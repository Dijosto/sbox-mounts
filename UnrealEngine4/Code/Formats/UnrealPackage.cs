using System;
using System.IO;

namespace UnrealEngine4.Formats;

/// <summary>
/// A cooked package's object directory: the names, imports and exports of a .uasset or .umap.
/// The exports' data follows in the .uexp beside it.
/// </summary>
internal sealed class UnrealPackage
{
	internal sealed record Import( string ClassName, int Outer, string Name );
	/// <summary>
	/// An object saved in the package. Its template is the object its unsaved properties are copied from.
	/// </summary>
	internal sealed record Export( int Class, int Outer, string Name, long Size, long Offset, int Template = 0 );

	/// <summary>
	/// The package's own name, such as /Game/Meshes/Rock.
	/// </summary>
	public string Name { get; }
	public string[] Names { get; }
	public Import[] Imports { get; }
	public Export[] Exports { get; }

	/// <summary>
	/// Export offsets count from the start of the header, which the .uexp leaves out.
	/// </summary>
	public int HeaderSize { get; }

	/// <summary>
	/// Where the .ubulk's data would sit were it appended to the header and exports.
	/// </summary>
	public long BulkOffset { get; }

	/// <summary>
	/// The content the package was opened from, and its path there without an extension.
	/// </summary>
	public UnrealContent Content { get; init; }
	public string Stem { get; init; }

	byte[] exportData, bulkData;

	/// <summary>
	/// The exports' data: the .uexp beside the package, read when first needed.
	/// </summary>
	public byte[] ExportData => exportData ??= Content.ReadFile( Stem + ".uexp" ) ?? throw new FileNotFoundException( $"{Stem}.uexp" );

	/// <summary>
	/// The data kept out of the exports so it can stream: the .ubulk beside the package, if any.
	/// </summary>
	public byte[] BulkData => bulkData ??= Content.ReadFile( Stem + ".ubulk" );

	public UnrealPackage( string name, byte[] header )
	{
		Name = name;
		var reader = new UnrealReader( header, this );
		if ( reader.ReadUInt32() != 0x9E2A83C1 ) throw new InvalidDataException( "Invalid Unreal package signature." );
		int legacy = reader.ReadInt32();
		if ( legacy != -7 ) throw new InvalidDataException( $"Unsupported Unreal package version {legacy}." );
		reader.Skip( 12 ); // Engine and licensee versions: zero in a cooked package.
		if ( reader.ReadInt32() != 0 ) throw new InvalidDataException( "Unexpected custom versions in a cooked package." );
		HeaderSize = reader.ReadInt32();
		reader.ReadString(); // Folder
		uint flags = reader.ReadUInt32();
		if ( (flags & 0x80000000) == 0 ) throw new InvalidDataException( "The package isn't cooked." );
		int nameCount = reader.ReadInt32();
		int nameOffset = reader.ReadInt32();
		reader.Skip( 8 ); // Gatherable text
		int exportCount = reader.ReadInt32();
		int exportOffset = reader.ReadInt32();
		int importCount = reader.ReadInt32();
		int importOffset = reader.ReadInt32();
		reader.Skip( 4 + 8 + 4 + 4 + 16 ); // Depends, soft references, searchable names, thumbnails, GUID
		reader.Skip( reader.ReadInt32() * 8 ); // Generations
		for ( int i = 0; i < 2; i++ )
		{
			reader.Skip( 10 ); // Saved-by and compatible engine versions
			reader.ReadString();
		}
		reader.Skip( 4 ); // Compression flags
		if ( reader.ReadInt32() != 0 ) throw new InvalidDataException( "Unexpected compressed chunks." );
		reader.Skip( 4 ); // Package source
		for ( int i = reader.ReadInt32(); i > 0; i-- ) reader.ReadString(); // Additional packages to cook
		reader.Skip( 4 ); // Asset registry data
		BulkOffset = reader.ReadInt64();

		reader.Position = nameOffset;
		Names = new string[nameCount];
		for ( int i = 0; i < nameCount; i++ )
		{
			Names[i] = reader.ReadString();
			reader.Skip( 4 ); // Hashes
		}

		reader.Position = importOffset;
		Imports = new Import[importCount];
		for ( int i = 0; i < importCount; i++ )
		{
			reader.ReadName(); // Class package
			var className = reader.ReadName();
			int outer = reader.ReadInt32();
			Imports[i] = new Import( className, outer, reader.ReadName() );
		}

		reader.Position = exportOffset;
		Exports = new Export[exportCount];
		for ( int i = 0; i < exportCount; i++ )
		{
			int type = reader.ReadInt32();
			reader.Skip( 4 ); // Super
			int template = reader.ReadInt32();
			int outer = reader.ReadInt32();
			var exportName = reader.ReadName();
			reader.Skip( 4 ); // Object flags
			long size = reader.ReadInt64();
			long offset = reader.ReadInt64();
			// Forced export, client and server filters, GUID, package flags, editor loading, asset flag, dependencies.
			reader.Skip( 12 + 16 + 4 + 8 + 20 );
			Exports[i] = new Export( type, outer, exportName, size, offset, template );
		}
	}

	/// <summary>
	/// The class of an export, by name.
	/// </summary>
	public string ClassName( Export export ) => export.Class == 0 ? "Class" : ObjectName( export.Class );

	public string ObjectName( int index ) => index > 0 ? Exports[index - 1].Name : index < 0 ? Imports[-index - 1].Name : null;

	int Outer( int index ) => index > 0 ? Exports[index - 1].Outer : Imports[-index - 1].Outer;

	/// <summary>
	/// The package an object lives in: this one for an export, the outermost import otherwise.
	/// </summary>
	public string ObjectPackage( int index )
	{
		if ( index > 0 ) return Name;
		if ( index == 0 ) return null;
		while ( Outer( index ) != 0 ) index = Outer( index );
		// An import can sit inside one of this package's own exports.
		return index > 0 ? Name : Imports[-index - 1].Name;
	}

	/// <summary>
	/// An object's full path: its package, a dot, the object, then a colon and any objects nested inside it.
	/// </summary>
	public string ObjectPath( int index )
	{
		if ( index == 0 ) return null;
		var chain = new System.Collections.Generic.List<string>();
		int i = index;
		for ( ; i != 0 && !(i < 0 && Outer( i ) == 0); i = Outer( i ) ) chain.Add( ObjectName( i ) );
		// The walk ends at the import naming another package, or runs out inside this one.
		string package = i < 0 ? Imports[-i - 1].Name : Name;
		if ( chain.Count == 0 ) return package;
		chain.Reverse();
		string path = $"{package}.{chain[0]}";
		return chain.Count == 1 ? path : $"{path}:{string.Join( '.', chain.GetRange( 1, chain.Count - 1 ) )}";
	}

	/// <summary>
	/// Finds an export by name, preferring the package's main asset when no name is given.
	/// </summary>
	public Export FindExport( string name = null, string type = null )
	{
		name ??= Name[(Name.LastIndexOf( '/' ) + 1)..];
		foreach ( var export in Exports )
			if ( export.Outer == 0 && string.Equals( export.Name, name, StringComparison.OrdinalIgnoreCase ) && (type is null || ClassName( export ) == type) ) return export;
		if ( type is not null )
			foreach ( var export in Exports )
				if ( export.Outer == 0 && ClassName( export ) == type ) return export;
		return null;
	}

	/// <summary>
	/// The names that lead to an object from its package, outermost first, and the package they start in.
	/// A name may itself hold a dot or a colon, which a path written out cannot tell from its own.
	/// </summary>
	public (string Package, string[] Names) ObjectChain( int index )
	{
		var chain = new System.Collections.Generic.List<string>();
		int i = index;
		for ( ; i != 0 && !(i < 0 && Outer( i ) == 0); i = Outer( i ) ) chain.Add( ObjectName( i ) );
		chain.Reverse();
		return (i < 0 ? Imports[-i - 1].Name : Name, chain.ToArray());
	}

	/// <summary>
	/// Finds an export by its path inside the package: Object, or Object:Inner.Deeper.
	/// </summary>
	public Export FindPath( string path ) => FindChain( path.Split( ':', '.' ) );

	/// <summary>
	/// Finds an export by the names that lead to it, outermost first.
	/// </summary>
	public Export FindChain( string[] parts )
	{
		foreach ( var export in Exports )
		{
			if ( !string.Equals( export.Name, parts[^1], StringComparison.OrdinalIgnoreCase ) ) continue;
			int outer = export.Outer, depth = parts.Length - 2;
			for ( ; depth >= 0 && outer > 0; depth--, outer = Exports[outer - 1].Outer )
				if ( !string.Equals( Exports[outer - 1].Name, parts[depth], StringComparison.OrdinalIgnoreCase ) ) break;
			if ( depth < 0 && outer == 0 ) return export;
		}
		return null;
	}

	public int IndexOf( Export export ) => Array.IndexOf( Exports, export ) + 1;
}
