using Vec3 = System.Numerics.Vector3;

namespace RealVirtuality;

/// <summary>
/// Render meshes, and the separate models a soldier wears on its proxies.
/// </summary>
internal sealed partial class ModelLoader
{
	struct SurfaceVertex
	{
		[VertexLayout.Position] public Vector3 Position;
		[VertexLayout.Color] public Color32 Color;
		[VertexLayout.Normal] public Vector3 Normal;
		[VertexLayout.TexCoord] public Vector2 UV;
		[VertexLayout.TexCoord] public Vector2 UV1;
		[VertexLayout.Tangent] public Vector4 Tangent;
	}

	struct SkinnedVertex
	{
		[VertexLayout.Position] public Vector3 Position;
		[VertexLayout.Normal] public Vector3 Normal;
		[VertexLayout.Tangent] public Vector4 Tangent;
		[VertexLayout.Color] public Color32 Color;
		[VertexLayout.TexCoord] public Vector2 UV;
		[VertexLayout.TexCoord] public Vector2 UV1;
		[VertexLayout.BlendIndices] public Color32 Bones;
		[VertexLayout.BlendWeight] public Color32 Weights;
	}

	/// <summary>
	/// rv_multi reads both UV sets but has no vertex colour input.
	/// </summary>
	struct LayeredVertex
	{
		[VertexLayout.Position] public Vector3 Position;
		[VertexLayout.Normal] public Vector3 Normal;
		[VertexLayout.TexCoord] public Vector2 UV;
		[VertexLayout.TexCoord] public Vector2 UV1;
		[VertexLayout.Tangent] public Vector4 Tangent;
	}

	// The attribute-based Color32 layout normalizes every channel, including bone indices.
	static readonly VertexAttribute[] SkinLayout =
	[
		new( VertexAttributeType.Position, VertexAttributeFormat.Float32, 3 ),
		new( VertexAttributeType.Normal, VertexAttributeFormat.Float32, 3 ),
		new( VertexAttributeType.Tangent, VertexAttributeFormat.Float32, 4 ),
		new( VertexAttributeType.Color, VertexAttributeFormat.UInt8, 4 ),
		new( VertexAttributeType.TexCoord, VertexAttributeFormat.Float32, 2 ),
		new( VertexAttributeType.TexCoord, VertexAttributeFormat.Float32, 2, 1 ),
		new( VertexAttributeType.BlendIndices, VertexAttributeFormat.UInt8, 4 ),
		new( VertexAttributeType.BlendWeights, VertexAttributeFormat.UInt8, 4 )
	];

	static Color32 Channels( uint packed ) => new( (byte)packed, (byte)(packed >> 8), (byte)(packed >> 16), (byte)(packed >> 24) );

