using Cyberpunk2077.Red;
using System.Buffers.Binary;

namespace Cyberpunk2077;

/// <summary>
/// Decodes one render chunk of a <c>rendRenderMeshBlob</c> into engine vertices and triangles.
/// </summary>
/// <remarks>
/// The render buffer holds, per chunk, one vertex block per stream (at <c>byteOffsets[stream]</c>, stride
/// <c>slotStrides[stream]</c>), then all index data from <c>indexBufferOffset</c> with each chunk at its
/// <c>teOffset</c>. Elements are packed in layout order within their stream; the list ends at PS_Invalid.
/// Formats seen in game data: positions PT_Short4N scaled by the blob's quantization; normals and tangents
/// PT_Dec4 (unsigned 10:10:10:2, tangent W bit-pair = bitangent sign); UVs PT_Float16_2; colors PT_Color.
/// Triangles are stored clockwise seen from the front; s&amp;box wants counter-clockwise, so they're flipped.
/// </remarks>
internal static class RenderMeshDecoder
{
	static readonly Dictionary<string, int> ElementSizes = new()
	{
		["PT_Float1"] = 4, ["PT_Float2"] = 8, ["PT_Float3"] = 12, ["PT_Float4"] = 16,
		["PT_Float16_2"] = 4, ["PT_Float16_4"] = 8,
		["PT_UShort1"] = 2, ["PT_UShort2"] = 4, ["PT_UShort4"] = 8, ["PT_UShort4N"] = 8,
		["PT_Short1"] = 2, ["PT_Short2"] = 4, ["PT_Short4"] = 8, ["PT_Short4N"] = 8,
		["PT_UInt1"] = 4, ["PT_UInt2"] = 8, ["PT_UInt3"] = 12, ["PT_UInt4"] = 16,
		["PT_Int1"] = 4, ["PT_Int2"] = 8, ["PT_Int3"] = 12, ["PT_Int4"] = 16,
		["PT_Color"] = 4, ["PT_UByte1"] = 1, ["PT_UByte1F"] = 1, ["PT_UByte4"] = 4, ["PT_UByte4N"] = 4, ["PT_Byte4N"] = 4,
		["PT_Dec4"] = 4,
	};

	public readonly record struct Quantization( Vector3 Scale, Vector3 Offset );

	/// <summary>
	/// <see cref="Weights"/>: each vertex's bone influences when asked for, else null.
	/// </summary>
	public readonly record struct Geometry( Vertex[] Vertices, int[] Indices, BBox Bounds, BoneWeights[] Weights = null );

	/// <summary>
	/// A vertex's four strongest bone influences: indices into the mesh's bones, weights summing to 255.
	/// </summary>
	public readonly record struct BoneWeights( Color32 Bones, Color32 Weights );

	/// <summary>
	/// One element of the vertex layout, located in the render buffer.
	/// </summary>
	readonly record struct Element( string Type, int Start, int Stride );

