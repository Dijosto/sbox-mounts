using System;
using System.Collections.Generic;
using System.IO;

namespace UnrealEngine4.Formats;

/// <summary>
/// A game's cooked content: every file of its paks, and its packages by the names Unreal
/// knows them by.
/// </summary>
internal sealed class UnrealContent
{
	readonly Dictionary<string, PakFile.Entry> files = new( StringComparer.OrdinalIgnoreCase );
	readonly Dictionary<string, string> packages = new( StringComparer.OrdinalIgnoreCase );
	readonly Dictionary<string, UnrealPackage> loaded = new( StringComparer.OrdinalIgnoreCase );

	public IEnumerable<string> Files => files.Keys;

	/// <summary>
	/// The names of every package, such as /Game/Meshes/Rock.
	/// </summary>
	public IEnumerable<string> Packages => packages.Keys;

	public void Add( PakFile pak )
	{
		foreach ( var (path, entry) in pak.Entries )
		{
			files[path] = entry;
			if ( !path.EndsWith( ".uasset", StringComparison.OrdinalIgnoreCase ) && !path.EndsWith( ".umap", StringComparison.OrdinalIgnoreCase ) ) continue;
			if ( PackageName( path ) is { } name ) packages[name] = path;
		}
	}

	/// <summary>
	/// A file's package name. The project's Content folder is /Game, the engine's is /Engine, and
	/// each plugin's is a root named after the plugin.
	/// </summary>
	static string PackageName( string path )
	{
		int content = path.IndexOf( "/Content/", StringComparison.OrdinalIgnoreCase );
		if ( content < 0 ) return null;
		string rest = path[(content + "/Content/".Length)..];
		rest = rest[..rest.LastIndexOf( '.' )];
		string owner = path[..content];
		int plugins = owner.IndexOf( "/Plugins/", StringComparison.OrdinalIgnoreCase );
		if ( plugins >= 0 ) return $"/{owner[(owner.LastIndexOf( '/' ) + 1)..]}/{rest}";
		return owner.Equals( "Engine", StringComparison.OrdinalIgnoreCase ) ? $"/Engine/{rest}" : $"/Game/{rest}";
	}

	public bool Exists( string path ) => files.ContainsKey( path );

	/// <summary>
	/// A file's size, or -1 if there is no such file.
	/// </summary>
	public long FileSize( string path ) => files.TryGetValue( path, out var entry ) ? entry.UncompressedSize : -1;

	/// <summary>
	/// A part of a file.
	/// </summary>
	public byte[] ReadFile( string path, long from, int count ) => files.TryGetValue( path, out var entry ) ? entry.Pak.Read( entry, from, count ) : null;

	public byte[] ReadFile( string path ) => files.TryGetValue( path, out var entry ) ? entry.Pak.Read( entry ) : null;

	public bool HasPackage( string name ) => name is not null && packages.ContainsKey( name );

	/// <summary>
	/// Opens a package by name. Only its object directory is read until an export is asked for.
	/// </summary>
	public UnrealPackage Package( string name )
	{
		if ( name is null ) return null;
		lock ( loaded )
		{
			if ( loaded.TryGetValue( name, out var package ) ) return package;
			if ( !packages.TryGetValue( name, out var path ) ) return null;
			// Opened packages keep their export data: let go of them all once enough pile up.
			if ( loaded.Count >= 256 ) loaded.Clear();
			string stem = path[..path.LastIndexOf( '.' )];
			package = new UnrealPackage( name, ReadFile( path ) ) { Content = this, Stem = stem };
			loaded[name] = package;
			return package;
		}
	}

	/// <summary>
	/// Follows a reference to the export it names, opening the package it lives in.
	/// </summary>
	public UnrealExport Resolve( UnrealObject reference )
	{
		if ( reference.IsNull ) return null;
		if ( reference.Index > 0 ) return new UnrealExport( reference.Package, reference.Package.Exports[reference.Index - 1] );
		string path = reference.Path;
		int dot = path.IndexOf( '.' );
		if ( dot < 0 ) return null;
		var package = Package( path[..dot] );
		return package?.FindPath( path[(dot + 1)..] ) is { } export ? new UnrealExport( package, export ) : null;
	}

	/// <summary>
	/// An object's properties, with those it doesn't save taken from its template, and from that one's in turn:
	/// an object placed from a blueprint saves only what was changed on it.
	/// </summary>
	public UnrealProperties Inherited( UnrealExport export )
	{
		var properties = export.Properties();
		for ( int depth = 0; depth < 8; depth++ )
		{
			export = Resolve( new UnrealObject( export.Package, export.Export.Template ) );
			if ( export is null ) break;
			properties.Fill( export.Properties() );
		}
		return properties;
	}

	/// <summary>
	/// Finds an object by its full path, such as /Game/Meshes/Rock.Rock.
	/// </summary>
	public UnrealExport Find( string path, string type = null )
	{
		if ( path is null ) return null;
		int dot = path.IndexOf( '.' );
		var package = Package( dot < 0 ? path : path[..dot] );
		if ( package is null ) return null;
		var export = dot < 0 ? package.FindExport( type: type ) : package.FindPath( path[(dot + 1)..] );
		return export is null ? null : new UnrealExport( package, export );
	}
}

/// <summary>
/// An object saved in a package, ready to be read.
/// </summary>
internal sealed record UnrealExport( UnrealPackage Package, UnrealPackage.Export Export )
{
	public string Name => Export.Name;
	public string Class => Package.ClassName( Export );
	public string Path => Package.ObjectPath( Package.IndexOf( Export ) );
	public UnrealContent Content => Package.Content;

	/// <summary>
	/// A reader placed at the start of the object's data.
	/// </summary>
	public UnrealReader Open() => new( Package.ExportData, Package ) { Position = (int)(Export.Offset - Package.HeaderSize) };

	/// <summary>
	/// The object's tagged properties alone, which is all most classes save.
	/// </summary>
	public UnrealProperties Properties() => UnrealProperties.Read( Open() );
}
