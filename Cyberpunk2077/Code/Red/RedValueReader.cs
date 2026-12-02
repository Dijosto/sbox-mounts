using System.Buffers.Binary;
using System.Text;

namespace Cyberpunk2077.Red;

/// <summary>
/// How a RTTI type name is serialized, parsed once per reader.
/// </summary>
internal sealed class RedType
{
	public enum Kinds
	{
		Bool, Int8, UInt8, Int16, UInt16, Int32, UInt32, Int64, UInt64, Float, Double,
		CName, String, NodeRef, LocalizationString, TweakDbId, Id64, Guid,
		Enum, Bitfield, Handle, ResourceRef, Array, DataBuffer, DeferredBuffer, Variant, Curve, Class, Unknown,
	}

	public required string Name { get; init; }
	public required Kinds Kind { get; init; }

	/// <summary>
	/// The element type of an array, static array or fixed array.
	/// </summary>
	public RedType Element { get; init; }

	/// <summary>
	/// The raw size of one curve point's value, 0 when unknown.
	/// </summary>
	public int CurveValueSize { get; init; }
}

/// <summary>
/// Decodes RTTI values. CR2W files and RED packages share the value encodings for most types and differ in how
/// classes, strings, handles, resource references, bitfields and buffers are stored; subclasses supply those.
/// </summary>
/// <remarks>
/// Every read is bounds checked against a limit and fails with <see cref="InvalidDataException"/>. A value whose
/// exact extent is known (a tagged CR2W property, or a package field followed by another) falls back to its raw
/// bytes when it can't be decoded or doesn't fill its extent.
/// </remarks>
internal abstract class RedValueReader( byte[] data )
{
	/// <summary>
	/// The field holding a class's natively serialized bytes that aren't decoded (byte[]).
	/// </summary>
	public const string NativeField = "$native";

	protected readonly byte[] Data = data;

	readonly Dictionary<string, RedType> _types = new( StringComparer.Ordinal );

	protected abstract string Name( int index );

	protected abstract RedObject ReadClass( string type, ref int position, int limit, int end );

	protected abstract string ReadString( ref int position, int limit );

	protected abstract ulong ReadTweakDbId( ref int position, int limit );

	protected abstract RedObject ReadHandle( ref int position, int limit );

	protected abstract RedResourceRef ReadResourceRef( ref int position, int limit );

	protected abstract string[] ReadBitfield( ref int position, int limit );

	protected abstract RedBuffer ReadDataBuffer( ref int position, int limit );

	protected abstract RedBuffer ReadDeferredBuffer( ref int position, int limit );

	protected abstract RedVariant ReadVariant( ref int position, int limit );

	/// <summary>
	/// Read a value spanning <paramref name="start"/> to <paramref name="end"/> (-1 when unknown, then up to
	/// <paramref name="limit"/>). Undecodable values become their raw bytes up to <paramref name="rawEnd"/>, if known.
	/// </summary>
	protected object ReadField( RedType type, int start, int end, int rawEnd, int limit, out int next )
	{
		var position = start;
		try
		{
			var value = ReadValue( type, ref position, end >= 0 ? end : limit, end );
			if ( end < 0 || position == end )
			{
				next = position;
				return value;
			}
		}
		catch ( InvalidDataException ) when ( rawEnd >= 0 )
		{
		}

		if ( rawEnd < 0 ) throw new InvalidDataException( $"{type.Name} value doesn't fill its {end - start} bytes." );

		next = rawEnd;
		return Data.AsSpan( start, rawEnd - start ).ToArray();
	}

