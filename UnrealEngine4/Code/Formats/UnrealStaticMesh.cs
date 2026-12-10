using System;
using System.IO;

namespace UnrealEngine4.Formats;

/// <summary>
/// A static mesh's cooked render data: each level of detail's vertices, split into one section
/// per material. Positions are in Unreal's centimetres, with its axes.
/// </summary>
internal sealed class UnrealStaticMesh
{
	internal readonly record struct Section( int Material, int FirstIndex, int Triangles, bool Collides );

	internal sealed class Lod
	{
		public Section[] Sections;
		public Vector3[] Positions;
		public Vector3[] Normals;

		/// <summary>
		/// The tangent, with the bitangent's sign in W.
		/// </summary>
		public Vector4[] Tangents;

		/// <summary>
		/// One array per texture coordinate channel.
		/// </summary>
		public Vector2[][] TexCoords;

		/// <summary>
		/// Null when the mesh has no vertex colours.
		/// </summary>
		public Color32[] Colors;
		public int[] Indices;
	}

	public UnrealProperties Properties { get; }
	public Lod[] Lods { get; }
	public UnrealObject BodySetup { get; }
	public Vector3 Origin { get; }
	public Vector3 Extent { get; }
	public float Radius { get; }

	/// <summary>
	/// The share of the screen's height each level of detail is drawn up to.
	/// </summary>
	public float[] ScreenSizes { get; } = new float[8];

	public UnrealStaticMesh( UnrealExport export )
	{
		var reader = export.Open();
		Properties = UnrealProperties.Read( reader );
		if ( reader.ReadBool32() ) reader.Skip( 16 ); // Object GUID
		reader.Skip( 2 ); // Strip flags
		if ( !reader.ReadBool32() ) throw new InvalidDataException( "The static mesh isn't cooked." );
		BodySetup = reader.ReadObject();
		reader.Skip( 4 + 16 ); // Navigation collision, lighting GUID
		reader.Skip( reader.ReadInt32() * 4 ); // Sockets

		Lods = new Lod[reader.ReadInt32()];
		for ( int i = 0; i < Lods.Length; i++ ) Lods[i] = ReadLod( reader );

		// The distance field of each level of detail.
		reader.Skip( 2 );
		for ( int i = 0; i < Lods.Length; i++ )
		{
			if ( !reader.ReadBool32() ) continue;
			reader.Skip( reader.ReadInt32() ); // Compressed volume
			reader.Skip( 12 + 25 + 8 + 12 ); // Size, bounds, distance range, flags
		}

		Origin = ReadVector( reader );
		Extent = ReadVector( reader );
		Radius = reader.ReadSingle();
		reader.Skip( 4 ); // Shared static lighting
		for ( int i = 0; i < ScreenSizes.Length; i++ ) ScreenSizes[i] = reader.ReadSingle();
	}

	internal static Vector3 ReadVector( UnrealReader reader ) => new( reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle() );

	static Lod ReadLod( UnrealReader reader )
	{
		var lod = new Lod();
		reader.Skip( 1 );
		int classStrip = reader.ReadByte();
		lod.Sections = new Section[reader.ReadInt32()];
		for ( int i = 0; i < lod.Sections.Length; i++ )
		{
			int material = reader.ReadInt32();
			int first = reader.ReadInt32();
			int triangles = reader.ReadInt32();
			reader.Skip( 8 ); // Vertex range
			bool collides = reader.ReadBool32();
			reader.Skip( 4 ); // Casts shadows
			lod.Sections[i] = new Section( material, first, triangles, collides );
		}
		reader.Skip( 4 ); // Maximum deviation

		reader.Skip( 8 ); // Stride, count
		lod.Positions = reader.ReadBulkArray<Vector3>();

		(lod.Normals, lod.Tangents, lod.TexCoords) = ReadVertices( reader );

		lod.Colors = ReadColors( reader );

		lod.Indices = ReadIndices( reader );
		ReadIndices( reader ); // Reversed
		ReadIndices( reader ); // Depth only
		ReadIndices( reader ); // Reversed depth only
		if ( (classStrip & 1) == 0 ) ReadIndices( reader ); // Adjacency

		// Samplers for spawning particles over the surface: one per section, then one for the whole.
		for ( int i = 0; i <= lod.Sections.Length; i++ )
		{
			reader.Skip( reader.ReadInt32() * 4 );
			reader.Skip( reader.ReadInt32() * 4 );
			reader.Skip( 4 );
		}
		return lod;
	}

