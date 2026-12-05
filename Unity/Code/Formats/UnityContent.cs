using System;
using System.Collections.Generic;
using System.IO;

namespace Unity.Formats;

/// <summary>
/// Every bundle of a game: its serialized files by name, and the resource files their objects stream data from.
/// </summary>
internal sealed class UnityContent
{
	readonly Dictionary<string, UnityFile> files = new( StringComparer.OrdinalIgnoreCase );
	readonly Dictionary<string, (UnityArchive Archive, UnityArchive.Node Node)> resources = new( StringComparer.OrdinalIgnoreCase );

	public IReadOnlyCollection<UnityFile> Files => files.Values;

	/// <summary>
	/// Reads a bundle's directory and makes its files known. Nothing in them is read yet.
	/// </summary>
	public void AddBundle( Func<Stream> open )
	{
		var archive = new UnityArchive( open );
		foreach ( var node in archive.Nodes )
		{
			if ( (node.Flags & 4) != 0 ) files.TryAdd( node.Path, new UnityFile( this, node.Path, () => archive.Open( node ) ) );
			else resources.TryAdd( node.Path, (archive, node) );
		}
	}

	public UnityFile FindFile( string path ) => files.GetValueOrDefault( FileName( path ) );

	/// <summary>
	/// Reads part of a resource file, named the way objects name their stream data.
	/// </summary>
	public byte[] ReadResource( string path, long offset, int size )
	{
		if ( !resources.TryGetValue( FileName( path ), out var resource ) ) throw new FileNotFoundException( $"Missing resource file {path}." );
		using var stream = resource.Archive.Open( resource.Node );
		var data = new byte[size];
		stream.Position = offset;
		stream.ReadExactly( data );
		return data;
	}

	Dictionary<SpriteKey, (UnityFile File, UnityStruct Entry)> atlasEntries;

	/// <summary>
	/// Finds where an atlas packed a sprite. The atlases are read the first time a sprite asks.
	/// </summary>
	public bool TryFindAtlasEntry( SpriteKey key, out UnityFile file, out UnityStruct entry )
	{
		lock ( resources )
		{
			if ( atlasEntries is null )
			{
				atlasEntries = [];
				foreach ( var candidate in files.Values )
				{
					foreach ( var info in candidate.Data.Objects )
					{
						if ( info.ClassId != ClassId.SpriteAtlas ) continue;
						foreach ( UnityStruct packed in candidate.Data.Read( info ).Array( "m_RenderDataMap" ) )
							atlasEntries.TryAdd( SpriteKey.Read( packed.Struct( "first" ) ), (candidate, packed.Struct( "second" )) );
					}
				}
			}
			bool found = atlasEntries.TryGetValue( key, out var match );
			(file, entry) = match;
			return found;
		}
	}

	// Paths look like archive:/CAB-0123/CAB-0123.resS
	static string FileName( string path ) => path[(path.LastIndexOf( '/' ) + 1)..];

	public void Clear()
	{
		foreach ( var file in files.Values ) file.Dispose();
		files.Clear();
		resources.Clear();
		lock ( resources ) atlasEntries = null;
	}
}

/// <summary>
/// A serialized file within a game's content, able to follow pointers into the files it depends on.
/// </summary>
internal sealed class UnityFile( UnityContent content, string name, Func<Stream> open )
{
	readonly object gate = new();
	SerializedFile data;
	UnityFile[] externals;

	public UnityContent Content => content;
	public string Name => name;

	public SerializedFile Data
	{
		get
		{
			lock ( gate ) return data ??= new SerializedFile( open );
		}
	}

	public UnityAsset Asset( long pathId ) => new( this, pathId );

	public void Dispose()
	{
		lock ( gate )
		{
			data?.Dispose();
			data = null;
		}
	}

	/// <summary>
	/// Follows a pointer held by one of this file's objects. Returns an invalid asset if it leads nowhere.
	/// </summary>
	public UnityAsset Resolve( ObjectPointer pointer )
	{
		if ( pointer.IsNull ) return default;
		if ( pointer.FileId == 0 ) return new( this, pointer.PathId );
		var names = Data.Externals;
		if ( pointer.FileId < 0 || pointer.FileId > names.Length ) return default;
		lock ( gate ) externals ??= new UnityFile[names.Length];
		var file = externals[pointer.FileId - 1] ??= content.FindFile( names[pointer.FileId - 1] );
		return file is null ? default : new( file, pointer.PathId );
	}
}

/// <summary>
/// One object in a serialized file.
/// </summary>
internal readonly record struct UnityAsset( UnityFile File, long PathId )
{
	public bool IsValid => File is not null && File.Data.TryFind( PathId, out _ );
	public int ClassId => File is not null && File.Data.TryFind( PathId, out var info ) ? info.ClassId : 0;

	public UnityStruct Read() => File?.Data.Read( PathId );
	public UnityAsset Resolve( ObjectPointer pointer ) => File.Resolve( pointer );

	/// <summary>
	/// A name that is unique across the game's content.
	/// </summary>
	public string Key => $"{File.Name}/{PathId}";
}
