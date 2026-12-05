using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Text;

namespace Unity.Formats;

/// <summary>
/// The binary catalog Unity's Addressables writes beside a game's bundles. A game's data names an asset by its
/// GUID, and the catalog says which path that is.
/// </summary>
internal static class AddressablesCatalog
{
	const int GuidLength = 32;

	// A pointer to a string kept in parts, rather than whole, has this bit set.
	const uint Split = 0x40000000, Offset = 0x3fffffff;

	// A location names its GUID, and its path within this many values after.
	const int Reach = 4;

	// A path is kept as a chain of its folders, never this deep.
	const int Deepest = 32;

	/// <summary>
	/// The path of every asset the catalog names by a GUID.
	/// </summary>
	public static Dictionary<string, string> ReadGuids( byte[] data )
	{
		// A GUID is written as 32 hex digits, after its length.
		var guids = new Dictionary<uint, string>();
		for ( int i = 4; i + GuidLength <= data.Length; i++ )
		{
			if ( data[i - 4] != GuidLength || data[i - 3] != 0 || data[i - 2] != 0 || data[i - 1] != 0 ) continue;
			bool hex = true;
			for ( int k = 0; k < GuidLength && hex; k++ ) hex = data[i + k] is (>= (byte)'0' and <= (byte)'9') or (>= (byte)'a' and <= (byte)'f');
			if ( hex ) guids[(uint)i] = Encoding.ASCII.GetString( data, i, GuidLength );
		}

		var paths = new Dictionary<string, string>( StringComparer.OrdinalIgnoreCase );
		for ( int i = 0; i + 4 * (Reach + 1) <= data.Length; i++ )
		{
			if ( !guids.TryGetValue( BinaryPrimitives.ReadUInt32LittleEndian( data.AsSpan( i ) ), out var guid ) || paths.ContainsKey( guid ) ) continue;
			for ( int k = 1; k <= Reach; k++ )
			{
				uint pointer = BinaryPrimitives.ReadUInt32LittleEndian( data.AsSpan( i + 4 * k ) );
				if ( (pointer & ~Offset) != Split || ReadPath( data, (int)(pointer & Offset), 0 ) is not { } path ) continue;
				int name = path.LastIndexOf( '/' );
				if ( name < 0 || path.IndexOf( '.', name ) < 0 ) continue;
				paths[guid] = path;
				break;
			}
		}
		return paths;
	}

	static string ReadPath( byte[] data, int at, int depth )
	{
		if ( at < 0 || at + 8 > data.Length || depth > Deepest ) return null;
		var part = ReadString( data, (int)(BinaryPrimitives.ReadUInt32LittleEndian( data.AsSpan( at ) ) & Offset) );
		if ( part is null ) return null;
		uint parent = BinaryPrimitives.ReadUInt32LittleEndian( data.AsSpan( at + 4 ) );
		if ( parent is 0 or uint.MaxValue ) return part;
		var folder = ReadPath( data, (int)(parent & Offset), depth + 1 );
		return folder is null ? null : $"{folder}/{part}";
	}

	static string ReadString( byte[] data, int at )
	{
		if ( at < 4 || at > data.Length ) return null;
		int length = BinaryPrimitives.ReadInt32LittleEndian( data.AsSpan( at - 4 ) );
		if ( length < 0 || length > 1024 || at + length > data.Length ) return null;
		return Encoding.UTF8.GetString( data, at, length );
	}
}
