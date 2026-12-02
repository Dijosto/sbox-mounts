using Cyberpunk2077.Red;

namespace Cyberpunk2077;

/// <summary>
/// Converts CMesh resources (.mesh) to static models: every LOD of the render mesh blob, one engine mesh per
/// render chunk and LOD, with the first appearance's materials. Skinned meshes come out in their bind pose.
/// </summary>
/// <remarks>
/// Work is split in two: describing a mesh parses and decodes everything and is thread-safe, while building the model
/// and its materials must run on the main thread. The mount's <see cref="ModelCache"/> does both, once per mesh.
/// </remarks>
internal static class MeshConverter
{
	/// <summary>
	/// <see cref="Lods"/>: the model LOD levels the chunk is drawn in, as a bit mask; 0 for every level.
	/// <see cref="Weights"/>: the vertices' bone influences, for meshes prepared to stay skinned.
	/// <see cref="Chunk"/>: the render chunk it was decoded from, which components can hide.
	/// </summary>
	internal sealed record Part( Vertex[] Vertices, int[] Indices, BBox Bounds, int MaterialSlot, bool TwoSided, int Lods, RenderMeshDecoder.BoneWeights[] Weights = null, int Chunk = 0 );

	/// <summary>
	/// A chunk's material, by the name it goes by in messages. No description when it couldn't be read; the fallback
	/// material is drawn then.
	/// </summary>
	internal sealed record MaterialSlot( string Name, MaterialDescription Description )
	{
		public bool Hidden => Description?.Hidden == true;
	}

	/// <summary>
	/// A mesh decoded and ready to build. <see cref="Textures"/> and <see cref="Masks"/>: everything the drawn
	/// chunks' materials sample, which must be held in the mount's <see cref="TextureCache"/> from before the model is
	/// built for as long as it's drawn.
	/// </summary>
	internal sealed record MeshDescription( string Name, BBox Bounds, IReadOnlyList<Part> Parts, IReadOnlyList<MaterialSlot> Materials,
		IReadOnlyList<RedResourceRef> Textures, IReadOnlyList<MultilayerMaskTexture> Masks, IReadOnlyList<float> LodSwitches );

	/// <summary>
	/// What drawing a model's copies directly takes: the camera distances in inches its LODs start at (see
	/// <see cref="LodDistances"/>), and whether every material is opaque, so all of its draws belong in the opaque pass.
	/// </summary>
	internal sealed record DrawInfo( float[] LodDistances, bool Opaque );

	/// <summary>
	/// s&amp;box picks a LOD by comparing its switch value with 100 · tan( fov / 2 ) · distance / viewport width
	/// (Source's "50 over the pixel width of a half unit sphere"). At 1920 pixels and a 90 degree field of view
	/// that's 100 / 1920 per inch.
	/// </summary>
	const float SwitchPerInch = 100f / 1920f;

	/// <summary>
	/// The game's LOD distances are meters at its own quality scale, which runs further than the raw values on PC:
	/// doubling them matches the high preset, so detail holds through the near and middle distance as in the game.
	/// </summary>
	const float SwitchPerMeter = SwitchPerInch * RedSpace.MetersToInches * 2f;

	/// <summary>
	/// Without stored distances, LOD n switches at this many bounding radii times n.
	/// </summary>
	const float RadiiPerLod = 12f;

	const int MaxLods = 8;
	const float NeverSwitch = 1e9f;

	/// <summary>
	/// How to draw a described mesh's copies directly.
	/// </summary>
	public static DrawInfo DrawInfoFor( MeshDescription description )
	{
		var opaque = description.Parts.All( p => description.Materials[p.MaterialSlot]?.Description is not { Translucent: true } );
		return new DrawInfo( LodDistances( description.LodSwitches ), opaque );
	}

	/// <summary>
	/// The camera distances in inches the engine switches to each LOD at, under the same view assumptions as the
	/// switch values. LOD 0 starts at 0.
	/// </summary>
	internal static float[] LodDistances( IReadOnlyList<float> switches )
	{
		var distances = new float[switches.Count];
		for ( var lod = 1; lod < distances.Length; lod++ )
			distances[lod] = switches[lod] / SwitchPerInch;

		return distances;
	}

