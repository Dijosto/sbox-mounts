using System;
using System.Collections.Generic;
using System.Text;

namespace Unity.Formats;

/// <summary>
/// The layout of one serialized class, as stored beside the objects that use it.
/// </summary>
internal sealed class TypeTreeNode
{
	public string Type;
	public string Name;
	public int ByteSize;
	public int MetaFlags;
	public TypeTreeNode[] Children = [];

	public bool Aligned => (MetaFlags & 0x4000) != 0;

	// Names Unity leaves out of each file's own string table, addressed by their byte offset in this list.
	static readonly string[] commonNames =
	[
		"AABB", "AnimationClip", "AnimationCurve", "AnimationState", "Array", "Base", "BitField", "bitset", "bool", "char", "ColorRGBA", "Component",
		"data", "deque", "double", "dynamic_array", "FastPropertyName", "first", "float", "Font", "GameObject", "Generic Mono", "GradientNEW", "GUID",
		"GUIStyle", "int", "list", "long long", "map", "Matrix4x4f", "MdFour", "MonoBehaviour", "MonoScript", "m_ByteSize", "m_Curve",
		"m_EditorClassIdentifier", "m_EditorHideFlags", "m_Enabled", "m_ExtensionPtr", "m_GameObject", "m_Index", "m_IsArray", "m_IsStatic", "m_MetaFlag",
		"m_Name", "m_ObjectHideFlags", "m_PrefabInternal", "m_PrefabParentObject", "m_Script", "m_StaticEditorFlags", "m_Type", "m_Version", "Object",
		"pair", "PPtr<Component>", "PPtr<GameObject>", "PPtr<Material>", "PPtr<MonoBehaviour>", "PPtr<MonoScript>", "PPtr<Object>", "PPtr<Prefab>",
		"PPtr<Sprite>", "PPtr<TextAsset>", "PPtr<Texture>", "PPtr<Texture2D>", "PPtr<Transform>", "Prefab", "Quaternionf", "Rectf", "RectInt",
		"RectOffset", "second", "set", "short", "size", "SInt16", "SInt32", "SInt64", "SInt8", "staticvector", "string", "TextAsset", "TextMesh",
		"Texture", "Texture2D", "Transform", "TypelessData", "UInt16", "UInt32", "UInt64", "UInt8", "unsigned int", "unsigned long long", "unsigned short",
		"vector", "Vector2f", "Vector3f", "Vector4f", "m_ScriptingClassIdentifier", "Gradient", "Type*", "int2_storage", "int3_storage", "BoundsInt",
		"m_CorrespondingSourceObject", "m_PrefabInstance", "m_PrefabAsset", "FileSize", "Hash128", "RenderingLayerMask", "fixed_array", "EntityId",
		"LoadableObjectId", "LoadableSceneId"
	];

	static readonly Dictionary<int, string> commonOffsets = BuildCommonOffsets();

	static Dictionary<int, string> BuildCommonOffsets()
	{
		var offsets = new Dictionary<int, string>( commonNames.Length );
		int offset = 0;
		foreach ( var name in commonNames )
		{
			offsets.Add( offset, name );
			offset += Encoding.UTF8.GetByteCount( name ) + 1;
		}
		return offsets;
	}

	/// <summary>
	/// Reads a flattened tree and returns its root.
	/// </summary>
	public static TypeTreeNode Read( ref ByteReader reader, uint fileVersion )
	{
		int count = reader.ReadInt32();
		int stringSize = reader.ReadInt32();
		int nodeSize = fileVersion >= 19 ? 32 : 24;
		var nodes = reader.ReadSpan( count * nodeSize );
		var strings = reader.ReadSpan( stringSize );

		var stack = new List<(TypeTreeNode Node, List<TypeTreeNode> Children)>();
		TypeTreeNode root = null;
		for ( int i = 0; i < count; i++ )
		{
			var entry = new ByteReader( nodes.Slice( i * nodeSize, nodeSize ) );
			entry.ReadUInt16();
			int level = entry.ReadByte();
			entry.ReadByte();
			var node = new TypeTreeNode
			{
				Type = ReadName( strings, entry.ReadUInt32() ),
				Name = ReadName( strings, entry.ReadUInt32() ),
				ByteSize = entry.ReadInt32()
			};
			entry.ReadInt32();
			node.MetaFlags = entry.ReadInt32();

			while ( stack.Count > level ) Close();
			if ( level > 0 ) stack[^1].Children.Add( node );
			else root = node;
			stack.Add( (node, []) );
		}
		while ( stack.Count > 0 ) Close();
		return root;

		void Close()
		{
			var (node, children) = stack[^1];
			if ( children.Count > 0 ) node.Children = [.. children];
			stack.RemoveAt( stack.Count - 1 );
		}
	}

	static string ReadName( ReadOnlySpan<byte> strings, uint offset )
	{
		if ( (offset & 0x80000000) != 0 )
			return commonOffsets.TryGetValue( (int)(offset & 0x7FFFFFFF), out var common ) ? common : throw new System.IO.InvalidDataException( $"Unknown common type name {offset & 0x7FFFFFFF}." );
		var text = strings[(int)offset..];
		return Encoding.UTF8.GetString( text[..text.IndexOf( (byte)0 )] );
	}
}
