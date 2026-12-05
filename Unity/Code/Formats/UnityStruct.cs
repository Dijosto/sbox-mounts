using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace Unity.Formats;

/// <summary>
/// A reference to an object, in the file that holds it or in one of that file's externals.
/// </summary>
internal readonly record struct ObjectPointer( int FileId, long PathId )
{
	public bool IsNull => PathId == 0;
}

/// <summary>
/// A serialized struct read through its type tree: field names to values.
/// Arrays of numbers are typed arrays, other arrays are <c>object[]</c>, nested structs are <see cref="UnityStruct"/>.
/// </summary>
internal sealed class UnityStruct : Dictionary<string, object>
{
	public T Get<T>( string name ) => TryGetValue( name, out var value ) && value is T typed ? typed : default;
	public UnityStruct Struct( string name ) => Get<UnityStruct>( name );
	public string String( string name ) => Get<string>( name );
	public object[] Array( string name ) => Get<object[]>( name ) ?? [];
	public T[] Array<T>( string name ) => Get<T[]>( name ) ?? [];
	public int Int( string name ) => TryGetValue( name, out var value ) && value is IConvertible number ? number.ToInt32( null ) : 0;
	public long Long( string name ) => TryGetValue( name, out var value ) && value is IConvertible number ? number.ToInt64( null ) : 0;
	public float Float( string name ) => TryGetValue( name, out var value ) && value is IConvertible number ? number.ToSingle( null ) : 0;
	public bool Bool( string name ) => Int( name ) != 0;

	public ObjectPointer Pointer( string name ) => Struct( name ) is { } pointer ? pointer.AsPointer() : default;
	public ObjectPointer AsPointer() => new( Int( "m_FileID" ), Long( "m_PathID" ) );

	public Vector3 Vec3( string name ) => Struct( name ) is { } v ? new( v.Float( "x" ), v.Float( "y" ), v.Float( "z" ) ) : default;
	public Vector4 Vec4( string name ) => Struct( name ) is { } v ? new( v.Float( "x" ), v.Float( "y" ), v.Float( "z" ), v.Float( "w" ) ) : default;
	public Color Rgba( string name ) => Struct( name ) is { } c ? new( c.Float( "r" ), c.Float( "g" ), c.Float( "b" ), c.Float( "a" ) ) : default;

	/// <summary>
	/// Reads the value a type tree node describes.
	/// </summary>
	public static object Read( ref ByteReader reader, TypeTreeNode node )
	{
		object value = ReadValue( ref reader, node );
		if ( node.Aligned ) reader.Align();
		return value;
	}

	static object ReadValue( ref ByteReader reader, TypeTreeNode node )
	{
		switch ( node.Type )
		{
			case "SInt8": return (sbyte)reader.ReadByte();
			case "UInt8" or "char": return reader.ReadByte();
			case "bool": return reader.ReadBoolean();
			case "short" or "SInt16": return reader.ReadInt16();
			case "unsigned short" or "UInt16": return reader.ReadUInt16();
			case "int" or "SInt32": return reader.ReadInt32();
			case "unsigned int" or "UInt32" or "Type*": return reader.ReadUInt32();
			case "long long" or "SInt64": return reader.ReadInt64();
			case "unsigned long long" or "UInt64" or "FileSize": return reader.ReadUInt64();
			case "float": return reader.ReadSingle();
			case "double": return reader.ReadDouble();
			case "string":
				var text = Encoding.UTF8.GetString( reader.ReadSpan( reader.ReadInt32() ) );
				reader.Align();
				return text;
			case "TypelessData":
				return reader.ReadSpan( reader.ReadInt32() ).ToArray();
			case "ManagedReferencesRegistry":
				throw new NotSupportedException( "Managed references are not supported." );
		}

		if ( node.Children.Length == 1 && node.Children[0].Type == "Array" )
		{
			var array = node.Children[0];
			object values = ReadArray( ref reader, array.Children[1] );
			if ( array.Aligned ) reader.Align();
			return values;
		}

		var fields = new UnityStruct();
		foreach ( var child in node.Children ) fields[child.Name] = Read( ref reader, child );
		return fields;
	}

	static object ReadArray( ref ByteReader reader, TypeTreeNode element )
	{
		int count = reader.ReadInt32();
		if ( count < 0 || count > reader.Remaining ) throw new InvalidDataException( "Invalid array length." );
		if ( !element.Aligned )
		{
			switch ( element.Type )
			{
				case "UInt8" or "char": return reader.ReadArray<byte>( count );
				case "short" or "SInt16": return reader.ReadArray<short>( count );
				case "unsigned short" or "UInt16": return reader.ReadArray<ushort>( count );
				case "int" or "SInt32": return reader.ReadArray<int>( count );
				case "unsigned int" or "UInt32": return reader.ReadArray<uint>( count );
				case "long long" or "SInt64": return reader.ReadArray<long>( count );
				case "float": return reader.ReadArray<float>( count );
			}
		}
		var values = new object[count];
		for ( int i = 0; i < count; i++ ) values[i] = Read( ref reader, element );
		return values;
	}
}
