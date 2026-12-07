using System.Collections.Generic;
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
	/// <summary>
	/// A sprite as a picture of its own: its pixels, four bytes each and top row first, at the size it was
	/// drawn at, and how far in from its left, top, right and bottom its corners end when it is stretched
	/// by its nine parts.
	/// </summary>
	public sealed record Cut( byte[] Rgba, int Width, int Height, int Left, int Top, int Right, int Bottom, float PixelsToUnit );

	/// <summary>
	/// Cuts a sprite out of the texture it is packed in. The textures it reads are kept in what it is
	/// given, by their assets.
	/// </summary>
	public static Cut Pixels( UnityAsset asset, Dictionary<UnityAsset, (byte[] Rgba, int Width, int Height)> textures )
	{
		var data = asset.Read();
		var placement = data.Struct( "m_RD" );
		var texture = asset.Resolve( placement.Pointer( "texture" ) );
		if ( texture.ClassId != ClassId.Texture2D )
		{
			if ( !asset.File.Content.TryFindAtlasEntry( SpriteKey.Read( data.Struct( "m_RenderDataKey" ) ), out var file, out placement ) ) return null;
			texture = file.Resolve( placement.Pointer( "texture" ) );
			if ( texture.ClassId != ClassId.Texture2D ) return null;
		}
		if ( !textures.TryGetValue( texture, out var source ) ) textures[texture] = source = UnityTexture.Pixels( texture );

		// The part of the texture it is in is measured from the bottom, as is where that sits in the
		// sprite as it was drawn: what was empty about it was cut away.
		var rect = placement.Struct( "textureRect" );
		var offset = placement.Struct( "textureRectOffset" );
		var whole = data.Struct( "m_Rect" );
		int width = Math.Max( (int)MathF.Round( whole.Float( "width" ) ), 1 ), height = Math.Max( (int)MathF.Round( whole.Float( "height" ) ), 1 );
		int fromX = (int)MathF.Round( rect.Float( "x" ) ), fromY = (int)MathF.Round( rect.Float( "y" ) );
		int cutWidth = (int)MathF.Round( rect.Float( "width" ) ), cutHeight = (int)MathF.Round( rect.Float( "height" ) );
		int toX = (int)MathF.Round( offset.Float( "x" ) ), toY = (int)MathF.Round( offset.Float( "y" ) );
		var pixels = new byte[width * height * 4];
		for ( int y = 0; y < cutHeight; y++ )
		{
			int sourceRow = source.Height - 1 - (fromY + y), row = height - 1 - (toY + y);
			if ( sourceRow < 0 || sourceRow >= source.Height || row < 0 || row >= height ) continue;
			int count = Math.Min( Math.Min( cutWidth, width - toX ), source.Width - fromX );
			if ( count > 0 && toX >= 0 && fromX >= 0 ) Array.Copy( source.Rgba, (sourceRow * source.Width + fromX) * 4, pixels, (row * width + toX) * 4, count * 4 );
		}
		var border = data.Vec4( "m_Border" );
		return new( pixels, width, height, (int)border.x, (int)border.w, (int)border.z, (int)border.y, data.Float( "m_PixelsToUnits" ) );
	}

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