	/// <param name="skin">When set, vertices are skinned to these per-bone transforms before anything else (bended meshes).</param>
	/// <param name="weights">Return the vertices' bone influences, for meshes that stay skinned.</param>
	public static Geometry Decode( RedObject header, RedObject chunk, byte[] buffer, Quantization quantization, RedMatrix[] skin = null, bool weights = false )
	{
		var vertexCount = (int)chunk.Integer( "numVertices" );
		var indexCount = (int)chunk.Integer( "numIndices" );
		if ( vertexCount <= 0 || indexCount <= 0 || indexCount % 3 != 0 )
			throw new InvalidDataException( $"Render chunk has {vertexCount} vertices and {indexCount} indices." );

		var elements = ReadLayout( chunk, buffer.Length, vertexCount );
		if ( !elements.TryGetValue( ("PS_Position", 0), out var position ) ) throw new InvalidDataException( "Render chunk has no positions." );

		var redPositions = ReadPositions( buffer, position, vertexCount, quantization );
		var normals = elements.TryGetValue( ("PS_Normal", 0), out var normal ) ? ReadDirections( buffer, normal, vertexCount ) : null;
		var tangents = elements.TryGetValue( ("PS_Tangent", 0), out var tangent ) ? ReadDirections( buffer, tangent, vertexCount ) : null;
		var uv0 = elements.TryGetValue( ("PS_TexCoord", 0), out var texCoord0 ) ? ReadTexCoords( buffer, texCoord0, vertexCount ) : null;
		var uv1 = elements.TryGetValue( ("PS_TexCoord", 1), out var texCoord1 ) ? ReadTexCoords( buffer, texCoord1, vertexCount ) : null;
		var colors = elements.TryGetValue( ("PS_Color", 0), out var color ) ? ReadColors( buffer, color, vertexCount ) : null;

		// Terrain chunks carry positions only: texture them across the quantization box, which is the tile.
		uv0 ??= PlanarTexCoords( redPositions, quantization );

		if ( skin is not null ) Skin( buffer, elements, vertexCount, skin, redPositions, normals, tangents );
		var boneWeights = weights ? ReadWeights( buffer, elements, vertexCount ) : null;

		var indices = ReadIndices( header, chunk, buffer, indexCount, vertexCount );

		var vertices = new Vertex[vertexCount];
		for ( var i = 0; i < vertexCount; i++ )
		{
			vertices[i] = new Vertex
			{
				Position = RedSpace.Position( redPositions[i] ),
				Normal = normals is null ? default : RedSpace.Direction( normals[i].x, normals[i].y, normals[i].z ).Normal,
				Tangent = tangents is null ? default : new Vector4( RedSpace.Direction( tangents[i].x, tangents[i].y, tangents[i].z ).Normal, tangents[i].w ),
				TexCoord0 = new Vector4( uv0[i].x, uv0[i].y, 0, 0 ),
				TexCoord1 = uv1 is null ? default : new Vector4( uv1[i].x, uv1[i].y, 0, 0 ),
				Color = colors?[i] ?? Color32.White,
			};
		}

		if ( normals is null ) GenerateNormals( vertices, indices );
		if ( tangents is null ) GenerateTangents( vertices, indices );

		return new Geometry( vertices, indices, BBox.FromPoints( vertices.Select( v => v.Position ) ), boneWeights );
	}

	/// <summary>
	/// Linear blend skinning in game space: up to two sets of four bone indices (PT_UByte4) and weights (PT_UByte4N).
	/// Weights are renormalized, their 8-bit rounding leaves sums a little under one.
	/// </summary>
	static void Skin( byte[] buffer, Dictionary<(string Usage, long Index), Element> elements, int count, RedMatrix[] skin, Vector3[] positions, Vector4[] normals, Vector4[] tangents )
	{
		var sets = SkinSets( elements );

		for ( var i = 0; i < count; i++ )
		{
			var position = Vector3.Zero;
			var normal = Vector3.Zero;
			var tangent = Vector3.Zero;
			var total = 0f;

			foreach ( var (indices, weights) in sets )
			{
				var bones = buffer.AsSpan( indices.Start + i * indices.Stride, 4 );
				var amounts = buffer.AsSpan( weights.Start + i * weights.Stride, 4 );
				for ( var k = 0; k < 4; k++ )
				{
					if ( amounts[k] == 0 ) continue;
					if ( bones[k] >= skin.Length ) throw new InvalidDataException( $"Vertex is skinned to bone {bones[k]} of {skin.Length}." );

					var weight = amounts[k] / 255f;
					var bone = skin[bones[k]];
					position += bone.TransformPoint( positions[i] ) * weight;
					if ( normals is not null ) normal += bone.TransformDirection( Xyz( normals[i] ) ) * weight;
					if ( tangents is not null ) tangent += bone.TransformDirection( Xyz( tangents[i] ) ) * weight;
					total += weight;
				}
			}

			if ( total <= 0 ) continue;

			positions[i] = position / total;
			if ( normals is not null ) normals[i] = new Vector4( normal.Normal, normals[i].w );
			if ( tangents is not null ) tangents[i] = new Vector4( tangent.Normal, tangents[i].w );
		}
	}

