using System;
using System.Buffers.Binary;
using System.IO;
using Matrix4x4 = System.Numerics.Matrix4x4;

namespace Unity.Formats;

/// <summary>
/// A mesh's vertices and triangles, in Unity's space.
/// </summary>
internal sealed class UnityMesh
{
	public readonly record struct SubMesh( int FirstIndex, int IndexCount, int BaseVertex );

	public string Name;
	public int VertexCount;
	public Vector3[] Positions;
	public Vector3[] Normals;
	public Vector2[] TexCoords;
	public Vector4[] Colors;

	/// <summary>
	/// Four bone indices and weights for each vertex, or null if the mesh isn't skinned.
	/// </summary>
	public int[] BoneIndices;
	public float[] BoneWeights;

	public int[] Indices;
	public SubMesh[] SubMeshes;

	/// <summary>
	/// For each bone, the transform from the mesh's space to the bone's. Row vectors.
	/// </summary>
	public Matrix4x4[] BindPoses;

	// The file Unity keeps the meshes it builds in under, and where its square and its floor are in it.
	const string BuiltInFile = "unity default resources";
	const long BuiltInQuad = 10210, BuiltInPlane = 10209;

	// Half the width of Unity's square, and of its floor.
	const float HalfQuad = 0.5f, HalfPlane = 5;

	/// <summary>
	/// One of the meshes Unity builds in, which no bundle holds: its square, upright and facing back along Z, or
	/// its floor, lying flat and facing up. Null if the pointer isn't to one of them.
	/// </summary>
	public static UnityMesh BuiltIn( UnityAsset holder, ObjectPointer pointer )
	{
		var externals = holder.File.Data.Externals;
		if ( pointer.FileId <= 0 || pointer.FileId > externals.Length ) return null;
		if ( !externals[pointer.FileId - 1].Contains( BuiltInFile, StringComparison.OrdinalIgnoreCase ) ) return null;
		bool flat = pointer.PathId == BuiltInPlane;
		if ( !flat && pointer.PathId != BuiltInQuad ) return null;

		float half = flat ? HalfPlane : HalfQuad;
		var normal = flat ? new Vector3( 0, 1, 0 ) : new Vector3( 0, 0, -1 );
		var mesh = new UnityMesh
		{
			Name = flat ? "Plane" : "Quad",
			VertexCount = 4,
			Positions = new Vector3[4],
			Normals = [normal, normal, normal, normal],
			TexCoords = [new( 0, 0 ), new( 1, 0 ), new( 0, 1 ), new( 1, 1 )],
			Indices = flat ? [0, 2, 1, 2, 3, 1] : [0, 3, 1, 3, 0, 2],
			SubMeshes = [new( 0, 6, 0 )]
		};
		for ( int i = 0; i < 4; i++ )
		{
			float across = (i % 2 == 0 ? -half : half), along = (i < 2 ? -half : half);
			mesh.Positions[i] = flat ? new Vector3( across, 0, along ) : new Vector3( across, along, 0 );
		}
		return mesh;
	}

	// Vertex channels, in the order Unity lists them.
	const int Position = 0, Normal = 1, Color = 3, TexCoord0 = 4, BlendWeight = 12, BlendIndices = 13;

	readonly record struct Channel( int Stream, int Offset, int Format, int Dimension );