	/// <summary>
	/// Builds one mesh from the sections of a level that share a material.
	/// </summary>
	/// <param name="layeredShell">Use the compact layout of the layered building shader.</param>
	static Mesh BuildMesh( OdolModel.MeshData data, IEnumerable<OdolModel.Section> sections, Material surface, bool layeredShell = false )
	{
		var vertices = new List<SurfaceVertex>();
		var layered = layeredShell && data.Skin is null ? new List<LayeredVertex>() : null;
		var indices = new List<int>();
		var remap = new Dictionary<int, int>();

		bool throughTree = sections.First().Multi?.Kind == OdolModel.MaterialKind.ThroughTree;
		var crownBounds = throughTree ? BBox.FromPoints( data.Positions.Select( RvUtility.EnginePoint ) ) : default;

		foreach ( var section in sections )
		{
			for ( int i = section.First; i < section.End; i++ )
			{
				int source = data.Indices[i];
				if ( !remap.TryGetValue( source, out int index ) )
				{
					index = layered?.Count ?? vertices.Count;
					remap.Add( source, index );

					var normal = RvUtility.EngineDirection( data.Normals[source] );
					normal = normal.LengthSquared > 1e-6f ? normal.Normal : Vector3.Up;
					var tangent = Vector3.Cross( Math.Abs( normal.z ) < 0.9f ? Vector3.Up : Vector3.Left, normal ).Normal;
					var uv = data.UV[source];
					var secondary = data.UV1[source];
					var position = RvUtility.EnginePoint( data.Positions[source] );

					var vertex = new SurfaceVertex
					{
						Position = position,
						Normal = normal,
						Tangent = new Vector4( tangent, -1f ),
						Color = Color32.White,
						UV = new Vector2( uv.X, uv.Y ),
						UV1 = new Vector2( secondary.X, secondary.Y )
					};

					if ( throughTree )
					{
						// Coordinates within a bounding sphere, shared by every section of this LOD.
						var p = (position - crownBounds.Center) / Math.Max( crownBounds.Size.Length, 0.001f );
						vertex.Color = new Color( p.x + 0.5f, p.y + 0.5f, p.z + 0.5f );
					}

					if ( layered is null )
					{
						vertices.Add( vertex );
					}
					else
					{
						layered.Add( new LayeredVertex
						{
							Position = vertex.Position,
							Normal = vertex.Normal,
							UV = vertex.UV,
							UV1 = vertex.UV1,
							Tangent = vertex.Tangent
						} );
					}
				}

				indices.Add( index );
			}
		}

		RvUtility.ReverseTriangles( indices );

		var mesh = new Mesh( surface );
		if ( layered is not null )
		{
			mesh.CreateVertexBuffer( layered.Count, layered );
		}
		else if ( data.Skin is null )
		{
			mesh.CreateVertexBuffer( vertices.Count, vertices );
		}
		else
		{
			var weighted = new SkinnedVertex[vertices.Count];
			foreach ( var (source, index) in remap )
			{
				var v = vertices[index];
				var skin = data.Skin[source];
				weighted[index] = new()
				{
					Position = v.Position,
					Normal = v.Normal,
					Tangent = v.Tangent,
					Color = v.Color,
					UV = v.UV,
					UV1 = v.UV1,
					Bones = Channels( skin.Bones ),
					Weights = Channels( skin.Weights == 0 ? 255u : skin.Weights )
				};
			}

			mesh.CreateVertexBuffer<SkinnedVertex>( weighted.Length, SkinLayout, weighted.AsSpan() );
		}

		mesh.CreateIndexBuffer( indices.Count, indices );
		mesh.Bounds = BBox.FromPoints( layered is null ? vertices.Select( v => v.Position ) : layered.Select( v => v.Position ) );
		return mesh;
	}

	/// <summary>
	/// A separate model drawn on one of the body's proxies: the head or a backpack.
	/// The level closest to each body level is built once and shared.
	/// </summary>
	sealed class WornPart( ModelLoader loader, OdolModel model, string proxyPath, string[] bodyBones, string anchorBone, string skin = null, string expression = null )
	{
		readonly int[] lods = model.VisualLods.ToArray();
		readonly Dictionary<(OdolModel.Proxy, int), Mesh[]> built = [];

		public Mesh[] MeshesFor( OdolModel.Proxy proxy, float resolution )
		{
			if ( proxy.Path != proxyPath || lods.Length == 0 )
				return [];

			int lod = lods.MinBy( i => Math.Abs( model.Resolutions[i] - resolution ) );
			if ( !built.TryGetValue( (proxy, lod), out var meshes ) )
				built[(proxy, lod)] = meshes = loader.BuildWornPart( proxy, bodyBones, model, lod, anchorBone, skin, expression );

			return meshes;
		}
	}

