using Cyberpunk2077.Red;
using System.Collections.Concurrent;

namespace Cyberpunk2077;

/// <summary>
/// Converts CMesh resources (.mesh) to static models: every LOD of the render mesh blob, one engine mesh per
/// render chunk and LOD, with the first appearance's materials. Skinned meshes come out in their bind pose.
/// </summary>
/// <remarks>
/// Work is split in two: <see cref="Describe"/> parses and decodes everything and is thread-safe, while
/// building the model and its materials must run on the main thread. <see cref="Prefetch"/> runs the first part
/// ahead of time, so loading many meshes (world sectors) can decode in parallel.
/// </remarks>
internal static class MeshConverter
{
	/// <summary>
	/// <see cref="Lods"/>: the model LOD levels the chunk is drawn in, as a bit mask; 0 for every level.
	/// <see cref="Weights"/>: the vertices' bone influences, for meshes prepared to stay skinned.
	/// </summary>
	internal sealed record Part( Vertex[] Vertices, int[] Indices, BBox Bounds, int MaterialSlot, bool TwoSided, int Lods, RenderMeshDecoder.BoneWeights[] Weights = null );

	/// <summary>
	/// A chunk's material: a material resource (<see cref="External"/> set) or one embedded in the mesh, and its
	/// description. No description when it couldn't be read; the fallback material is drawn then.
	/// </summary>
	internal sealed record MaterialSlot( RedResourceRef External, MaterialDescription Description )
	{
		public bool Hidden => Description?.Hidden == true;
	}

	/// <summary>
	/// <see cref="Textures"/>: every texture the materials will load, for prefetching.
	/// </summary>
	internal sealed record MeshDescription( string Name, BBox Bounds, IReadOnlyList<Part> Parts, IReadOnlyList<MaterialSlot> Materials, IReadOnlyList<RedResourceRef> Textures,
		IReadOnlyList<float> LodSwitches );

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

	static readonly ConcurrentDictionary<(GameMount Mount, ulong Hash), MeshDescription> Prefetched = new();

	/// <summary>
	/// Main thread. Uses the prefetched description when there is one.
	/// </summary>
	public static Model Load( GameMount mount, RedResourceRef resource ) => Load( mount, resource, out _ );