	/// <summary>
	/// The skinning streams: up to two sets of four bone indices (PT_UByte4) and weights (PT_UByte4N). None for a
	/// rigid chunk of a skinned mesh (weapon ironsights have some): it stays as modeled, bound to the mesh's first bone.
	/// </summary>
	static List<(Element Indices, Element Weights)> SkinSets( Dictionary<(string Usage, long Index), Element> elements )
	{
		var sets = new List<(Element Indices, Element Weights)>();
		for ( var set = 0; set < 2; set++ )
		{
			if ( !elements.TryGetValue( ("PS_SkinIndices", set), out var indices ) || !elements.TryGetValue( ("PS_SkinWeights", set), out var weights ) ) break;
			if ( indices.Type != "PT_UByte4" || weights.Type != "PT_UByte4N" ) throw new NotSupportedException( $"Skinning in {indices.Type}/{weights.Type} isn't supported." );
			sets.Add( (indices, weights) );
		}

		return sets;
	}

	/// <summary>
	/// Each vertex's four strongest influences of up to eight, renormalized, since engine vertices take four.
	/// </summary>
	static BoneWeights[] ReadWeights( byte[] buffer, Dictionary<(string Usage, long Index), Element> elements, int count )
	{
		var sets = SkinSets( elements );
		var result = new BoneWeights[count];
		var bones = new byte[8];
		var amounts = new byte[8];

		for ( var i = 0; i < count; i++ )
		{
			// Insertion by weight, strongest first
			var n = 0;
			foreach ( var (indices, weights) in sets )
			{
				for ( var k = 0; k < 4; k++ )
				{
					var weight = buffer[weights.Start + i * weights.Stride + k];
					if ( weight == 0 ) continue;

					var at = n++;
					for ( ; at > 0 && amounts[at - 1] < weight; at-- )
						(bones[at], amounts[at]) = (bones[at - 1], amounts[at - 1]);

					(bones[at], amounts[at]) = (buffer[indices.Start + i * indices.Stride + k], weight);
				}
			}

			n = Math.Min( n, 4 );
			var total = 0;
			for ( var k = 0; k < n; k++ ) total += amounts[k];

			var assigned = 0;
			for ( var k = 0; k < 4; k++ )
			{
				if ( k >= n ) (bones[k], amounts[k]) = (0, 0);
				else amounts[k] = (byte)(k == n - 1 ? 255 - assigned : amounts[k] * 255 / total);
				assigned += amounts[k];
			}

			if ( n == 0 ) amounts[0] = 255;
			result[i] = new BoneWeights( new Color32( bones[0], bones[1], bones[2], bones[3] ), new Color32( amounts[0], amounts[1], amounts[2], amounts[3] ) );
		}

		return result;
	}

	static Vector3 Xyz( Vector4 v ) => new( v.x, v.y, v.z );

	static Dictionary<(string Usage, long Index), Element> ReadLayout( RedObject chunk, int bufferLength, int vertexCount )
	{
		var vertexChunk = chunk.Object( "chunkVertices" ) ?? throw new InvalidDataException( "Render chunk has no vertex data." );
		var layout = vertexChunk.Object( "vertexLayout" ) ?? throw new InvalidDataException( "Render chunk has no vertex layout." );
		var strides = layout.Array( "slotStrides" ).Select( ToInt ).ToArray();
		var streamOffsets = vertexChunk.Array( "byteOffsets" ).Select( ToInt ).ToArray();
		var cursors = new int[strides.Length];
		var elements = new Dictionary<(string, long), Element>();

		foreach ( var element in layout.Objects( "elements" ) )
		{
			// Enum fields are omitted when they hold their first enumerator.
			var usage = element.String( "usage" ) ?? "PS_SysPosition";
			var type = element.String( "type" ) ?? "PT_Float1";
			if ( usage == "PS_Invalid" || type == "PT_Invalid" ) break;
			if ( (element.String( "streamType" ) ?? "ST_PerVertex") != "ST_PerVertex" ) continue;

			var stream = (int)element.Integer( "streamIndex" );
			if ( stream >= strides.Length || stream >= streamOffsets.Length ) throw new InvalidDataException( $"Vertex element {usage} uses missing stream {stream}." );
			if ( !ElementSizes.TryGetValue( type, out var size ) ) throw new NotSupportedException( $"Vertex element {usage} has unknown format {type}." );

			var stride = strides[stream];
			var start = streamOffsets[stream] + cursors[stream];
			cursors[stream] += size;

			if ( cursors[stream] > stride || start < 0 || (long)start + (long)(vertexCount - 1) * stride + size > bufferLength )
				throw new InvalidDataException( $"Vertex element {usage} lies outside its stream or the render buffer." );

			elements.TryAdd( (usage, element.Integer( "usageIndex" )), new Element( type, start, stride ) );
		}

		return elements;
	}