	/// <summary>
	/// The head a soldier's face config selects, falling back to the model named by the proxy.
	/// </summary>
	WornPart FindHead( OdolModel.MeshData body, CharacterFaces.Face face, string skin, string[] bodyBones )
	{
		string proxy = Host.Profile.HeadProxy;
		if ( !body.Proxies.Any( p => p.Path == proxy ) )
			return null;

		var head = (face is null ? null : Host.Find( face.Model )) ?? Host.Find( proxy + ".p3d" );
		if ( head is null )
			return null;

		return new WornPart( this, new OdolModel( head.Read() ), proxy, bodyBones, "head", skin, face?.Neutral );
	}

	WornPart FindBackpack( string[] bodyBones )
	{
		if ( options.Backpack is null || Host.Profile.BackpackProxy is not { } proxy )
			return null;

		if ( Host.FindContent( options.Backpack ) is not { } backpack )
			return null;

		return new WornPart( this, new OdolModel( backpack.Read() ), proxy, bodyBones, "spine3" );
	}

	/// <summary>
	/// The HHL atlas covers the head, hands and legs. Distant bodies bake the face into their own mesh.
	/// </summary>
	static string SkinTexture( string path, string skin ) =>
		skin is not null && path.Contains( "/hhl/hhl_", StringComparison.Ordinal ) ? skin : path;

	/// <summary>
	/// Moves a worn model onto its proxy and binds it to the body's skeleton. Vertices weighted
	/// to bones the body doesn't have follow <paramref name="anchorBone"/> instead.
	/// </summary>
	Mesh[] BuildWornPart( OdolModel.Proxy proxy, string[] bodyBones, OdolModel model, int lod, string anchorBone, string skin, string neutral )
	{
		int anchor = Array.IndexOf( bodyBones, anchorBone );

		// The head is posed with its neutral expression, since nothing animates the face.
		var expression = anchorBone == "head" && model.BoneNames.Length > 0 ? Host.ExpressionFor( neutral ) : null;
		var data = model.ReadLod( lod, skinned: anchor >= 0 || expression is not null );
		expression?.Apply( model, data );

		if ( anchor < 0 )
		{
			data = data with { Skin = null };
		}
		else if ( data.Skin is null )
		{
			// An unbinarized part has no weights. It follows the anchor rigidly.
			var rigid = new (uint, uint)[data.Positions.Length];
			Array.Fill( rigid, (0u, 255u) );
			data = data with { Skin = rigid };
		}

		// An unbinarized model hands out its cached mesh, and each body level moves its own copy.
		data = data with { Positions = data.Positions.ToArray(), Normals = data.Normals.ToArray() };

		for ( int i = 0; i < data.Positions.Length; ++i )
			data.Positions[i] = proxy.Origin + proxy.Direction( data.Positions[i] + model.ModelCenter );
		for ( int i = 0; i < data.Normals.Length; ++i )
			data.Normals[i] = Vec3.Normalize( proxy.Direction( data.Normals[i] ) );

		if ( anchor >= 0 )
		{
			var remap = model.BoneNames.Select( name => Array.FindIndex( bodyBones, bone => bone.Equals( name, StringComparison.OrdinalIgnoreCase ) ) ).ToArray();
			for ( int i = 0; i < data.Skin.Length; i++ )
			{
				var (bones, weights) = data.Skin[i];
				uint mapped = 0;
				for ( int shift = 0; shift < 32; shift += 8 )
				{
					uint slot = (bones >> shift) & 255;
					int bone = slot < remap.Length && remap[slot] >= 0 ? remap[slot] : anchor;
					mapped |= (uint)bone << shift;
				}

				data.Skin[i] = (mapped, weights);
			}
		}

		return data.Sections.Where( section => !section.IsEmpty && section.Texture.Length > 0 )
			.GroupBy( section => (section.Texture, section.Multi) )
			.Select( group =>
			{
				var (texture, material) = group.Key;
				bool skinMaterial = skin is not null && material?.Kind == OdolModel.MaterialKind.Skin;
				return BuildMesh( data, group, Host.Surface( skinMaterial ? skin : SkinTexture( texture, skin ), material ) );
			} ).ToArray();
	}
}
