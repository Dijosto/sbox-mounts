using System;

namespace Cyberpunk2077.Red;

/// <summary>
/// One deserialized instance of a RED class or struct, with its fields by their RTTI names.
/// </summary>
/// <remarks>
/// Only fields that were serialized are present: RED4 omits fields holding their class default, so callers
/// must supply defaults for missing fields. Field values are:
/// <list type="bullet">
/// <item>bool, sbyte, byte, short, ushort, int, uint, long, ulong, float, double for the matching primitives;
/// ulong for CRUID, CRUIDRef and TweakDBID; a 16-byte byte[] for CGUID</item>
/// <item>string for String, CName, NodeRef and enum values (the enumerator name)</item>
/// <item>a "LocalizationString" <see cref="RedObject"/> with id (ulong) and value (string)</item>
/// <item>string[] for bitfields (the set flag names)</item>
/// <item><see cref="RedObject"/> for inline structs and classes, and for handle/whandle targets (null for an empty handle)</item>
/// <item><see cref="IReadOnlyList{T}"/> of object for array, static and fixed arrays; <see cref="ReadOnlyMemory{T}"/>
/// of byte, a view of the file, when their elements are Uint8 or Int8</item>
/// <item><see cref="RedResourceRef"/> for rRef and raRef</item>
/// <item><see cref="RedBuffer"/> for DataBuffer, SharedDataBuffer and serializationDeferredDataBuffer</item>
/// <item><see cref="RedVariant"/> for Variant</item>
/// <item>byte[] holding the raw serialized value for anything else that could be skipped</item>
/// <item>byte[] under <c>$native</c> for data a class serializes after its properties, when not decoded</item>
/// </list>
/// </remarks>
internal sealed class RedObject( string type )
{
	/// <summary>
	/// The RTTI class or struct name, e.g. "CMesh".
	/// </summary>
	public string Type { get; } = type;

	public Dictionary<string, object> Fields { get; } = new( StringComparer.Ordinal );

	public object this[string name] => Fields.GetValueOrDefault( name );

	public bool Has( string name ) => Fields.ContainsKey( name );

	public T Get<T>( string name ) => Fields.TryGetValue( name, out var value ) && value is T typed ? typed : default;

	public RedObject Object( string name ) => Get<RedObject>( name );

	public string String( string name ) => Get<string>( name );

	public RedResourceRef Ref( string name ) => Get<RedResourceRef>( name );

	public RedBuffer Buffer( string name ) => Get<RedBuffer>( name );

	public IReadOnlyList<object> Array( string name ) => Get<IReadOnlyList<object>>( name ) ?? [];

	/// <summary>
	/// An array of Uint8 or Int8. Empty when missing.
	/// </summary>
	public ReadOnlySpan<byte> Bytes( string name ) => Get<ReadOnlyMemory<byte>>( name ).Span;

	public IEnumerable<RedObject> Objects( string name ) => Array( name ).OfType<RedObject>();

	public bool Bool( string name, bool fallback = false ) => Fields.TryGetValue( name, out var value ) && value is bool b ? b : fallback;

	/// <summary>
	/// Any integer field, widened. <paramref name="fallback"/> when missing or not an integer.
	/// </summary>
	public long Integer( string name, long fallback = 0 ) => Fields.GetValueOrDefault( name ) switch
	{
		sbyte v => v,
		byte v => v,
		short v => v,
		ushort v => v,
		int v => v,
		uint v => v,
		long v => v,
		ulong v => (long)v,
		_ => fallback,
	};

	/// <summary>
	/// A float or double field. <paramref name="fallback"/> when missing.
	/// </summary>
	public float Float( string name, float fallback = 0 ) => Fields.GetValueOrDefault( name ) switch
	{
		float v => v,
		double v => (float)v,
		_ => fallback,
	};

	/// <summary>
	/// A Vector3 or Vector4 struct's x, y, z. <paramref name="fallback"/> when missing.
	/// </summary>
	public Vector3 Vector( string name, Vector3 fallback = default ) => Object( name ) is { } v
		? new Vector3( v.Float( "X" ), v.Float( "Y" ), v.Float( "Z" ) )
		: fallback;

	public override string ToString() => Type;
}

/// <summary>
/// A reference to another resource. <see cref="Path"/> is null when only the hash is stored.
/// </summary>
internal sealed record RedResourceRef( string Path, ulong Hash )
{
	public bool IsEmpty => Hash == 0;

	public static RedResourceRef FromPath( string path ) => string.IsNullOrWhiteSpace( path ) ? null : new( ResourcePath.Normalize( path ), ResourcePath.Hash( path ) );

	public override string ToString() => Path ?? $"0x{Hash:X16}";
}

/// <summary>
/// A data buffer, read and decompressed when asked for.
/// </summary>
internal sealed class RedBuffer
{
	readonly object _lock = new();
	readonly Action<byte[]> _read;
	byte[] _data;

	/// <param name="size">The buffer's size in bytes.</param>
	/// <param name="read">Thread-safe. Fills the first <paramref name="size"/> bytes of an array.</param>
	public RedBuffer( int size, Action<byte[]> read )
	{
		Size = size;
		_read = read;
	}

	/// <summary>
	/// A buffer that's in memory already.
	/// </summary>
	public RedBuffer( byte[] data )
	{
		Size = data.Length;
		_data = data;
	}

	public int Size { get; }

	/// <summary>
	/// The buffer's bytes, read on first use and kept.
	/// </summary>
	public byte[] Data
	{
		get
		{
			lock ( _lock )
			{
				if ( _data is null )
				{
					var data = new byte[Size];
					_read( data );
					_data = data;
				}

				return _data;
			}
		}
	}

	/// <summary>
	/// Read the buffer into the first <see cref="Size"/> bytes of <paramref name="destination"/> without keeping it:
	/// for large buffers decoded once into something else, into an array from <see cref="Scratch"/>.
	/// </summary>
	public void ReadInto( byte[] destination )
	{
		byte[] data;
		lock ( _lock )
			data = _data;

		if ( data is not null )
			data.CopyTo( destination, 0 );
		else
			_read( destination );
	}
}

/// <summary>
/// A Variant: a value with its RTTI type name.
/// </summary>
internal sealed record RedVariant( string Type, object Value );

/// <summary>
/// An entry of a CR2W import table: a depot path the file depends on.
/// </summary>
internal readonly record struct RedImport( string Path, string ClassName, ushort Flags );
