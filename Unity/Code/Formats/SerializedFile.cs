using System;
using System.Collections.Generic;
using System.IO;

namespace Unity.Formats;

/// <summary>
/// A file of serialized objects. The object table and class layouts are read up front,
/// each object is read from the file when asked for. The file stays open until disposed.
/// </summary>
internal sealed class SerializedFile : IDisposable
{
	public readonly record struct ObjectInfo( long PathId, long Offset, int Size, int ClassId, int TypeIndex );

	readonly Stream stream;
	readonly TypeTreeNode[] types;
	readonly Dictionary<long, ObjectInfo> objects;

	public string UnityVersion { get; }

	/// <summary>
	/// Files this one's pointers lead to. A pointer's file id is an index into this list plus one.
	/// </summary>
	public string[] Externals { get; }

	public IReadOnlyCollection<ObjectInfo> Objects => objects.Values;

	/// <summary>
	/// The type an object is read by, with its fields: a script object's are the script's own.
	/// </summary>
	public TypeTreeNode TypeOf( ObjectInfo info ) => types[info.TypeIndex];

	public SerializedFile( Func<Stream> open )
	{
		stream = open();
		var header = new BigEndianReader( stream );
		header.ReadUInt32();
		header.ReadUInt32();
		uint version = header.ReadUInt32();
		header.ReadUInt32();
		if ( version < 22 ) throw new InvalidDataException( $"Unsupported serialized file version {version}." );
		bool bigEndian = stream.ReadByte() != 0;
		if ( bigEndian ) throw new InvalidDataException( "Big-endian serialized files are not supported." );
		header.ReadBytes( 3 );
		int metadataSize = (int)header.ReadUInt32();
		header.ReadInt64();
		long dataOffset = header.ReadInt64();
		header.ReadInt64();

		var metadata = new ByteReader( header.ReadBytes( metadataSize ) );
		UnityVersion = metadata.ReadCString();
		metadata.ReadInt32();
		bool hasTypeTrees = metadata.ReadBoolean();
		if ( !hasTypeTrees ) throw new InvalidDataException( "Serialized files without type trees are not supported." );

		types = new TypeTreeNode[metadata.ReadInt32()];
		var classIds = new int[types.Length];
		for ( int i = 0; i < types.Length; i++ )
		{
			classIds[i] = metadata.ReadInt32();
			metadata.ReadByte();
			metadata.ReadInt16();
			// Scripts carry their own id ahead of the layout hash.
			metadata.ReadSpan( classIds[i] == ClassId.MonoBehaviour ? 32 : 16 );
			types[i] = TypeTreeNode.Read( ref metadata, version );
			metadata.ReadSpan( metadata.ReadInt32() * 4 );
		}

		int objectCount = metadata.ReadInt32();
		objects = new Dictionary<long, ObjectInfo>( objectCount );
		for ( int i = 0; i < objectCount; i++ )
		{
			metadata.Align();
			long pathId = metadata.ReadInt64();
			long offset = metadata.ReadInt64() + dataOffset;
			int size = (int)metadata.ReadUInt32();
			int type = metadata.ReadInt32();
			objects[pathId] = new ObjectInfo( pathId, offset, size, classIds[type], type );
		}

		int scriptCount = metadata.ReadInt32();
		for ( int i = 0; i < scriptCount; i++ )
		{
			metadata.ReadInt32();
			metadata.Align();
			metadata.ReadInt64();
		}

		Externals = new string[metadata.ReadInt32()];
		for ( int i = 0; i < Externals.Length; i++ )
		{
			metadata.ReadCString();
			metadata.ReadSpan( 20 );
			Externals[i] = metadata.ReadCString();
		}
	}

	public bool TryFind( long pathId, out ObjectInfo info ) => objects.TryGetValue( pathId, out info );

	/// <summary>
	/// Reads every field of an object.
	/// </summary>
	public UnityStruct Read( ObjectInfo info )
	{
		var data = new byte[info.Size];
		lock ( stream )
		{
			stream.Position = info.Offset;
			stream.ReadExactly( data );
		}
		var reader = new ByteReader( data );
		return (UnityStruct)UnityStruct.Read( ref reader, types[info.TypeIndex] );
	}

	public UnityStruct Read( long pathId ) => objects.TryGetValue( pathId, out var info ) ? Read( info ) : null;

	/// <summary>
	/// Reads what a text asset holds, as the bytes it was written with: a game may keep data that isn't text in one.
	/// </summary>
	public byte[] ReadText( long pathId )
	{
		if ( !objects.TryGetValue( pathId, out var info ) || info.ClassId != ClassId.TextAsset ) return null;
		var data = new byte[info.Size];
		lock ( stream )
		{
			stream.Position = info.Offset;
			stream.ReadExactly( data );
		}

		// A name, padded to four bytes, then the text, each with its length before it.
		int name = BitConverter.ToInt32( data, 0 );
		int at = (4 + name + 3) & ~3;
		int length = BitConverter.ToInt32( data, at );
		return data.AsSpan( at + 4, length ).ToArray();
	}

	public void Dispose() => stream.Dispose();
}

/// <summary>
/// Unity's ids for the built-in classes the mount reads.
/// </summary>
internal static class ClassId
{
	public const int GameObject = 1;
	public const int Transform = 4;
	public const int Material = 21;
	public const int MeshRenderer = 23;
	public const int Texture2D = 28;
	public const int MeshFilter = 33;
	public const int Mesh = 43;
	public const int Shader = 48;
	public const int TextAsset = 49;
	public const int AnimationClip = 74;
	public const int AudioClip = 83;
	public const int Avatar = 90;
	public const int AnimatorController = 91;
	public const int Animator = 95;
	public const int TrailRenderer = 96;
	public const int Animation = 111;
	public const int MonoBehaviour = 114;
	public const int MonoScript = 115;
	public const int SkinnedMeshRenderer = 137;
	public const int AssetBundle = 142;
	public const int ParticleSystem = 198;
	public const int ParticleSystemRenderer = 199;
	public const int SpriteRenderer = 212;
	public const int Sprite = 213;
	public const int AnimatorOverrideController = 221;
	public const int RectTransform = 224;
	public const int CanvasGroup = 225;
	public const int SpriteAtlas = 687078895;
}
