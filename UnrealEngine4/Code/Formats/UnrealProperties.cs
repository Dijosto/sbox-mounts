using System;
using System.Collections.Generic;
using System.IO;

namespace UnrealEngine4.Formats;

/// <summary>
/// The tagged properties of an object or struct: each value saved under its name and type, so
/// they read without knowing the class. Values keep Unreal's units and axes.
/// </summary>
internal sealed class UnrealProperties
{
	readonly Dictionary<string, object> values = new( StringComparer.OrdinalIgnoreCase );

	public IEnumerable<string> Names => values.Keys;

	public bool Has( string name ) => values.ContainsKey( name );

	/// <summary>
	/// Takes every property this object leaves unset from another. A struct saves only the fields changed in it,
	/// so one both have takes its unset fields the same way.
	/// </summary>
	public void Fill( UnrealProperties defaults )
	{
		foreach ( var (name, value) in defaults.values )
		{
			if ( !values.TryGetValue( name, out var own ) ) values[name] = value;
			else if ( own is UnrealProperties inner && value is UnrealProperties under && !ReferenceEquals( inner, under ) ) inner.Fill( under );
		}
	}
	public object Get( string name ) => values.GetValueOrDefault( name );

	public T Get<T>( string name, T fallback = default ) => values.TryGetValue( name, out var value ) && value is T typed ? typed : fallback;

	public bool Bool( string name, bool fallback = false ) => Get( name, fallback );
	public string String( string name, string fallback = null ) => Get( name, fallback );
	public UnrealObject Object( string name ) => Get<UnrealObject>( name );
	public UnrealProperties Struct( string name ) => Get<UnrealProperties>( name );
	public object[] Array( string name ) => Get<object[]>( name ) ?? [];

	public float Float( string name, float fallback = 0 ) => values.TryGetValue( name, out var value ) ? value switch
	{
		float f => f,
		double d => (float)d,
		int i => i,
		_ => fallback,
	} : fallback;

	public int Int( string name, int fallback = 0 ) => values.TryGetValue( name, out var value ) ? value switch
	{
		int i => i,
		uint u => (int)u,
		byte b => b,
		short s => s,
		ushort u => u,
		long l => (int)l,
		_ => fallback,
	} : fallback;

	public Vector3 Vector( string name, Vector3 fallback = default ) => Get( name, fallback );

	/// <summary>
	/// A statically sized array saves each element as its own tag: the element at an index, or nothing.
	/// </summary>
	public object Get( string name, int index ) => index == 0 ? Get( name ) : Get( $"{name}[{index}]" );

	/// <summary>
	/// Reads tags up to the terminating None.
	/// </summary>
	public static UnrealProperties Read( UnrealReader reader )
	{
		var properties = new UnrealProperties();
		while ( true )
		{
			string name = reader.ReadName();
			if ( name == "None" ) return properties;
			var tag = ReadTag( reader );
			int index = tag.Index;
			int end = reader.Position + tag.Size;
			object value;
			try
			{
				value = tag.Type == "BoolProperty" ? tag.Bool : ReadValue( reader, tag, tag.Size );
			}
			catch ( Exception e ) when ( e is EndOfStreamException or InvalidDataException or IndexOutOfRangeException or ArgumentOutOfRangeException )
			{
				// The tag gives the value's size, so an unreadable one costs only itself.
				value = null;
			}
			reader.Position = end;
			properties.values[index == 0 ? name : $"{name}[{index}]"] = value;
		}
	}

	readonly record struct Tag( string Type, int Size, int Index, string Struct, string Inner, string Value, string Enum, bool Bool );

	static Tag ReadTag( UnrealReader reader )
	{
		string type = reader.ReadName();
		int size = reader.ReadInt32();
		int index = reader.ReadInt32();
		string structName = null, inner = null, valueType = null, enumName = null;
		bool flag = false;
		switch ( type )
		{
			case "StructProperty":
				structName = reader.ReadName();
				reader.Skip( 16 ); // GUID
				break;
			case "BoolProperty":
				flag = reader.ReadByte() != 0;
				break;
			case "ByteProperty":
			case "EnumProperty":
				enumName = reader.ReadName();
				break;
			case "ArrayProperty":
			case "SetProperty":
				inner = reader.ReadName();
				break;
			case "MapProperty":
				inner = reader.ReadName();
				valueType = reader.ReadName();
				break;
		}
		if ( reader.ReadByte() != 0 ) reader.Skip( 16 ); // Property GUID
		return new Tag( type, size, index, structName, inner, valueType, enumName, flag );
	}

