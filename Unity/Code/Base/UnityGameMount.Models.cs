using Sandbox;
using Sandbox.Mounting;
using System;
using System.Collections.Generic;
using Unity.Formats;
using Matrix4x4 = System.Numerics.Matrix4x4;

namespace Unity.Base;

public abstract partial class UnityGameMount
{
	// Bone indices are bytes.
	const int MaxBones = 255;

	struct Vertex
	{
		[VertexLayout.Position] public Vector3 Position;
		[VertexLayout.Normal] public Vector3 Normal;
		[VertexLayout.TexCoord] public Vector2 Uv;
	}

	struct SkinVertex
	{
		[VertexLayout.Position] public Vector3 Position;
		[VertexLayout.Normal] public Vector3 Normal;
		[VertexLayout.TexCoord] public Vector2 Uv;
		[VertexLayout.BlendIndices] public Color32 Bones;
		[VertexLayout.BlendWeight] public Color32 Weights;
	}

	/// <summary>
	/// A mesh or sprite drawn by one object of a hierarchy, with the materials of its renderer.
	/// </summary>
	readonly record struct Part( UnityHierarchy.Node Node, UnityAsset Renderer, UnityAsset Mesh, bool Skinned, long Order = long.MinValue )
	{
		public bool IsSprite => Mesh.ClassId == ClassId.Sprite;
	}

	/// <summary>
	/// A prefab or an imported model file: every mesh and sprite drawn under its root object, as one model.
	/// The objects that meshes are skinned to or sit on become its bones.
	/// </summary>
	sealed partial class ModelLoader( UnityAsset root ) : ResourceLoader<UnityGameMount>
	{
		protected override object Load()
		{
			var hierarchy = UnityHierarchy.FromGameObject( root );
			var parts = FindParts( hierarchy, out bool animated );
			if ( parts.Count == 0 ) return null;

			var builder = Model.Builder.WithName( Path );
			var bones = animated ? AddBones( builder, hierarchy, parts ) : null;
			foreach ( var part in parts ) AddPart( builder, hierarchy, part, bones );
			if ( bones is not null ) AddAnimations( builder, hierarchy, bones );
			return builder.Create();
		}

		static List<Part> FindParts( UnityHierarchy hierarchy, out bool animated )
		{
			var parts = new List<Part>();
			var hidden = new bool[hierarchy.Nodes.Count];
			animated = false;
			foreach ( var node in hierarchy.Nodes )
			{
				hidden[node.Index] = !node.Active || (node.Parent >= 0 && hidden[node.Parent]);
				if ( hidden[node.Index] ) continue;

				UnityAsset filter = default, renderer = default;
				foreach ( var component in node.Components )
				{
					switch ( component.ClassId )
					{
						case ClassId.Animator:
							animated = true;
							break;
						case ClassId.MeshFilter:
							filter = component;
							break;
						case ClassId.MeshRenderer:
							renderer = component;
							break;
						case ClassId.SkinnedMeshRenderer:
							var skin = component.Read();
							var mesh = component.Resolve( skin.Pointer( "m_Mesh" ) );
							if ( !skin.Bool( "m_Enabled" ) || mesh.ClassId != ClassId.Mesh ) break;
							bool skinned = skin.Array( "m_Bones" ).Length > 0;
							animated |= skinned;
							parts.Add( new( node, component, mesh, skinned ) );
							break;
						case ClassId.SpriteRenderer:
							var drawn = component.Read();
							var sprite = component.Resolve( drawn.Pointer( "m_Sprite" ) );
							if ( !drawn.Bool( "m_Enabled" ) || sprite.ClassId != ClassId.Sprite ) break;
							parts.Add( new( node, component, sprite, false, ((long)drawn.Int( "m_SortingLayer" ) << 32) + drawn.Int( "m_SortingOrder" ) ) );
							break;
					}
				}

				if ( !filter.IsValid || !renderer.IsValid || !renderer.Read().Bool( "m_Enabled" ) ) continue;
				var shape = filter.Resolve( filter.Read().Pointer( "m_Mesh" ) );
				if ( shape.ClassId == ClassId.Mesh ) parts.Add( new( node, renderer, shape, false ) );
			}

			// Sprites are drawn back to front in the order their renderers give, after the meshes.
			var ordered = new List<Part>( parts.Count );
			foreach ( var part in parts ) if ( !part.IsSprite ) ordered.Add( part );
			int meshes = ordered.Count;
			foreach ( var part in parts ) if ( part.IsSprite ) ordered.Add( part );
			ordered.Sort( meshes, ordered.Count - meshes, Comparer<Part>.Create( ( a, b ) => a.Order.CompareTo( b.Order ) ) );
			return ordered;
		}