	/// <summary>
	/// Model-space positions in game coordinates.
	/// </summary>
	static Vector3[] ReadPositions( byte[] buffer, Element element, int count, Quantization quantization )
	{
		if ( element.Type != "PT_Short4N" ) throw new NotSupportedException( $"Positions in {element.Type} aren't supported." );

		var positions = new Vector3[count];
		for ( var i = 0; i < count; i++ )
		{
			var data = buffer.AsSpan( element.Start + i * element.Stride );
			var normalized = new Vector3( Snorm16( data ), Snorm16( data[2..] ), Snorm16( data[4..] ) );
			positions[i] = normalized * quantization.Scale + quantization.Offset;
		}

		return positions;
	}

	/// <summary>
	/// Unit directions with the bitangent sign in W, in game coordinates. Null for formats that aren't
	/// known, so they're generated instead.
	/// </summary>
	static Vector4[] ReadDirections( byte[] buffer, Element element, int count )
	{
		if ( element.Type != "PT_Dec4" ) return null;

		var directions = new Vector4[count];
		for ( var i = 0; i < count; i++ )
		{
			var packed = BinaryPrimitives.ReadUInt32LittleEndian( buffer.AsSpan( element.Start + i * element.Stride ) );
			var direction = new Vector3( Unorm10( packed ), Unorm10( packed >> 10 ), Unorm10( packed >> 20 ) ) * 2 - Vector3.One;

			// Measured against UV gradients: W bits 0 → cross( N, T ) runs along +V, 3 → mirrored.
			directions[i] = new Vector4( direction, (packed >> 30) >= 2 ? -1 : 1 );
		}

		return directions;
	}

	static Vector2[] ReadTexCoords( byte[] buffer, Element element, int count )
	{
		var texCoords = new Vector2[count];
		for ( var i = 0; i < count; i++ )
		{
			var data = buffer.AsSpan( element.Start + i * element.Stride );
			texCoords[i] = element.Type switch
			{
				"PT_Float16_2" => new Vector2( (float)BinaryPrimitives.ReadHalfLittleEndian( data ), (float)BinaryPrimitives.ReadHalfLittleEndian( data[2..] ) ),
				"PT_Float2" => new Vector2( BinaryPrimitives.ReadSingleLittleEndian( data ), BinaryPrimitives.ReadSingleLittleEndian( data[4..] ) ),
				_ => throw new NotSupportedException( $"Texture coordinates in {element.Type} aren't supported." ),
			};
		}

		return texCoords;
	}

	/// <summary>
	/// Null for formats that aren't known: vertex colors are optional.
	/// </summary>
	static Color32[] ReadColors( byte[] buffer, Element element, int count )
	{
		if ( element.Type is not ("PT_Color" or "PT_UByte4N") ) return null;

		var colors = new Color32[count];
		for ( var i = 0; i < count; i++ )
		{
			var data = buffer.AsSpan( element.Start + i * element.Stride, 4 );
			colors[i] = new Color32( data[0], data[1], data[2], data[3] );
		}

		return colors;
	}

	static int[] ReadIndices( RedObject header, RedObject chunk, byte[] buffer, int count, int vertexCount )
	{
		var indexChunk = chunk.Object( "chunkIndices" );
		var wide = (indexChunk?.String( "pe" ) ?? "IBCT_IndexUInt") == "IBCT_IndexUInt";
		var size = wide ? 4 : 2;
		var start = header.Integer( "indexBufferOffset" ) + (indexChunk?.Integer( "teOffset" ) ?? 0);
		if ( start < 0 || start + (long)count * size > buffer.Length ) throw new InvalidDataException( "Render chunk indices lie outside the render buffer." );

		var data = buffer.AsSpan( (int)start, count * size );
		var indices = new int[count];
		for ( var i = 0; i < count; i += 3 )
		{
			// Swap the last two corners: clockwise → counter-clockwise.
			indices[i] = Index( data, i, wide, vertexCount );
			indices[i + 1] = Index( data, i + 2, wide, vertexCount );
			indices[i + 2] = Index( data, i + 1, wide, vertexCount );
		}

		return indices;
	}