	static object ReadValue( UnrealReader reader, Tag tag, int size )
	{
		switch ( tag.Type )
		{
			case "IntProperty": return reader.ReadInt32();
			case "UInt32Property": return reader.ReadUInt32();
			case "Int8Property": return (int)(sbyte)reader.ReadByte();
			case "Int16Property": return reader.ReadInt16();
			case "UInt16Property": return reader.ReadUInt16();
			case "Int64Property":
			case "UInt64Property": return reader.ReadInt64();
			case "FloatProperty": return reader.ReadSingle();
			case "DoubleProperty": return reader.ReadDouble();
			case "ByteProperty": return tag.Enum is null or "None" ? reader.ReadByte() : reader.ReadName();
			case "EnumProperty":
			case "NameProperty": return reader.ReadName();
			case "StrProperty": return reader.ReadString();
			case "ObjectProperty":
			case "WeakObjectProperty":
			case "InterfaceProperty": return reader.ReadObject();
			case "SoftObjectProperty": return ReadSoftPath( reader );
			case "StructProperty": return ReadStruct( reader, tag.Struct, size );
			case "ArrayProperty":
			case "SetProperty": return ReadArray( reader, tag, size );
			case "MapProperty": return ReadMap( reader, tag );
			default: return null;
		}
	}

	/// <summary>
	/// A reference kept as a path rather than loaded with the package: the asset, without any sub-object.
	/// </summary>
	static string ReadSoftPath( UnrealReader reader )
	{
		string path = reader.ReadName();
		reader.ReadString();
		return path == "None" ? null : path;
	}

	static object ReadArray( UnrealReader reader, Tag tag, int size )
	{
		int start = reader.Position;
		if ( tag.Type == "SetProperty" ) reader.Skip( 4 ); // Elements to remove
		int count = reader.ReadInt32();
		var element = new Tag( tag.Inner, 0, 0, null, null, null, null, false );
		int each = 0;
		if ( tag.Inner == "StructProperty" )
		{
			// An array of structs carries one tag describing them all.
			reader.ReadName();
			element = ReadTag( reader );
			each = count == 0 ? 0 : element.Size / count;
		}
		else if ( count != 0 ) each = (size - (reader.Position - start)) / count;

		if ( tag.Inner == "ByteProperty" && each == 1 ) return reader.ReadSpan( count ).ToArray();
		var values = new object[count];
		for ( int i = 0; i < count; i++ )
		{
			// Booleans, and bytes that aren't enum names, are stored bare inside a container.
			values[i] = tag.Inner switch
			{
				"BoolProperty" => reader.ReadByte() != 0,
				"ByteProperty" or "EnumProperty" when each == 1 => reader.ReadByte(),
				"ByteProperty" => reader.ReadName(),
				_ => ReadValue( reader, element, each ),
			};
		}
		return values;
	}

	static object ReadMap( UnrealReader reader, Tag tag )
	{
		reader.Skip( 4 ); // Keys to remove
		int count = reader.ReadInt32();
		var map = new Dictionary<object, object>();
		var key = new Tag( tag.Inner, 0, 0, null, null, null, "None", false );
		var value = new Tag( tag.Value, 0, 0, null, null, null, "None", false );
		for ( int i = 0; i < count; i++ )
		{
			// A struct in a map has no tag to name it: only the tagged kind can be read.
			var k = tag.Inner == "StructProperty" ? Read( reader ) : MapValue( reader, key );
			var v = tag.Value == "StructProperty" ? Read( reader ) : MapValue( reader, value );
			if ( k is not null ) map[k] = v;
		}
		return map;
	}

	static object MapValue( UnrealReader reader, Tag tag ) => tag.Type switch
	{
		"BoolProperty" => reader.ReadByte() != 0,
		"ByteProperty" => reader.ReadName(),
		_ => ReadValue( reader, tag, 0 ),
	};