	/// <param name="end">The exact end of the value when known, otherwise -1.</param>
	protected object ReadValue( RedType type, ref int position, int limit, int end )
	{
		switch ( type.Kind )
		{
			case RedType.Kinds.Bool: return Take( ref position, 1, limit )[0] != 0;
			case RedType.Kinds.Int8: return (sbyte)Take( ref position, 1, limit )[0];
			case RedType.Kinds.UInt8: return Take( ref position, 1, limit )[0];
			case RedType.Kinds.Int16: return BinaryPrimitives.ReadInt16LittleEndian( Take( ref position, 2, limit ) );
			case RedType.Kinds.UInt16: return ReadUInt16( ref position, limit );
			case RedType.Kinds.Int32: return BinaryPrimitives.ReadInt32LittleEndian( Take( ref position, 4, limit ) );
			case RedType.Kinds.UInt32: return ReadUInt32( ref position, limit );
			case RedType.Kinds.Int64: return BinaryPrimitives.ReadInt64LittleEndian( Take( ref position, 8, limit ) );
			case RedType.Kinds.UInt64:
			case RedType.Kinds.Id64: return ReadUInt64( ref position, limit );
			case RedType.Kinds.Float: return BinaryPrimitives.ReadSingleLittleEndian( Take( ref position, 4, limit ) );
			case RedType.Kinds.Double: return BinaryPrimitives.ReadDoubleLittleEndian( Take( ref position, 8, limit ) );
			case RedType.Kinds.CName:
			case RedType.Kinds.Enum: return Name( ReadUInt16( ref position, limit ) );
			case RedType.Kinds.String:
			case RedType.Kinds.NodeRef: return ReadString( ref position, limit );
			case RedType.Kinds.LocalizationString:
				var localization = new RedObject( type.Name );
				localization.Fields["id"] = ReadUInt64( ref position, limit );
				localization.Fields["value"] = ReadString( ref position, limit );
				return localization;
			case RedType.Kinds.TweakDbId: return ReadTweakDbId( ref position, limit );
			case RedType.Kinds.Guid: return Take( ref position, 16, limit ).ToArray();
			case RedType.Kinds.Bitfield: return ReadBitfield( ref position, limit );
			case RedType.Kinds.Handle: return ReadHandle( ref position, limit );
			case RedType.Kinds.ResourceRef: return ReadResourceRef( ref position, limit );
			case RedType.Kinds.Array: return ReadArray( type.Element, ref position, limit );
			case RedType.Kinds.DataBuffer: return ReadDataBuffer( ref position, limit );
			case RedType.Kinds.DeferredBuffer: return ReadDeferredBuffer( ref position, limit );
			case RedType.Kinds.Variant: return ReadVariant( ref position, limit );
			case RedType.Kinds.Curve: return ReadCurve( type, ref position, limit );
			case RedType.Kinds.Class: return ReadClass( type.Name, ref position, limit, end );
			default: throw new InvalidDataException( $"Can't determine the serialized size of {type.Name}." );
		}
	}

	/// <summary>
	/// Byte arrays stay a view of the file rather than a value per element: a mesh's ray tracing opacity micromaps
	/// alone run to megabytes.
	/// </summary>
	object ReadArray( RedType element, ref int position, int limit )
	{
		var count = ReadCount( ReadUInt32( ref position, limit ), position, limit );
		if ( element.Kind is RedType.Kinds.UInt8 or RedType.Kinds.Int8 )
		{
			var start = position;
			Take( ref position, count, limit );
			return new ReadOnlyMemory<byte>( Data, start, count );
		}

		var values = new object[count];
		for ( var i = 0; i < values.Length; i++ )
			values[i] = ReadValue( element, ref position, limit, -1 );

		return values;
	}

	/// <summary>
	/// curveData: a point count, (float time, raw value) points, then interpolation and link type bytes. Kept raw.
	/// </summary>
	byte[] ReadCurve( RedType type, ref int position, int limit )
	{
		if ( type.CurveValueSize == 0 ) throw new InvalidDataException( $"Can't determine the serialized size of {type.Name}." );

		var start = position;
		var count = ReadUInt32( ref position, limit );
		var size = (long)count * (4 + type.CurveValueSize) + 2;
		if ( size > limit - position ) throw new InvalidDataException( $"{type.Name} runs past its data." );

		position += (int)size;
		return Data.AsSpan( start, position - start ).ToArray();
	}

	protected RedType Type( string name )
	{
		if ( _types.TryGetValue( name, out var type ) ) return type;

		type = ParseType( name );
		_types[name] = type;
		return type;
	}