	static int Index( ReadOnlySpan<byte> data, int i, bool wide, int vertexCount )
	{
		var index = wide ? BinaryPrimitives.ReadUInt32LittleEndian( data[(i * 4)..] ) : BinaryPrimitives.ReadUInt16LittleEndian( data[(i * 2)..] );
		if ( index >= vertexCount ) throw new InvalidDataException( $"Render chunk index {index} is past its {vertexCount} vertices." );
		return (int)index;
	}

	static Vector2[] PlanarTexCoords( Vector3[] positions, Quantization quantization )
	{
		var scale = quantization.Scale;
		var texCoords = new Vector2[positions.Length];
		for ( var i = 0; i < positions.Length; i++ )
		{
			var local = positions[i] - quantization.Offset;
			texCoords[i] = new Vector2(
				scale.x != 0 ? (local.x / scale.x + 1) * 0.5f : 0,
				scale.y != 0 ? (1 - local.y / scale.y) * 0.5f : 0 );
		}

		return texCoords;
	}

	/// <summary>
	/// Area-weighted face normals, for chunks that don't store normals.
	/// </summary>
	static void GenerateNormals( Vertex[] vertices, int[] indices )
	{
		var sums = new Vector3[vertices.Length];
		for ( var i = 0; i < indices.Length; i += 3 )
		{
			var (a, b, c) = (indices[i], indices[i + 1], indices[i + 2]);
			var face = Vector3.Cross( vertices[b].Position - vertices[a].Position, vertices[c].Position - vertices[a].Position );
			sums[a] += face;
			sums[b] += face;
			sums[c] += face;
		}

		for ( var i = 0; i < vertices.Length; i++ )
			vertices[i].Normal = sums[i].IsNearZeroLength ? Vector3.Up : sums[i].Normal;
	}

	/// <summary>
	/// Tangents along +U with the sign that makes cross( N, T ) · W run along +V, for chunks that don't store them.
	/// </summary>
	static void GenerateTangents( Vertex[] vertices, int[] indices )
	{
		var alongU = new Vector3[vertices.Length];
		var alongV = new Vector3[vertices.Length];

		for ( var i = 0; i < indices.Length; i += 3 )
		{
			var (a, b, c) = (indices[i], indices[i + 1], indices[i + 2]);
			var edge1 = vertices[b].Position - vertices[a].Position;
			var edge2 = vertices[c].Position - vertices[a].Position;
			var duv1 = TexCoord( vertices[b] ) - TexCoord( vertices[a] );
			var duv2 = TexCoord( vertices[c] ) - TexCoord( vertices[a] );
			var determinant = duv1.x * duv2.y - duv2.x * duv1.y;
			if ( MathF.Abs( determinant ) < 1e-12f ) continue;

			var r = 1 / determinant;
			var u = (edge1 * duv2.y - edge2 * duv1.y) * r;
			var v = (edge2 * duv1.x - edge1 * duv2.x) * r;
			alongU[a] += u;
			alongU[b] += u;
			alongU[c] += u;
			alongV[a] += v;
			alongV[b] += v;
			alongV[c] += v;
		}

		for ( var i = 0; i < vertices.Length; i++ )
		{
			var normal = vertices[i].Normal;
			var tangent = alongU[i] - normal * Vector3.Dot( normal, alongU[i] );
			if ( tangent.IsNearZeroLength )
				tangent = Vector3.Cross( normal, MathF.Abs( normal.z ) < 0.9f ? Vector3.Up : Vector3.Forward );

			tangent = tangent.Normal;
			var sign = Vector3.Dot( Vector3.Cross( normal, tangent ), alongV[i] ) < 0 ? -1 : 1;
			vertices[i].Tangent = new Vector4( tangent, sign );
		}
	}

	static Vector2 TexCoord( in Vertex vertex ) => new( vertex.TexCoord0.x, vertex.TexCoord0.y );

	static float Snorm16( ReadOnlySpan<byte> data ) => Math.Max( BinaryPrimitives.ReadInt16LittleEndian( data ) / 32767f, -1f );

	static float Unorm10( uint bits ) => (bits & 1023) / 1023f;

	static int ToInt( object value ) => value switch
	{
		byte v => v,
		sbyte v => v,
		ushort v => v,
		short v => v,
		uint v => (int)v,
		int v => v,
		long v => (int)v,
		ulong v => (int)v,
		_ => 0,
	};
}
