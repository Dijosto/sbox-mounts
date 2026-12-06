using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Text;

namespace Unity.Formats;

/// <summary>
/// The binary catalog Unity's Addressables writes beside a game's bundles. A game's data names an asset by its
/// GUID, and the catalog says which path that is: it lists keys, each with the locations it stands for.
/// </summary>
internal static class AddressablesCatalog
{
	const int GuidLength = 32;

	// Where the header says the keys are. An array's size in bytes comes right before it, as a text's does.
	const int KeysOffset = 8;

	// A key is where its object is and where its locations are. An object is its type and where its value is.
	const int KeySize = 8, ObjectValue = 4;

	// A location's path is its second field.
	const int LocationPath = 4;

	// A pointer to a text says how the text is kept: in two-byte characters, or as a chain of parts.
	const uint Wide = 0x80000000, Chained = 0x40000000, Offset = 0x3fffffff;

	// A path is a chain of its folders, never this many.
	const int Deepest = 64;

	/// <summary>
	/// The path of every asset the catalog names by a GUID.
	/// </summary>
	public static Dictionary<string, string> ReadGuids( byte[] data )
	{
		var paths = new Dictionary<string, string>( StringComparer.OrdinalIgnoreCase );
		if ( data.Length < KeysOffset + 4 ) return paths;
		uint keys = U32( data, KeysOffset );
		if ( keys < 4 || keys > data.Length ) return paths;
		uint count = U32( data, keys - 4 ) / KeySize;

		for ( uint i = 0; i < count; i++ )
		{
			uint key = keys + i * KeySize;
			if ( key + KeySize > data.Length ) break;
			uint value = U32( data, U32( data, key ) + ObjectValue ), locations = U32( data, key + 4 );
			// A key that is text is where the text is, and what joins its parts.
			if ( Text( data, U32( data, value ), '\0' ) is not { Length: GuidLength } guid || !IsHex( guid ) ) continue;
			if ( locations < 4 || U32( data, locations - 4 ) < 4 ) continue;
			uint location = U32( data, locations );
			if ( Text( data, U32( data, location + LocationPath ), '/' ) is { Length: > 0 } path ) paths.TryAdd( guid, path );
		}
		return paths;
	}

	static uint U32( byte[] data, uint at ) => at + 4 <= data.Length ? BinaryPrimitives.ReadUInt32LittleEndian( data.AsSpan( (int)at ) ) : 0;

	static bool IsHex( string text )
	{
		foreach ( char c in text )
		{
			if ( !(c is (>= '0' and <= '9') or (>= 'a' and <= 'f')) ) return false;
		}
		return true;
	}

	/// <summary>
	/// Reads a text: whole, or as its last part and a pointer to the parts before it.
	/// </summary>
	static string Text( byte[] data, uint pointer, char join )
	{
		if ( (pointer & Chained) == 0 ) return Whole( data, pointer );

		var parts = new List<string>();
		uint at = pointer & Offset;
		for ( int depth = 0; depth < Deepest; depth++ )
		{
			if ( Whole( data, U32( data, at ) ) is not { } part ) return null;
			parts.Add( part );
			uint before = U32( data, at + 4 );
			if ( before is 0 or uint.MaxValue ) break;
			at = before & Offset;
		}
		parts.Reverse();
		return join == '\0' ? string.Concat( parts ) : string.Join( join, parts );
	}

	static string Whole( byte[] data, uint pointer )
	{
		uint at = pointer & Offset;
		if ( at < 4 || at > data.Length ) return null;
		uint length = U32( data, at - 4 );
		if ( length > 4096 || at + length > data.Length ) return null;
		return ((pointer & Wide) != 0 ? Encoding.Unicode : Encoding.UTF8).GetString( data, (int)at, (int)length );
	}
}