	RedType ParseType( string name )
	{
		var colon = name.IndexOf( ':' );
		if ( colon >= 0 )
		{
			var prefix = name[..colon];
			var inner = name[(colon + 1)..];
			return prefix switch
			{
				"array" => new RedType { Name = name, Kind = RedType.Kinds.Array, Element = Type( inner ) },
				"static" when inner.IndexOf( ',' ) is var comma and > 0 => new RedType { Name = name, Kind = RedType.Kinds.Array, Element = Type( inner[(comma + 1)..] ) },
				"handle" or "whandle" => new RedType { Name = name, Kind = RedType.Kinds.Handle },
				"rRef" or "raRef" => new RedType { Name = name, Kind = RedType.Kinds.ResourceRef },
				"curveData" => new RedType { Name = name, Kind = RedType.Kinds.Curve, CurveValueSize = RawSize( inner ) },
				_ => new RedType { Name = name, Kind = RedType.Kinds.Unknown },
			};
		}

		if ( name.StartsWith( '[' ) && name.IndexOf( ']' ) is var close and > 1 )
			return new RedType { Name = name, Kind = RedType.Kinds.Array, Element = Type( name[(close + 1)..] ) };

		var kind = name switch
		{
			"Bool" => RedType.Kinds.Bool,
			"Int8" => RedType.Kinds.Int8,
			"Uint8" => RedType.Kinds.UInt8,
			"Int16" => RedType.Kinds.Int16,
			"Uint16" => RedType.Kinds.UInt16,
			"Int32" => RedType.Kinds.Int32,
			"Uint32" => RedType.Kinds.UInt32,
			"Int64" => RedType.Kinds.Int64,
			"Uint64" => RedType.Kinds.UInt64,
			"Float" => RedType.Kinds.Float,
			"Double" => RedType.Kinds.Double,
			"CName" => RedType.Kinds.CName,
			"String" => RedType.Kinds.String,
			"NodeRef" => RedType.Kinds.NodeRef,
			"LocalizationString" => RedType.Kinds.LocalizationString,
			"TweakDBID" => RedType.Kinds.TweakDbId,
			"CRUID" or "CRUIDRef" or "CDateTime" or "gamedataLocKeyWrapper" or "RuntimeEntityRef" => RedType.Kinds.Id64,
			"CGUID" => RedType.Kinds.Guid,
			"DataBuffer" or "SharedDataBuffer" => RedType.Kinds.DataBuffer,
			"serializationDeferredDataBuffer" => RedType.Kinds.DeferredBuffer,
			"Variant" => RedType.Kinds.Variant,
			"EditorObjectID" or "MessageResourcePath" => RedType.Kinds.Unknown,
			_ when RedTypes.IsEnum( name ) => RedType.Kinds.Enum,
			_ when RedTypes.IsBitfield( name ) => RedType.Kinds.Bitfield,
			_ => RedType.Kinds.Class,
		};

		return new RedType { Name = name, Kind = kind };
	}

	/// <summary>
	/// The in-memory size of the plain value types curves store raw, 0 for anything else.
	/// </summary>
	static int RawSize( string type ) => type switch
	{
		"Int8" or "Uint8" or "Bool" => 1,
		"Int16" or "Uint16" => 2,
		"Float" or "Int32" or "Uint32" or "Color" => 4,
		"Double" or "Int64" or "Uint64" or "Vector2" => 8,
		"Vector3" or "EulerAngles" => 12,
		"Vector4" or "Quaternion" or "HDRColor" => 16,
		_ => 0,
	};

	protected ReadOnlySpan<byte> Take( scoped ref int position, int count, int limit )
	{
		if ( count < 0 || position < 0 || position > limit || count > limit - position )
			throw new InvalidDataException( "Value runs past the end of its data." );

		var span = Data.AsSpan( position, count );
		position += count;
		return span;
	}

	protected ushort ReadUInt16( ref int position, int limit ) => BinaryPrimitives.ReadUInt16LittleEndian( Take( ref position, 2, limit ) );

	protected uint ReadUInt32( ref int position, int limit ) => BinaryPrimitives.ReadUInt32LittleEndian( Take( ref position, 4, limit ) );

	protected ulong ReadUInt64( ref int position, int limit ) => BinaryPrimitives.ReadUInt64LittleEndian( Take( ref position, 8, limit ) );

	/// <summary>
	/// An element count, rejected when even one byte per element couldn't fit.
	/// </summary>
	protected static int ReadCount( long count, int position, int limit )
	{
		if ( count < 0 || count > limit - position ) throw new InvalidDataException( $"Count {count} exceeds the remaining data." );
		return (int)count;
	}

	/// <summary>
	/// REDengine's variable length integer: the first byte holds the sign (bit 7), a continuation flag (bit 6) and
	/// 6 value bits; following bytes hold a continuation flag (bit 7) and 7 value bits.
	/// </summary>
	protected int ReadVlq( ref int position, int limit )
	{
		var b = Take( ref position, 1, limit )[0];
		var negative = (b & 0x80) != 0;
		long value = b & 0x3F;
		var shift = 6;
		var more = (b & 0x40) != 0;

		while ( more )
		{
			if ( shift > 27 ) throw new InvalidDataException( "Variable length integer is too long." );

			b = Take( ref position, 1, limit )[0];
			value |= (long)(b & 0x7F) << shift;
			shift += 7;
			more = (b & 0x80) != 0;
		}

		if ( value > int.MaxValue ) throw new InvalidDataException( "Variable length integer is out of range." );
		return negative ? -(int)value : (int)value;
	}

	protected string ReadUtf8( ref int position, int length, int limit ) => Encoding.UTF8.GetString( Take( ref position, length, limit ) );

	protected byte[] Slice( int start, int end ) => Data.AsSpan( start, end - start ).ToArray();
}