	/// <summary>
	/// Thread-safe. Decodes a mesh that isn't a resource of its own (embedded in a sector) or must be deformed, and
	/// describes its materials. Not shared: each caller builds its own model from the result.
	/// </summary>
	/// <param name="skin">Per-bone transforms applied to the vertices in game space, or null.</param>
	/// <param name="bounds">The model's bounds in engine space, when known better than the mesh's own box.</param>
	/// <param name="weights">Keep the vertices' bone influences, for a mesh that stays skinned.</param>
	/// <param name="appearance">The mesh appearance whose materials to use, rather than its first.</param>
	public static MeshDescription Prepare( GameMount mount, RedObject mesh, string name, RedMatrix[] skin, BBox? bounds, bool weights = false, string appearance = null ) =>
		Describe( mount, mesh, name, name, skin, bounds, weights, appearance );

	/// <summary>
	/// A mesh resource's CMesh, with the resources it embeds made available for as long as the mount is mounted.
	/// Null if it's not in the archives.
	/// </summary>
	public static RedObject Open( GameMount mount, RedResourceRef resource )
	{
		var file = mount.OpenCr2w( resource );
		if ( file is null ) return null;

		mount.RegisterEmbedded( file );
		return file.Root;
	}

	/// <summary>
	/// Thread-safe. Decodes a mesh resource's CMesh and describes its materials (multilayer masks included). The
	/// resources the mesh embeds must be available (<see cref="GameMount.RegisterEmbedded"/>).
	/// </summary>
	public static MeshDescription Describe( GameMount mount, RedObject mesh, RedResourceRef resource )
	{
		var name = resource.Path is null ? $"cyberpunk2077/0x{resource.Hash:x16}" : ResourcePath.ToMountPath( resource.Path );
		return Describe( mount, mesh, name, resource.ToString(), null, null, false );
	}

	static MeshDescription Describe( GameMount mount, RedObject mesh, string name, string resource, RedMatrix[] skin, BBox? knownBounds, bool weights, string appearance = null )
	{
		if ( mesh?.Type != "CMesh" ) throw new InvalidDataException( $"{resource} is a {mesh?.Type ?? "empty file"}, not a CMesh." );

		var blob = mesh.Object( "renderResourceBlob" );
		if ( blob?.Type != "rendRenderMeshBlob" ) throw new NotSupportedException( $"{resource} has no render mesh blob ({blob?.Type ?? "none"})." );

		var header = blob.Object( "header" ) ?? throw new InvalidDataException( $"{resource} has no render mesh header." );
		var renderBuffer = blob.Buffer( "renderBuffer" ) ?? throw new InvalidDataException( $"{resource} has no render buffer." );
		var materials = new MeshMaterials( mount, mesh, name, appearance );
		var firstLod = MostDetailedLod( header.Objects( "renderChunkInfos" ) );

		// The render buffer is only read from here, and can be megabytes: it goes through scratch memory
		List<Part> parts;
		var buffer = Scratch.Rent( renderBuffer.Size );
		try
		{
			renderBuffer.ReadInto( buffer );
			parts = DecodeParts( header, buffer.AsSpan( 0, renderBuffer.Size ), materials, firstLod, resource, skin, weights );
		}
		finally
		{
			Scratch.Return( buffer );
		}

		// Only the materials of drawn chunks are built, so only their textures are needed.
		var textures = new Dictionary<ulong, RedResourceRef>();
		var masks = new List<MultilayerMaskTexture>();
		foreach ( var slot in parts.Select( p => p.MaterialSlot ).Distinct() )
		{
			if ( materials.Slots[slot]?.Description is not { } material ) continue;

			foreach ( var texture in material.Textures() )
				textures.TryAdd( texture.Hash, texture );

			if ( material.Multilayer?.Mask is { } mask && !masks.Contains( mask ) )
				masks.Add( mask );
		}

		// Shadow-only meshes and meshes whose chunks are all hidden come out as models with nothing to draw.
		// A deformed mesh's own box is its undeformed one; its placement's box replaces it.
		var bounds = knownBounds is not { } known ? Bounds( mesh, parts )
			: parts.Count > 0 ? BBox.FromBoxes( parts.Select( p => p.Bounds ) ).AddBBox( known ) : known;
		var lodDistances = header.Array( "renderLODs" ).Count > 0 ? header.Array( "renderLODs" ) : mesh.Array( "lodLevelInfo" );
		return new MeshDescription( name, bounds, parts, materials.Slots, textures.Values.ToArray(), masks, LodSwitches( parts, lodDistances, firstLod, bounds ) );
	}