	/// <summary>
	/// Main thread. Uses the prefetched description when there is one.
	/// </summary>
	public static Model Load( GameMount mount, RedResourceRef resource, out DrawInfo info )
	{
		var description = Prefetched.TryRemove( (mount, resource.Hash), out var prefetched ) ? prefetched : Describe( mount, resource );
		var model = Build( mount, description );
		info = new DrawInfo( LodDistances( description.LodSwitches ), model.Materials.All( m => m.GetFeature( "F_TRANSLUCENT" ) == 0 ) );
		return model;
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
	/// Thread-safe. Parses and decodes a mesh, describes its materials (multilayer masks included) and prefetches
	/// their textures, so the main-thread <see cref="Load(GameMount, RedResourceRef)"/> through <see cref="GameMount.GetModel(RedResourceRef)"/>
	/// only creates GPU resources. Only prefetch meshes that will be loaded; failures are left for that load to report.
	/// </summary>
	public static void Prefetch( GameMount mount, RedResourceRef resource )
	{
		if ( resource is null || resource.IsEmpty || Prefetched.ContainsKey( (mount, resource.Hash) ) ) return;

		try
		{
			var description = Describe( mount, resource );
			if ( !Prefetched.TryAdd( (mount, resource.Hash), description ) ) return;

			foreach ( var texture in description.Textures )
				TextureConverter.Prefetch( mount, texture );
		}
		catch ( Exception )
		{
			// Load converts again and logs the failure through the mount's cache.
		}
	}

	/// <summary>
	/// Drop one prefetched mesh that won't be loaded after all, e.g. its sector streamed out before it was built,
	/// with the textures it prefetched. A texture shared with another prefetched mesh is dropped too; that mesh then
	/// decodes it when it loads.
	/// </summary>
	public static void DiscardPrefetched( GameMount mount, RedResourceRef resource )
	{
		if ( resource is null || !Prefetched.TryRemove( (mount, resource.Hash), out var description ) ) return;

		foreach ( var texture in description.Textures )
			TextureConverter.DiscardPrefetched( mount, texture );
	}

	/// <summary>
	/// Drop prefetched meshes that were never loaded. Call when the mount shuts down.
	/// </summary>
	public static void ClearPrefetched( GameMount mount )
	{
		foreach ( var key in Prefetched.Keys.Where( k => k.Mount == mount ) )
			Prefetched.TryRemove( key, out _ );
	}

	/// <summary>
	/// Thread-safe. Decodes a mesh that isn't a resource of its own (embedded in a sector) or must be deformed, and
	/// prefetches its textures. Not cached: build it with <see cref="Build(GameMount, MeshDescription)"/> on the main
	/// thread, or drop it with <see cref="Discard"/>.
	/// </summary>
	/// <param name="skin">Per-bone transforms applied to the vertices in game space, or null.</param>
	/// <param name="bounds">The model's bounds in engine space, when known better than the mesh's own box.</param>
	/// <param name="weights">Keep the vertices' bone influences, for a mesh that stays skinned.</param>
	public static MeshDescription Prepare( GameMount mount, RedObject mesh, string name, RedMatrix[] skin, BBox? bounds, bool weights = false )
	{
		var description = Describe( mount, mesh, name, name, skin, bounds, weights );
		foreach ( var texture in description.Textures )
			TextureConverter.Prefetch( mount, texture );

		return description;
	}

	/// <summary>
	/// Drops the textures a <see cref="Prepare"/>d mesh prefetched, when it won't be built after all.
	/// </summary>
	public static void Discard( GameMount mount, MeshDescription description )
	{
		foreach ( var texture in description.Textures )
			TextureConverter.DiscardPrefetched( mount, texture );
	}

	/// <summary>
	/// A mesh resource's CMesh, with the resources it embeds made available. Null if it's not in the archives.
	/// </summary>
	public static RedObject Open( GameMount mount, RedResourceRef resource )
	{
		var file = mount.OpenCr2w( resource );
		if ( file is null ) return null;

		mount.RegisterEmbedded( file );
		return file.Root;
	}

	static MeshDescription Describe( GameMount mount, RedResourceRef resource )
	{
		var mesh = Open( mount, resource ) ?? throw new FileNotFoundException( $"Mesh {resource} isn't in the archives." );
		var name = resource.Path is null ? $"cyberpunk2077/0x{resource.Hash:x16}" : ResourcePath.ToMountPath( resource.Path );
		return Describe( mount, mesh, name, resource.ToString(), null, null, false );
	}

	static MeshDescription Describe( GameMount mount, RedObject mesh, string name, string resource, RedMatrix[] skin, BBox? knownBounds, bool weights )
	{
		if ( mesh?.Type != "CMesh" ) throw new InvalidDataException( $"{resource} is a {mesh?.Type ?? "empty file"}, not a CMesh." );

		var blob = mesh.Object( "renderResourceBlob" );
		if ( blob?.Type != "rendRenderMeshBlob" ) throw new NotSupportedException( $"{resource} has no render mesh blob ({blob?.Type ?? "none"})." );

		var header = blob.Object( "header" ) ?? throw new InvalidDataException( $"{resource} has no render mesh header." );
		var buffer = blob.Buffer( "renderBuffer" )?.Data ?? throw new InvalidDataException( $"{resource} has no render buffer." );
		var quantization = new RenderMeshDecoder.Quantization( header.Vector( "quantizationScale" ), header.Vector( "quantizationOffset" ) );

		var materials = new MeshMaterials( mount, mesh, name );
		var chunks = header.Objects( "renderChunkInfos" ).ToList();
		var firstLod = MostDetailedLod( chunks );
		var parts = new List<Part>();

		for ( var i = 0; i < chunks.Count; i++ )
		{
			var chunk = chunks[i];
			if ( !RendersInScene( chunk ) ) continue;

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
			parts.Add( new Part( geometry.Vertices, geometry.Indices, geometry.Bounds, slot, twoSided, lods, geometry.Weights ) );
		}

		// Only the materials of drawn chunks are built, so only their textures are prefetched.
		var textures = new Dictionary<ulong, RedResourceRef>();
		foreach ( var slot in parts.Select( p => p.MaterialSlot ).Distinct() )
			foreach ( var texture in materials.Slots[slot]?.Description?.Textures() ?? [] )
				textures.TryAdd( texture.Hash, texture );

		// Shadow-only meshes and meshes whose chunks are all hidden come out as models with nothing to draw.
		// A deformed mesh's own box is its undeformed one; its placement's box replaces it.
		var bounds = knownBounds is not { } known ? Bounds( mesh, parts )
			: parts.Count > 0 ? BBox.FromBoxes( parts.Select( p => p.Bounds ) ).AddBBox( known ) : known;
		var lodDistances = header.Array( "renderLODs" ).Count > 0 ? header.Array( "renderLODs" ) : mesh.Array( "lodLevelInfo" );
		return new MeshDescription( name, bounds, parts, materials.Slots, textures.Values.ToArray(), LodSwitches( parts, lodDistances, firstLod, bounds ) );
	}

	/// <summary>
	/// Main thread.
	/// </summary>
	public static Model Build( GameMount mount, MeshDescription description )
	{
		var used = description.Parts.Select( p => p.MaterialSlot ).ToHashSet();
		var materials = description.Materials.Select( ( slot, i ) => used.Contains( i ) ? BuildMaterial( mount, slot ) : null ).ToArray();
		var twoSided = new Dictionary<Material, Material>();
		var builder = Model.Builder.WithName( description.Name ).WithViewBounds( description.Bounds );
		// Levels past the mesh's own are never picked; the builder's defaults would switch to them.
		for ( var lod = 1; lod < MaxLods; lod++ )
			builder.WithLodDistance( lod, lod < description.LodSwitches.Count ? description.LodSwitches[lod] : NeverSwitch );

		foreach ( var part in description.Parts )
		{
			var material = materials[part.MaterialSlot];
			if ( part.TwoSided && material.GetFeature( "F_RENDER_BACKFACES" ) == 0 )
			{
				if ( !twoSided.TryGetValue( material, out var copy ) )
				{
					copy = material.CreateCopy();
					copy.SetFeature( "F_RENDER_BACKFACES", 1 );
					twoSided[material] = copy;
				}

				material = copy;
			}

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

	internal static Material BuildMaterial( GameMount mount, MaterialSlot slot )
	{
		if ( slot?.External is { } external ) return mount.GetMaterial( external ) ?? MaterialConverter.Fallback;
		if ( slot?.Description is not { } local ) return MaterialConverter.Fallback;

		try
		{
			return MaterialConverter.Build( mount, local );
		}
		catch ( Exception e )
		{
			Log.Warning( e, $"Couldn't build material {local.Name}" );
			return MaterialConverter.Fallback;
		}
	}

	/// <summary>
	/// The index of the lowest LOD bit any chunk has. Chunks without a mask are in every LOD.
	/// </summary>
	static int MostDetailedLod( List<RedObject> chunks )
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
	/// Resolves chunk material names through the first appearance and the mesh's material entries.
	/// </summary>
	sealed class MeshMaterials( GameMount mount, RedObject mesh, string meshName )
	{
		readonly List<string> _chunkMaterials = mesh.Objects( "appearances" ).FirstOrDefault()?.Array( "chunkMaterials" ).OfType<string>().ToList() ?? [];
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
					return new MaterialSlot( reference, MaterialConverter.Describe( mount, reference ) );
				}
				catch ( Exception )
				{
					// Building it through the mount's cache reports the failure and falls back.
					return new MaterialSlot( reference, null );
				}
			}

			try
			{
				return LocalMaterial( index ) is { } material
					? new MaterialSlot( null, MaterialConverter.Describe( mount, material, $"{meshName}/{name}" ) )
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