	public static UnityMesh Read( UnityAsset asset )
	{
		var data = asset.Read();
		var vertexData = data.Struct( "m_VertexData" );
		var mesh = new UnityMesh { Name = data.String( "m_Name" ), VertexCount = vertexData.Int( "m_VertexCount" ) };
		if ( data.Int( "m_MeshCompression" ) != 0 ) throw new NotSupportedException( "Compressed meshes are not supported." );

		var buffer = vertexData.Array<byte>( "m_DataSize" );
		var stream = data.Struct( "m_StreamData" );
		if ( stream?.String( "path" ) is { Length: > 0 } path )
			buffer = asset.File.Content.ReadResource( path, stream.Long( "offset" ), stream.Int( "size" ) );

		ReadVertices( mesh, vertexData, buffer );

		if ( mesh.Positions is null ) throw new InvalidDataException( "Mesh has no positions." );
		if ( mesh.BoneIndices is not null && mesh.BoneWeights is null )
		{
			// A single bone index for each vertex carries all of its weight.
			mesh.BoneWeights = new float[mesh.VertexCount * 4];
			for ( int v = 0; v < mesh.VertexCount; v++ ) mesh.BoneWeights[v * 4] = 1;
		}

		var indexBuffer = data.Array<byte>( "m_IndexBuffer" );
		bool wide = data.Int( "m_IndexFormat" ) == 1;
		int indexSize = wide ? 4 : 2;
		mesh.Indices = new int[indexBuffer.Length / indexSize];
		for ( int i = 0; i < mesh.Indices.Length; i++ )
			mesh.Indices[i] = wide ? BinaryPrimitives.ReadInt32LittleEndian( indexBuffer.AsSpan( i * 4 ) ) : BinaryPrimitives.ReadUInt16LittleEndian( indexBuffer.AsSpan( i * 2 ) );

		var subMeshes = data.Array( "m_SubMeshes" );
		mesh.SubMeshes = new SubMesh[subMeshes.Length];
		for ( int i = 0; i < subMeshes.Length; i++ )
		{
			var subMesh = (UnityStruct)subMeshes[i];
			if ( subMesh.Int( "topology" ) != 0 ) throw new NotSupportedException( "Only triangle meshes are supported." );
			int firstIndex = subMesh.Int( "firstByte" ) / indexSize, count = subMesh.Int( "indexCount" );
			if ( firstIndex < 0 || count < 0 || firstIndex + count > mesh.Indices.Length ) throw new InvalidDataException( "Submesh exceeds the index buffer." );
			mesh.SubMeshes[i] = new( firstIndex, count, subMesh.Int( "baseVertex" ) );
		}

		var bindPoses = data.Array( "m_BindPose" );
		mesh.BindPoses = new Matrix4x4[bindPoses.Length];
		for ( int i = 0; i < bindPoses.Length; i++ ) mesh.BindPoses[i] = ReadMatrix( (UnityStruct)bindPoses[i] );
		return mesh;
	}