	/// <summary>
	/// The chunks drawn in the scene, decoded from the render buffer.
	/// </summary>
	static List<Part> DecodeParts( RedObject header, ReadOnlySpan<byte> buffer, MeshMaterials materials, int firstLod, string resource, RedMatrix[] skin, bool weights )
	{
		var quantization = new RenderMeshDecoder.Quantization( header.Vector( "quantizationScale" ), header.Vector( "quantizationOffset" ) );
		var chunks = header.Objects( "renderChunkInfos" ).ToList();
		var parts = new List<Part>();

		for ( var i = 0; i < chunks.Count; i++ )
		{
			var chunk = chunks[i];
			if ( !RendersInScene( chunk ) || chunk.Integer( "numVertices" ) <= 0 ) continue;

			// Model LOD 0 is the mesh's most detailed one, whichever bit that is.
			var lods = chunk.Has( "lodMask" ) ? (int)((chunk.Integer( "lodMask" ) >> firstLod) & 0xff) : 0;
			if ( chunk.Has( "lodMask" ) && lods == 0 ) continue;

			var slot = materials.SlotForChunk( i );
			if ( materials.Slots[slot]?.Hidden == true ) continue;

			RenderMeshDecoder.Geometry geometry;
			try
			{
				geometry = RenderMeshDecoder.Decode( header, chunk, buffer, quantization, skin, weights );
			}
			catch ( NotSupportedException e )
			{
				Log.Warning( $"Skipping render chunk {i} of {resource}: {e.Message}" );
				continue;
			}

			var twoSided = chunk.Get<string[]>( "renderMask" )?.Contains( "MCF_IsTwoSided" ) == true;
			parts.Add( new Part( geometry.Vertices, geometry.Indices, geometry.Bounds, slot, twoSided, lods, geometry.Weights, i ) );
		}

		return parts;
	}

	/// <summary>
	/// Main thread. The description's textures must be held in the <see cref="TextureCache"/> the materials sample.
	/// </summary>
	/// <param name="acquired">
	/// Receives the description of each material taken from <paramref name="materials"/>, for the caller to release
	/// once the model is no longer drawn.
	/// </param>
	public static Model Build( MaterialCache materials, MeshDescription description, List<MaterialDescription> acquired )
	{
		var built = new Dictionary<(int Slot, bool TwoSided), Material>();
		var builder = Model.Builder.WithName( description.Name ).WithViewBounds( description.Bounds );
		// Levels past the mesh's own are never picked; the builder's defaults would switch to them.
		for ( var lod = 1; lod < MaxLods; lod++ )
			builder.WithLodDistance( lod, lod < description.LodSwitches.Count ? description.LodSwitches[lod] : NeverSwitch );

		foreach ( var part in description.Parts )
		{
			if ( !built.TryGetValue( (part.MaterialSlot, part.TwoSided), out var material ) )
				built[(part.MaterialSlot, part.TwoSided)] = material = AcquireMaterial( materials, description.Materials[part.MaterialSlot], part.TwoSided, acquired );

			var mesh = new Mesh( material );
			mesh.CreateVertexBuffer<Vertex>( part.Vertices.Length, part.Vertices );
			mesh.CreateIndexBuffer( part.Indices.Length, part.Indices );
			mesh.Bounds = part.Bounds;

			// The engine keeps eight LOD levels whatever the model uses, so the coarsest LOD stays up beyond it.
			var lods = part.Lods == 0 ? 0xff : part.Lods;
			var coarsest = description.LodSwitches.Count - 1;
			if ( (lods & (1 << coarsest)) != 0 ) lods |= 0xff << coarsest & 0xff;

			if ( lods == 0xff )
			{
				builder.AddMesh( mesh );
				continue;
			}

			for ( var lod = 0; lod < MaxLods; lod++ )
				if ( (lods & (1 << lod)) != 0 ) builder.AddMesh( mesh, lod );
		}

		return builder.Create();
	}

