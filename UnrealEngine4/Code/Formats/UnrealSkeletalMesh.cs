using System;
using System.IO;

namespace UnrealEngine4.Formats;

/// <summary>
/// A skeletal mesh's cooked render data: its bones as they rest, and each level of detail's
/// skinned vertices. Positions are in Unreal's centimetres, with its axes.
/// </summary>
internal sealed class UnrealSkeletalMesh
{
	/// <summary>
	/// A bone as it rests, relative to its parent. The root's parent is -1.
	/// </summary>
	internal readonly record struct Bone( string Name, int Parent, Vector4 Rotation, Vector3 Position, Vector3 Scale );

	internal readonly record struct Slot( UnrealObject Material, string Name );

	/// <summary>
	/// A run of triangles drawn with one material. Its vertices name bones by their place in BoneMap.
	/// </summary>
	internal readonly record struct Section( int Material, int FirstIndex, int Triangles, int FirstVertex, int Vertices, ushort[] BoneMap, bool Disabled );

	internal sealed class Lod
	{
		public Section[] Sections;
		public int[] Indices;
		public Vector3[] Positions;
		public Vector3[] Normals;
		public Vector4[] Tangents;
		public Vector2[][] TexCoords;

		/// <summary>
		/// Null when the mesh has no vertex colours.
		/// </summary>
		public Color32[] Colors;

		/// <summary>
		/// How many bones move each vertex at most: four or eight.
		/// </summary>
		public int Influences;

		/// <summary>
		/// For each vertex, Influences places in its section's BoneMap, then in BoneWeights as many weights of 255.
		/// </summary>
		public byte[] BoneIndices, BoneWeights;
	}

	public UnrealProperties Properties { get; }
	public Vector3 Origin { get; }
	public Vector3 Extent { get; }
	public float Radius { get; }
	public Slot[] Materials { get; }
	public Bone[] Bones { get; }
	public Lod[] Lods { get; } = [];

	public UnrealSkeletalMesh( UnrealExport export )
	{
		var reader = export.Open();
		Properties = UnrealProperties.Read( reader );
		if ( reader.ReadBool32() ) reader.Skip( 16 ); // Object GUID
		reader.Skip( 2 ); // Strip flags
		Origin = UnrealStaticMesh.ReadVector( reader );
		Extent = UnrealStaticMesh.ReadVector( reader );
		Radius = reader.ReadSingle();

		Materials = new Slot[reader.ReadInt32()];
		for ( int i = 0; i < Materials.Length; i++ )
		{
			Materials[i] = new Slot( reader.ReadObject(), reader.ReadName() );
			reader.Skip( 8 + 16 ); // Texture streaming densities
		}

		Bones = ReadBones( reader );

		if ( !reader.ReadBool32() ) return; // Not cooked
		bool colored = Properties.Bool( "bHasVertexColors" );
		Lods = new Lod[reader.ReadInt32()];
		for ( int i = 0; i < Lods.Length; i++ ) Lods[i] = ReadLod( reader, colored );
	}

	/// <summary>
	/// A reference skeleton: each bone's name and parent, then where each rests, then an index of the names.
	/// </summary>
	internal static Bone[] ReadBones( UnrealReader reader )
	{
		var bones = new Bone[reader.ReadInt32()];
		for ( int i = 0; i < bones.Length; i++ ) bones[i] = new Bone( reader.ReadName(), reader.ReadInt32(), default, default, default );
		if ( reader.ReadInt32() != bones.Length ) throw new InvalidDataException( "The skeleton's poses don't match its bones." );
		for ( int i = 0; i < bones.Length; i++ )
		{
			var rotation = new Vector4( reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle() );
			bones[i] = bones[i] with { Rotation = rotation, Position = UnrealStaticMesh.ReadVector( reader ), Scale = UnrealStaticMesh.ReadVector( reader ) };
		}
		reader.Skip( reader.ReadInt32() * 12 ); // Names to indices
		return bones;
	}

	static Lod ReadLod( UnrealReader reader, bool colored )
	{
		var lod = new Lod();
		int strip = reader.ReadByte();
		int classStrip = reader.ReadByte();
		lod.Sections = new Section[reader.ReadInt32()];
		bool cloth = false;
		for ( int i = 0; i < lod.Sections.Length; i++ )
		{
			reader.Skip( 2 ); // Strip flags
			int material = reader.ReadInt16();
			int first = reader.ReadInt32();
			int triangles = reader.ReadInt32();
			reader.Skip( 4 + 4 ); // Recomputes tangents, casts shadows
			int firstVertex = reader.ReadInt32();
			reader.Skip( reader.ReadInt32() * 64 ); // Cloth mapping
			var boneMap = reader.ReadArray<ushort>( reader.ReadInt32() );
			int vertices = reader.ReadInt32();
			reader.Skip( 4 ); // Most influences
			cloth |= reader.ReadInt16() >= 0;
			reader.Skip( 16 + 4 ); // Clothing asset
			reader.Skip( reader.ReadInt32() * 4 ); // Vertices that share a place
			reader.Skip( reader.ReadInt32() * 8 );
			bool disabled = reader.ReadBool32();
			lod.Sections[i] = new Section( material, first, triangles, firstVertex, vertices, boneMap, disabled );
		}

		lod.Indices = ReadIndices( reader );
		reader.Skip( reader.ReadInt32() * 2 ); // Active bones
		reader.Skip( reader.ReadInt32() * 2 ); // Required bones
		if ( (strip & 2) != 0 || (classStrip & 2) != 0 ) return lod; // Stripped of its vertices

		reader.Skip( 8 ); // Stride, count
		lod.Positions = reader.ReadBulkArray<Vector3>();
		(lod.Normals, lod.Tangents, lod.TexCoords) = UnrealStaticMesh.ReadVertices( reader );

		reader.Skip( 2 ); // Strip flags
		lod.Influences = reader.ReadBool32() ? 8 : 4;
		int count = reader.ReadInt32();
		if ( reader.ReadInt32() != lod.Influences * 2 && count > 0 ) throw new InvalidDataException( "Unexpected skin weight size." );
		if ( reader.ReadInt32() != count ) throw new InvalidDataException( "The skin weights don't match the vertices." );
		lod.BoneIndices = new byte[count * lod.Influences];
		lod.BoneWeights = new byte[count * lod.Influences];
		for ( int i = 0; i < count; i++ )
		{
			reader.ReadSpan( lod.Influences ).CopyTo( lod.BoneIndices.AsSpan( i * lod.Influences ) );
			reader.ReadSpan( lod.Influences ).CopyTo( lod.BoneWeights.AsSpan( i * lod.Influences ) );
		}

		if ( colored ) lod.Colors = UnrealStaticMesh.ReadColors( reader );
		if ( (classStrip & 1) == 0 ) ReadIndices( reader ); // Adjacency
		if ( cloth )
		{
			reader.Skip( 2 ); // Strip flags
			int stride = reader.ReadInt32();
			reader.Skip( stride * reader.ReadInt32() );
			reader.Skip( reader.ReadInt32() * 8 ); // Where each section's cloth vertices start
		}
		return lod;
	}

	static int[] ReadIndices( UnrealReader reader )
	{
		int size = reader.ReadByte();
		if ( size == 2 ) return Array.ConvertAll( reader.ReadBulkArray<ushort>(), i => (int)i );
		return reader.ReadBulkArray<int>();
	}
}