	/// <summary>
	/// Reads the vertex channels the mount uses out of a vertex buffer.
	/// </summary>
	public static void ReadVertices( UnityMesh mesh, UnityStruct vertexData, byte[] buffer )
	{
		var entries = vertexData.Array( "m_Channels" );
		var channels = new Channel[entries.Length];
		Span<int> strides = stackalloc int[8];
		strides.Clear();
		for ( int i = 0; i < channels.Length; i++ )
		{
			var entry = (UnityStruct)entries[i];
			var channel = channels[i] = new( entry.Int( "stream" ), entry.Int( "offset" ), entry.Int( "format" ), entry.Int( "dimension" ) & 0xF );
			if ( channel.Dimension == 0 ) continue;
			if ( channel.Stream >= strides.Length ) throw new InvalidDataException( "Invalid vertex stream." );
			strides[channel.Stream] += FormatSize( channel.Format ) * channel.Dimension;
		}

		// Each stream starts on a 16-byte boundary after the one before it.
		Span<int> starts = stackalloc int[8];
		int offset = 0;
		for ( int i = 0; i < starts.Length; i++ )
		{
			starts[i] = offset;
			offset = (offset + strides[i] * mesh.VertexCount + 15) & ~15;
		}

		Span<float> values = stackalloc float[4];
		for ( int c = 0; c < channels.Length; c++ )
		{
			var channel = channels[c];
			if ( channel.Dimension == 0 ) continue;
			bool wanted = c is Position or Normal or Color or TexCoord0 or BlendWeight or BlendIndices;
			if ( !wanted ) continue;

			int stride = strides[channel.Stream];
			int first = starts[channel.Stream] + channel.Offset;
			int size = FormatSize( channel.Format );
			if ( mesh.VertexCount > 0 && first + stride * (mesh.VertexCount - 1) + size * channel.Dimension > buffer.Length )
				throw new InvalidDataException( "Vertex channel exceeds its buffer." );

			switch ( c )
			{
				case Position: mesh.Positions = new Vector3[mesh.VertexCount]; break;
				case Normal: mesh.Normals = new Vector3[mesh.VertexCount]; break;
				case Color: mesh.Colors = new Vector4[mesh.VertexCount]; break;
				case TexCoord0: mesh.TexCoords = new Vector2[mesh.VertexCount]; break;
				case BlendWeight: mesh.BoneWeights = new float[mesh.VertexCount * 4]; break;
				case BlendIndices: mesh.BoneIndices = new int[mesh.VertexCount * 4]; break;
			}

			for ( int v = 0; v < mesh.VertexCount; v++ )
			{
				var source = buffer.AsSpan( first + stride * v );
				values.Clear();
				for ( int d = 0; d < channel.Dimension && d < 4; d++ ) values[d] = ReadValue( source[(d * size)..], channel.Format );
				switch ( c )
				{
					case Position: mesh.Positions[v] = new( values[0], values[1], values[2] ); break;
					case Normal: mesh.Normals[v] = new( values[0], values[1], values[2] ); break;
					case Color: mesh.Colors[v] = new( values[0], values[1], values[2], channel.Dimension > 3 ? values[3] : 1 ); break;
					case TexCoord0: mesh.TexCoords[v] = new( values[0], values[1] ); break;
					case BlendWeight: values.CopyTo( mesh.BoneWeights.AsSpan( v * 4 ) ); break;
					case BlendIndices:
						for ( int d = 0; d < 4; d++ ) mesh.BoneIndices[v * 4 + d] = (int)values[d];
						break;
				}
			}
		}
	}

	/// <summary>
	/// Unity writes matrices for column vectors. This returns the same transform for row vectors.
	/// </summary>
	public static Matrix4x4 ReadMatrix( UnityStruct m ) => new(
		m.Float( "e00" ), m.Float( "e10" ), m.Float( "e20" ), m.Float( "e30" ),
		m.Float( "e01" ), m.Float( "e11" ), m.Float( "e21" ), m.Float( "e31" ),
		m.Float( "e02" ), m.Float( "e12" ), m.Float( "e22" ), m.Float( "e32" ),
		m.Float( "e03" ), m.Float( "e13" ), m.Float( "e23" ), m.Float( "e33" ) );

	static int FormatSize( int format ) => format switch
	{
		0 or 10 or 11 => 4,
		1 or 4 or 5 or 8 or 9 => 2,
		2 or 3 or 6 or 7 => 1,
		_ => throw new NotSupportedException( $"Unknown vertex format {format}." )
	};

	static float ReadValue( ReadOnlySpan<byte> data, int format ) => format switch
	{
		0 => BinaryPrimitives.ReadSingleLittleEndian( data ),
		1 => (float)BinaryPrimitives.ReadHalfLittleEndian( data ),
		2 => data[0] / 255f,
		3 => Math.Max( (sbyte)data[0] / 127f, -1f ),
		4 => BinaryPrimitives.ReadUInt16LittleEndian( data ) / 65535f,
		5 => Math.Max( BinaryPrimitives.ReadInt16LittleEndian( data ) / 32767f, -1f ),
		6 => data[0],
		7 => (sbyte)data[0],
		8 => BinaryPrimitives.ReadUInt16LittleEndian( data ),
		9 => BinaryPrimitives.ReadInt16LittleEndian( data ),
		10 => BinaryPrimitives.ReadUInt32LittleEndian( data ),
		11 => BinaryPrimitives.ReadInt32LittleEndian( data ),
		_ => throw new NotSupportedException( $"Unknown vertex format {format}." )
	};
}