	/// <summary>
	/// A chunk's material from the cache, drawn from both sides for a two-sided chunk whatever the material says.
	/// The fallback material if it has no description or can't be built.
	/// </summary>
	static Material AcquireMaterial( MaterialCache materials, MaterialSlot slot, bool twoSided, List<MaterialDescription> acquired )
	{
		if ( slot?.Description is not { } description ) return MaterialConverter.Fallback;

		if ( twoSided && !description.TwoSided ) description = description with { TwoSided = true };

		try
		{
			var material = materials.Acquire( description );
			acquired.Add( description );
			return material;
		}
		catch ( Exception e )
		{
			Log.Warning( e, $"Couldn't build material {slot.Name}" );
			return MaterialConverter.Fallback;
		}
	}

	/// <summary>
	/// The index of the lowest LOD bit any chunk has. Chunks without a mask are in every LOD.
	/// </summary>
	static int MostDetailedLod( IEnumerable<RedObject> chunks )
	{
		var all = chunks.Where( c => c.Has( "lodMask" ) ).Aggregate( 0L, ( mask, c ) => mask | c.Integer( "lodMask" ) );
		if ( all == 0 ) return 0;

		var first = 0;
		while ( (all & (1L << first)) == 0 ) first++;
		return first;
	}

	/// <summary>
	/// Switch values for model LODs 0..n. The game stores each LOD's start distance in meters (renderLODs,
	/// lodLevelInfo); LODs without a usable distance are spaced by the mesh's size.
	/// </summary>
	static float[] LodSwitches( List<Part> parts, IReadOnlyList<object> distances, int firstLod, BBox bounds )
	{
		var used = parts.Aggregate( 0, ( mask, p ) => mask | p.Lods );
		var count = 1;
		while ( count < MaxLods && (used >> count) != 0 ) count++;

		var radius = Math.Max( bounds.Size.Length / 2 / RedSpace.MetersToInches, 0.1f );
		var switches = new float[count];
		for ( var lod = 1; lod < count; lod++ )
		{
			var meters = distances.ElementAtOrDefault( lod + firstLod ) switch
			{
				float f => f,
				double d => (float)d,
				_ => 0f,
			};

			if ( meters <= 0 ) meters = radius * RadiiPerLod * lod;
			switches[lod] = Math.Max( meters * SwitchPerMeter, switches[lod - 1] + 0.01f );
		}

		return switches;
	}

	/// <summary>
	/// Shadow proxies and other chunks that aren't drawn in the scene. A missing mask is the default, drawn.
	/// </summary>
	static bool RendersInScene( RedObject chunk ) => chunk.Get<string[]>( "renderMask" ) is not { } mask || mask.Contains( "MCF_RenderInScene" );

	/// <summary>
	/// The mesh's own bounding box, grown to cover the decoded chunks.
	/// </summary>
	static BBox Bounds( RedObject mesh, List<Part> parts )
	{
		BBox? bounds = parts.Count > 0 ? BBox.FromBoxes( parts.Select( p => p.Bounds ) ) : null;
		if ( mesh.Object( "boundingBox" ) is not { } box ) return bounds ?? default;

		var a = RedSpace.Position( box.Vector( "Min" ) );
		var b = RedSpace.Position( box.Vector( "Max" ) );
		var meshBounds = new BBox( Vector3.Min( a, b ), Vector3.Max( a, b ) );
		return bounds?.AddBBox( meshBounds ) ?? meshBounds;
	}

