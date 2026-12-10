using Sandbox;
using Sandbox.Mounting;
using System;
using System.Collections.Generic;
using UnrealEngine4.Formats;
using Quaternion = System.Numerics.Quaternion;

namespace UnrealEngine4.Base;

public abstract partial class UnrealGameMount
{
	// A vertex names its bones with bytes.
	const int MaxSkinnedBones = 256;

	struct SkinVertex
	{
		[VertexLayout.Position] public Vector3 Position;
		[VertexLayout.Normal] public Vector3 Normal;
		[VertexLayout.Tangent] public Vector4 Tangent;
		[VertexLayout.TexCoord] public Vector2 Uv;
		[VertexLayout.TexCoord( 1 )] public Vector2 Uv2;
		[VertexLayout.Color] public Color32 Color;
		[VertexLayout.BlendIndices] public Color32 Bones;
		[VertexLayout.BlendWeight] public Color32 Weights;
	}

	/// <summary>
	/// Where each bone rests in the model's space, in Unreal's terms: every bone is saved relative to its parent.
	/// </summary>
	internal static (Vector3 Position, Quaternion Rotation, Vector3 Scale)[] RestPose( UnrealSkeletalMesh.Bone[] bones )
	{
		var pose = new (Vector3 Position, Quaternion Rotation, Vector3 Scale)[bones.Length];
		for ( int i = 0; i < bones.Length; i++ )
		{
			var bone = bones[i];
			var rotation = Quaternion.Normalize( new Quaternion( bone.Rotation.x, bone.Rotation.y, bone.Rotation.z, bone.Rotation.w ) );
			// A parent always comes before its children.
			if ( bone.Parent < 0 || bone.Parent >= i )
			{
				pose[i] = (bone.Position, rotation, bone.Scale);
				continue;
			}
			var parent = pose[bone.Parent];
			var offset = System.Numerics.Vector3.Transform( bone.Position * parent.Scale, parent.Rotation );
			pose[i] = (parent.Position + (Vector3)offset, Quaternion.Normalize( parent.Rotation * rotation ), parent.Scale * bone.Scale);
		}
		return pose;
	}

	sealed class SkeletalMeshLoader( string source ) : ResourceLoader<UnrealGameMount>
	{
		protected override object Load()
		{
			var mesh = new UnrealSkeletalMesh( Host.Content.Find( source ) );
			var builder = Model.Builder.WithName( Path );

			// The bones vertices are skinned to come first, so that a byte can name any of them.
			var order = new List<int>();
			var used = new bool[mesh.Bones.Length];
			foreach ( var lod in mesh.Lods )
				foreach ( var section in lod.Sections )
					foreach ( var bone in section.BoneMap ) used[bone] = true;
			for ( int i = 0; i < used.Length; i++ ) if ( used[i] ) order.Add( i );
			for ( int i = 0; i < used.Length; i++ ) if ( !used[i] ) order.Add( i );
			var place = new int[mesh.Bones.Length];
			for ( int i = 0; i < order.Count; i++ ) place[order[i]] = i;

			var pose = RestPose( mesh.Bones );
			foreach ( int i in order )
			{
				var bone = mesh.Bones[i];
				var rotation = pose[i].Rotation;
				builder.AddBone( bone.Name, Host.ToEngine( pose[i].Position ), ToEngine( new Vector4( rotation.X, rotation.Y, rotation.Z, rotation.W ) ), bone.Parent >= 0 ? mesh.Bones[bone.Parent].Name : null );
			}

			for ( int l = 0; l < mesh.Lods.Length; l++ )
			{
				var lod = mesh.Lods[l];
				if ( lod.Positions is null ) continue;
				var vertices = new SkinVertex[lod.Positions.Length];
				var bounds = new BBox();
				for ( int i = 0; i < vertices.Length; i++ )
				{
					var position = Host.ToEngine( lod.Positions[i] );
					bounds = i == 0 ? new BBox( position, position ) : bounds.AddPoint( position );
					var tangent = lod.Tangents[i];
					vertices[i] = new SkinVertex
					{
						Position = position,
						Normal = ToEngineDirection( lod.Normals[i] ),
						Tangent = new Vector4( ToEngineDirection( new Vector3( tangent.x, tangent.y, tangent.z ) ), -tangent.w ),
						Uv = lod.TexCoords[0][i],
						Uv2 = lod.TexCoords[Math.Min( 1, lod.TexCoords.Length - 1 )][i],
						// Unreal paints its vertices with masks for a material's graph to read; here a vertex's colour tints it.
						Color = Color32.White
					};
				}

				foreach ( var section in lod.Sections )
				{
					// A second layer over a rigged mesh is a state its actor blends in as it plays: it starts as the first.
					byte? first = section.Material < mesh.Materials.Length ? Host.FirstLayerPaint( mesh.Materials[section.Material].Material.Path ) : null;
					for ( int i = section.FirstVertex; i < section.FirstVertex + section.Vertices; i++ )
					{
						(vertices[i].Bones, vertices[i].Weights) = Skin( lod, i, section.BoneMap, place );
						if ( first is { } paint ) vertices[i].Color = new Color32( 255, 255, 255, paint );
					}
				}

				foreach ( var section in lod.Sections )
				{
					if ( section.Triangles == 0 || section.Disabled ) continue;
					var slot = section.Material < mesh.Materials.Length ? mesh.Materials[section.Material] : default;
					var material = Host.LoadMaterial( slot.Material.Path ) ?? Host.DefaultMaterial;
					var part = new Mesh( material ) { Bounds = bounds };
					part.CreateVertexBuffer( vertices.Length, vertices.AsSpan() );
					part.CreateIndexBuffer( section.Triangles * 3, lod.Indices.AsSpan( section.FirstIndex, section.Triangles * 3 ) );
					builder.AddMesh( part, l );
				}
			}
			Host.AddAnimations( builder, mesh, order );
			return builder.Create();
		}

		/// <summary>
		/// The four bones that move a vertex most, with weights that add up to 255.
		/// </summary>
		static (Color32 Bones, Color32 Weights) Skin( UnrealSkeletalMesh.Lod lod, int vertex, ushort[] boneMap, int[] place )
		{
			Span<int> bones = stackalloc int[4];
			Span<int> weights = stackalloc int[4];
			for ( int i = 0; i < lod.Influences; i++ )
			{
				int weight = lod.BoneWeights[vertex * lod.Influences + i];
				int index = lod.BoneIndices[vertex * lod.Influences + i];
				if ( weight == 0 || index >= boneMap.Length ) continue;
				int bone = place[boneMap[index]];
				if ( bone >= MaxSkinnedBones ) continue;

				// Kept in order of weight, the heaviest first.
				for ( int slot = 0; slot < 4; slot++ )
				{
					if ( weight <= weights[slot] ) continue;
					(bones[slot], bone) = (bone, bones[slot]);
					(weights[slot], weight) = (weight, weights[slot]);
				}
			}

			int total = weights[0] + weights[1] + weights[2] + weights[3];
			if ( total == 0 ) return (new Color32( 0, 0, 0, 0 ), new Color32( 255, 0, 0, 0 ));
			Span<int> scaled = stackalloc int[4];
			int sum = 0;
			for ( int i = 0; i < 4; i++ ) sum += scaled[i] = weights[i] * 255 / total;
			scaled[0] += 255 - sum;
			return (new Color32( (byte)bones[0], (byte)bones[1], (byte)bones[2], (byte)bones[3] ), new Color32( (byte)scaled[0], (byte)scaled[1], (byte)scaled[2], (byte)scaled[3] ));
		}
	}
}