	/// <summary>
	/// A vertex buffer's normals, tangents and texture coordinates, one array of those per channel.
	/// </summary>
	internal static (Vector3[] Normals, Vector4[] Tangents, Vector2[][] TexCoords) ReadVertices( UnrealReader reader )
	{
		reader.Skip( 2 );
		int channels = reader.ReadInt32();
		int count = reader.ReadInt32();
		bool fullUvs = reader.ReadBool32();
		bool fullTangents = reader.ReadBool32();
		var normals = new Vector3[count];
		var tangents = new Vector4[count];
		reader.Skip( 8 );
		for ( int i = 0; i < count; i++ )
		{
			Vector4 tangent, normal;
			if ( fullTangents )
			{
				tangent = new Vector4( reader.ReadInt16(), reader.ReadInt16(), reader.ReadInt16(), reader.ReadInt16() ) / 32767f;
				normal = new Vector4( reader.ReadInt16(), reader.ReadInt16(), reader.ReadInt16(), reader.ReadInt16() ) / 32767f;
			}
			else
			{
				tangent = Unpack( reader.ReadUInt32() );
				normal = Unpack( reader.ReadUInt32() );
			}
			normals[i] = new Vector3( normal.x, normal.y, normal.z );
			// The normal's W holds the sign of the bitangent.
			tangents[i] = new Vector4( tangent.x, tangent.y, tangent.z, normal.w < 0 ? -1 : 1 );
		}

		var texCoords = new Vector2[channels][];
		for ( int c = 0; c < channels; c++ ) texCoords[c] = new Vector2[count];
		reader.Skip( 8 );
		for ( int i = 0; i < count; i++ )
			for ( int c = 0; c < channels; c++ )
				texCoords[c][i] = fullUvs ? new Vector2( reader.ReadSingle(), reader.ReadSingle() ) : new Vector2( Half( reader.ReadUInt16() ), Half( reader.ReadUInt16() ) );
		return (normals, tangents, texCoords);
	}

	/// <summary>
	/// A colour buffer's colours, or null if it holds none.
	/// </summary>
	internal static Color32[] ReadColors( UnrealReader reader )
	{
		reader.Skip( 2 + 4 );
		if ( reader.ReadInt32() == 0 ) return null;
		var packed = reader.ReadBulkArray<uint>();
		var colors = new Color32[packed.Length];
		// Stored blue first.
		for ( int i = 0; i < packed.Length; i++ ) colors[i] = new Color32( (byte)(packed[i] >> 16), (byte)(packed[i] >> 8), (byte)packed[i], (byte)(packed[i] >> 24) );
		return colors;
	}

	static int[] ReadIndices( UnrealReader reader )
	{
		bool wide = reader.ReadBool32();
		reader.Skip( 4 ); // Element size: bytes
		int bytes = reader.ReadInt32();
		if ( wide ) return reader.ReadArray<int>( bytes / 4 );
		var narrow = reader.ReadArray<ushort>( bytes / 2 );
		return Array.ConvertAll( narrow, i => (int)i );
	}

	/// <summary>
	/// A vector packed into four bytes, each mapping 0..255 onto -1..1.
	/// </summary>
	internal static Vector4 Unpack( uint packed ) => new Vector4( packed & 255, (packed >> 8) & 255, (packed >> 16) & 255, packed >> 24 ) / 127.5f - new Vector4( 1, 1, 1, 1 );

	internal static float Half( ushort bits )
	{
		int exponent = (bits >> 10) & 31, mantissa = bits & 1023;
		float value = exponent == 0 ? mantissa * MathF.Pow( 2, -24 ) : exponent == 31 ? (mantissa == 0 ? float.PositiveInfinity : float.NaN) : (1 + mantissa / 1024f) * MathF.Pow( 2, exponent - 15 );
		return (bits & 0x8000) != 0 ? -value : value;
	}
}