	/// <summary>
	/// Resolves chunk material names through an appearance (the named one, or else the first) and the mesh's material
	/// entries.
	/// </summary>
	sealed class MeshMaterials( GameMount mount, RedObject mesh, string meshName, string appearance )
	{
		readonly List<string> _chunkMaterials = (mesh.Objects( "appearances" ).FirstOrDefault( a => appearance is not null && a.String( "name" ) == appearance )
			?? mesh.Objects( "appearances" ).FirstOrDefault())?.Array( "chunkMaterials" ).OfType<string>().ToList() ?? [];
		readonly List<RedObject> _entries = mesh.Objects( "materialEntries" ).ToList();
		readonly Dictionary<string, int> _slotsByName = new( StringComparer.Ordinal );
		readonly List<MaterialSlot> _slots = [];

		public IReadOnlyList<MaterialSlot> Slots => _slots;

		public int SlotForChunk( int chunk )
		{
			var name = chunk < _chunkMaterials.Count ? _chunkMaterials[chunk] : _entries.ElementAtOrDefault( chunk )?.String( "name" );
			name ??= "";

			if ( _slotsByName.TryGetValue( name, out var slot ) ) return slot;

			_slots.Add( Resolve( name ) );
			return _slotsByName[name] = _slots.Count - 1;
		}

		MaterialSlot Resolve( string name )
		{
			var entry = _entries.FirstOrDefault( e => e.String( "name" ) == name );
			if ( entry is null ) return null;

			var index = (int)entry.Integer( "index" );
			if ( !entry.Bool( "isLocalInstance" ) )
			{
				var external = mesh.Array( "externalMaterials" );
				if ( external.Count == 0 ) external = mesh.Array( "preloadExternalMaterials" );
				if ( external.ElementAtOrDefault( index ) is not RedResourceRef { IsEmpty: false } reference ) return null;

				try
				{
					return new MaterialSlot( reference.ToString(), MaterialConverter.Describe( mount, reference ) );
				}
				catch ( Exception e )
				{
					Log.Warning( e, $"Couldn't read material {reference} of {meshName}" );
					return null;
				}
			}

			try
			{
				return LocalMaterial( index ) is { } material
					? new MaterialSlot( $"{meshName}/{name}", MaterialConverter.Describe( mount, material ) )
					: null;
			}
			catch ( Exception e )
			{
				Log.Warning( e, $"Couldn't read material {name} of {meshName}" );
				return null;
			}
		}

		/// <summary>
		/// Local materials live in the material buffer (each entry a CR2W file or RED package), or as objects of
		/// the mesh file itself.
		/// </summary>
		RedObject LocalMaterial( int index )
		{
			var buffer = mesh.Object( "localMaterialBuffer" );
			var headers = buffer?.Objects( "rawDataHeaders" ).ToList();
			if ( buffer?.Buffer( "rawData" ) is { } raw && headers is { Count: > 0 } )
			{
				if ( index >= headers.Count ) return null;

				var data = raw.Data;
				var offset = headers[index].Integer( "offset" );
				var size = headers[index].Integer( "size" );
				if ( offset < 0 || size <= 0 || offset + size > data.Length ) throw new InvalidDataException( $"Local material {index} lies outside the material buffer." );

				var bytes = data.AsSpan( (int)offset, (int)size ).ToArray();
				return IsCr2w( bytes ) ? Cr2wFile.Read( bytes ).Root : RedPackage.Read( bytes ).FirstOrDefault();
			}

			return mesh.Array( "preloadLocalMaterialInstances" ).ElementAtOrDefault( index ) as RedObject
				?? mesh.Array( "localMaterialInstances" ).ElementAtOrDefault( index ) as RedObject;
		}

		static bool IsCr2w( ReadOnlySpan<byte> data ) => data.Length >= 4 && data[0] == 'C' && data[1] == 'R' && data[2] == '2' && data[3] == 'W';
	}
}