		/// <summary>
		/// Adds a bone for each object a mesh needs, and for the objects above them. Returns each object's bone,
		/// or null if there are more than a model can have: then the meshes are left in their resting pose.
		/// </summary>
		Dictionary<int, int> AddBones( ModelBuilder builder, UnityHierarchy hierarchy, List<Part> parts )
		{
			var needed = new SortedSet<int>();
			void Need( int index )
			{
				for ( ; index >= 0 && needed.Add( index ); index = hierarchy.Nodes[index].Parent ) { }
			}

			foreach ( var part in parts )
			{
				Need( part.Node.Index );
				if ( !part.Skinned ) continue;
				foreach ( UnityStruct bone in part.Renderer.Read().Array( "m_Bones" ) )
					Need( hierarchy.IndexOf( part.Renderer.Resolve( bone.AsPointer() ) ) );
			}
			if ( needed.Count > MaxBones ) return null;

			// Objects are listed parents first, so every bone's parent is added before it.
			var bones = new Dictionary<int, int>( needed.Count );
			var names = new Dictionary<int, string>( needed.Count );
			var used = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
			foreach ( int index in needed )
			{
				var node = hierarchy.Nodes[index];
				var name = used.Add( node.Name ) ? node.Name : $"{node.Name}_{index}";
				used.Add( name );
				names[index] = name;
				bones[index] = bones.Count;
				builder.AddBone( name, Host.ToEngine( node.World.Translation ), ToEngine( node.WorldRotation ), node.Parent >= 0 ? names[node.Parent] : null );
			}
			return bones;
		}