	/// <summary>
	/// A struct's value: Unreal's math and reference types have a fixed binary layout, the rest are tagged.
	/// </summary>
	static object ReadStruct( UnrealReader reader, string type, int size )
	{
		switch ( type )
		{
			case "Vector": return new Vector3( reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle() );
			case "Vector2D": return new Vector2( reader.ReadSingle(), reader.ReadSingle() );
			case "Vector4":
			case "Quat":
			case "Plane": return new Vector4( reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle() );
			case "Rotator": return new UnrealRotator( reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle() );
			case "LinearColor": return new Color( reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle() );
			case "Color":
				{
					byte b = reader.ReadByte(), g = reader.ReadByte(), r = reader.ReadByte(), a = reader.ReadByte();
					return new Color32( r, g, b, a );
				}
			case "Guid": return new Guid( reader.ReadSpan( 16 ) );
			case "IntPoint": return new Vector2Int( reader.ReadInt32(), reader.ReadInt32() );
			case "IntVector": return new Vector3Int( reader.ReadInt32(), reader.ReadInt32(), reader.ReadInt32() );
			case "Box":
				{
					var box = new BBox( new Vector3( reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle() ), new Vector3( reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle() ) );
					reader.Skip( 1 ); // Validity
					return box;
				}
			case "SoftObjectPath":
			case "SoftClassPath": return ReadSoftPath( reader );
			case "PerPlatformFloat":
				reader.Skip( 4 ); // Cooked
				return reader.ReadSingle();
			case "PerPlatformInt":
				reader.Skip( 4 );
				return reader.ReadInt32();
			case "PerPlatformBool":
				reader.Skip( 4 );
				return reader.ReadBool32();
			case "ColorMaterialInput":
			case "ScalarMaterialInput":
			case "VectorMaterialInput":
			case "Vector2MaterialInput":
			case "ExpressionInput":
			case "MaterialAttributesInput":
				{
					// What a material expression's input is wired to. A material's own inputs end with the constant used when unwired.
					int start = reader.Position;
					var input = new UnrealExpressionInput( reader.ReadInt32(), reader.ReadName(), reader.ReadInt32(), reader.ReadInt32(), reader.ReadInt32(), reader.ReadInt32(), reader.ReadInt32(), reader.ReadName() );
					int length = size > 0 ? size : type switch { "ColorMaterialInput" or "ScalarMaterialInput" => 48, "VectorMaterialInput" => 56, "Vector2MaterialInput" => 52, _ => 40 };
					reader.Position = start + length;
					return input;
				}
			case "RichCurveKey":
			case "DateTime":
			case "Timespan":
			case "FrameNumber":
			case "Box2D":
			case "NavAgentSelector":
			case "SmartName":
			case "SkeletalMeshSamplingLODBuiltData":
			case "GameplayTagContainer":
			case "MovieSceneEvaluationKey":
			case "MovieSceneSegment":
			case "MovieSceneEvaluationTemplate":
			case "MovieSceneFrameRange":
			case "MovieSceneFloatValue":
			case "MovieSceneTrackIdentifier":
			case "MovieSceneSequenceID":
			case "MovieSceneEvaluationFieldEntityTree":
			case "SectionEvaluationDataTree":
			case "MovieSceneFloatChannel":
			case "LevelSequenceObjectReferenceMap":
			case "FontData":
			case "FontCharacter":
			case "UniqueNetIdRepl":
			case "TwoVectors":
			case "IntRect":
				// Laid out in binary, and nothing the mount reads: a container stepping over them needs their size.
				if ( size <= 0 ) throw new InvalidDataException( $"Can't size a {type}." );
				return reader.ReadSpan( size ).ToArray();
			default: return Read( reader );
		}
	}
}

/// <summary>
/// Unreal's rotator, in degrees.
/// </summary>
internal readonly record struct UnrealRotator( float Pitch, float Yaw, float Roll );

/// <summary>
/// The wire into one input of a material expression: the expression it comes from, by name, which of that
/// one's outputs, and the channels kept of it.
/// </summary>
internal readonly record struct UnrealExpressionInput( int OutputIndex, string InputName, int Mask, int MaskR, int MaskG, int MaskB, int MaskA, string Expression )
{
	public bool IsConnected => Expression is not null && Expression != "None";
}
