using System;
using System.Buffers.Binary;
using System.IO;

namespace Unity.Formats;

/// <summary>
/// A sprite: a flat mesh in Unity's space, cut out of a texture. Sprites packed into an atlas
/// are drawn from the atlas's texture, which the atlas lists against the sprite's key.
/// </summary>
internal sealed class UnitySprite
{
	public UnityMesh Mesh;
	public UnityAsset Texture;

	public static UnitySprite Read( UnityAsset asset )
	{
		var data = asset.Read();
		var render = data.Struct( "m_RD" );
		var placement = render;
		var texture = asset.Resolve( render.Pointer( "texture" ) );
		if ( texture.ClassId != ClassId.Texture2D )
		{
			var key = data.Struct( "m_RenderDataKey" );
			if ( !asset.File.Content.TryFindAtlasEntry( SpriteKey.Read( key ), out var file, out placement ) ) return null;
			texture = file.Resolve( placement.Pointer( "texture" ) );
			if ( texture.ClassId != ClassId.Texture2D ) return null;
		}

		var vertexData = render.Struct( "m_VertexData" );
		var mesh = new UnityMesh { Name = data.String( "m_Name" ), VertexCount = vertexData.Int( "m_VertexCount" ) };
		UnityMesh.ReadVertices( mesh, vertexData, vertexData.Array<byte>( "m_DataSize" ) );
		if ( mesh.Positions is null ) throw new InvalidDataException( "Sprite has no positions." );

		var indexBuffer = render.Array<byte>( "m_IndexBuffer" );
		mesh.Indices = new int[indexBuffer.Length / 2];
		for ( int i = 0; i < mesh.Indices.Length; i++ ) mesh.Indices[i] = BinaryPrimitives.ReadUInt16LittleEndian( indexBuffer.AsSpan( i * 2 ) );

		var subMeshes = render.Array( "m_SubMeshes" );
		mesh.SubMeshes = new UnityMesh.SubMesh[subMeshes.Length];
		for ( int i = 0; i < subMeshes.Length; i++ )
		{
			var subMesh = (UnityStruct)subMeshes[i];
			int first = subMesh.Int( "firstByte" ) / 2, count = subMesh.Int( "indexCount" );
			if ( first < 0 || count < 0 || first + count > mesh.Indices.Length ) throw new InvalidDataException( "Sprite exceeds its index buffer." );
			mesh.SubMeshes[i] = new( first, count, subMesh.Int( "baseVertex" ) );
		}

		// The texture coordinates stored with a sprite are left blank: its positions map straight onto the texture's pixels.
		var size = texture.Read();
		float width = Math.Max( size.Int( "m_Width" ), 1 ), height = Math.Max( size.Int( "m_Height" ), 1 );
		var transform = placement.Struct( "uvTransform" );
		float scaleX = transform.Float( "x" ), offsetX = transform.Float( "y" ), scaleY = transform.Float( "z" ), offsetY = transform.Float( "w" );
		mesh.TexCoords = new Vector2[mesh.VertexCount];
		for ( int v = 0; v < mesh.VertexCount; v++ )
			mesh.TexCoords[v] = new( (mesh.Positions[v].x * scaleX + offsetX) / width, (mesh.Positions[v].y * scaleY + offsetY) / height );

		return new UnitySprite { Mesh = mesh, Texture = texture };
	}
}

/// <summary>
/// What an atlas knows a sprite by: the id of the asset it was imported from, and its id within that asset.
/// </summary>
internal readonly record struct SpriteKey( uint A, uint B, uint C, uint D, long Id )
{
	public static SpriteKey Read( UnityStruct key )
	{
		var guid = key.Struct( "first" );
		return new( (uint)guid.Long( "data[0]" ), (uint)guid.Long( "data[1]" ), (uint)guid.Long( "data[2]" ), (uint)guid.Long( "data[3]" ), key.Long( "second" ) );
	}
}