		void AddPart( ModelBuilder builder, UnityHierarchy hierarchy, Part part, Dictionary<int, int> bones )
		{
			var renderer = part.Renderer.Read();
			var materials = renderer.Array( "m_Materials" );
			var sprite = part.IsSprite ? UnitySprite.Read( part.Mesh ) : null;
			if ( part.IsSprite && sprite is null ) return;
			var source = sprite?.Mesh ?? UnityMesh.Read( part.Mesh );
			var flip = new System.Numerics.Vector3( renderer.Bool( "m_FlipX" ) ? -1 : 1, renderer.Bool( "m_FlipY" ) ? -1 : 1, 1 );

			// Each bone's transform from the mesh's space to the model's, with the hierarchy at rest.
			Matrix4x4[] skin = null;
			int[] skinBones = null;
			if ( part.Skinned && source.BoneIndices is not null )
			{
				var joints = renderer.Array( "m_Bones" );
				skin = new Matrix4x4[source.BindPoses.Length];
				skinBones = new int[skin.Length];
				for ( int i = 0; i < skin.Length; i++ )
				{
					int joint = i < joints.Length ? hierarchy.IndexOf( part.Renderer.Resolve( ((UnityStruct)joints[i]).AsPointer() ) ) : -1;
					// A bone that isn't under the model's root leaves its vertices where the mesh's own object puts them.
					skin[i] = joint < 0 ? part.Node.World : source.BindPoses[i] * hierarchy.Nodes[joint].World;
					if ( joint < 0 ) joint = part.Node.Index;
					skinBones[i] = bones is null ? 0 : bones[joint];
				}
			}

			int count = source.VertexCount;
			var positions = new Vector3[count];
			var normals = new Vector3[count];
			for ( int v = 0; v < count; v++ )
			{
				System.Numerics.Vector3 position = (System.Numerics.Vector3)source.Positions[v] * flip;
				System.Numerics.Vector3 normal = source.Normals is null ? System.Numerics.Vector3.UnitY : source.Normals[v];
				if ( skin is null )
				{
					position = System.Numerics.Vector3.Transform( position, part.Node.World );
					normal = System.Numerics.Vector3.TransformNormal( normal, part.Node.World );
				}
				else
				{
					System.Numerics.Vector3 skinnedPosition = default, skinnedNormal = default;
					float total = 0;
					for ( int d = 0; d < 4; d++ )
					{
						float weight = source.BoneWeights[v * 4 + d];
						if ( weight <= 0 ) continue;
						var matrix = skin[source.BoneIndices[v * 4 + d]];
						skinnedPosition += System.Numerics.Vector3.Transform( position, matrix ) * weight;
						skinnedNormal += System.Numerics.Vector3.TransformNormal( normal, matrix ) * weight;
						total += weight;
					}
					position = total > 0 ? skinnedPosition / total : System.Numerics.Vector3.Transform( position, part.Node.World );
					normal = total > 0 ? skinnedNormal : System.Numerics.Vector3.TransformNormal( normal, part.Node.World );
				}
				positions[v] = Host.ToEngine( position );
				normals[v] = ToEngineDirection( normal ).Normal;
			}

			int rigidBone = bones is null ? -1 : bones[part.Node.Index];
			for ( int s = 0; s < source.SubMeshes.Length; s++ )
			{
				var subMesh = source.SubMeshes[s];
				if ( subMesh.IndexCount < 3 ) continue;

				// Keep only the vertices this part of the mesh uses.
				var remap = new Dictionary<int, int>();
				var used = new List<int>();
				var indices = new int[subMesh.IndexCount / 3 * 3];
				for ( int i = 0; i < indices.Length; i++ )
				{
					int vertex = source.Indices[subMesh.FirstIndex + i] + subMesh.BaseVertex;
					if ( !remap.TryGetValue( vertex, out int slot ) )
					{
						remap[vertex] = slot = used.Count;
						used.Add( vertex );
					}
					indices[i] = slot;
				}
				// Mirroring an axis turns every triangle to face the other way.
				for ( int i = 0; i < indices.Length; i += 3 ) (indices[i + 1], indices[i + 2]) = (indices[i + 2], indices[i + 1]);

				var bounds = BBox.FromPositionAndSize( positions[used[0]], 0 );
				foreach ( int vertex in used ) bounds = bounds.AddPoint( positions[vertex] );

				var pointer = materials.Length == 0 ? default : ((UnityStruct)materials[Math.Min( s, materials.Length - 1 )]).AsPointer();
				var material = sprite is null
					? Host.LoadMaterial( part.Renderer.Resolve( pointer ) )
					: Host.LoadSpriteMaterial( sprite.Texture, part.Renderer.Resolve( pointer ), renderer.Rgba( "m_Color" ) );
				var mesh = new Mesh( material ) { Bounds = bounds };

				if ( bones is null )
				{
					var vertices = new Vertex[used.Count];
					for ( int i = 0; i < vertices.Length; i++ )
						vertices[i] = new() { Position = positions[used[i]], Normal = normals[used[i]], Uv = TexCoord( source, used[i] ) };
					mesh.CreateVertexBuffer<Vertex>( vertices.Length, vertices );
				}
				else
				{
					var vertices = new SkinVertex[used.Count];
					for ( int i = 0; i < vertices.Length; i++ )
					{
						int vertex = used[i];
						vertices[i] = new() { Position = positions[vertex], Normal = normals[vertex], Uv = TexCoord( source, vertex ) };
						if ( skin is null )
						{
							vertices[i].Bones = new( (byte)rigidBone, 0, 0, 0 );
							vertices[i].Weights = new( 255, 0, 0, 0 );
						}
						else SetWeights( ref vertices[i], source, vertex, skinBones );
					}
					mesh.CreateVertexBuffer<SkinVertex>( vertices.Length, vertices );
				}
				mesh.CreateIndexBuffer( indices.Length, indices );
				builder.AddMesh( mesh );
			}
		}

		// Textures are turned upright, so their V axis runs the other way.
		static Vector2 TexCoord( UnityMesh mesh, int vertex ) =>
			mesh.TexCoords is null ? default : new( mesh.TexCoords[vertex].x, 1 - mesh.TexCoords[vertex].y );

		static void SetWeights( ref SkinVertex vertex, UnityMesh mesh, int index, int[] skinBones )
		{
			Span<byte> bones = stackalloc byte[4];
			Span<byte> weights = stackalloc byte[4];
			bones.Clear();
			weights.Clear();
			float total = 0;
			for ( int d = 0; d < 4; d++ ) total += Math.Max( mesh.BoneWeights[index * 4 + d], 0 );
			int sum = 0, largest = 0;
			for ( int d = 0; d < 4; d++ )
			{
				float weight = Math.Max( mesh.BoneWeights[index * 4 + d], 0 );
				if ( weight <= 0 || total <= 0 ) continue;
				bones[d] = (byte)skinBones[mesh.BoneIndices[index * 4 + d]];
				weights[d] = (byte)MathF.Round( weight / total * 255 );
				if ( weights[d] > weights[largest] ) largest = d;
				sum += weights[d];
			}
			// Rounding must not leave the weights short of, or over, a whole.
			weights[largest] = (byte)(weights[largest] + 255 - sum);
			vertex.Bones = new( bones[0], bones[1], bones[2], bones[3] );
			vertex.Weights = new( weights[0], weights[1], weights[2], weights[3] );
		}
	}
}
