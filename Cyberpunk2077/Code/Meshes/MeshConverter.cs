using Cyberpunk2077.Red;
using System.Collections.Concurrent;

namespace Cyberpunk2077;

/// <summary>
/// Converts CMesh resources (.mesh) to static models: the most detailed LOD of the render mesh blob, one engine
/// mesh per render chunk, with the first appearance's materials. Skinned meshes come out in their bind pose.
/// </summary>
/// <remarks>
/// Work is split in two: <see cref="Describe"/> parses and decodes everything and is thread-safe, while
/// building the model and its materials must run on the main thread. <see cref="Prefetch"/> runs the first part
/// ahead of time, so loading many meshes (world sectors) can decode in parallel.
/// </remarks>
internal static class MeshConverter
{
	sealed record Part( Vertex[] Vertices, int[] Indices, BBox Bounds, int MaterialSlot, bool TwoSided );

	/// <summary>
	/// A chunk's material: a material resource, or one embedded in the mesh. Neither when it couldn't be found.
	/// </summary>
	sealed record MaterialSlot( RedResourceRef External, MaterialDescription Local );

	sealed record MeshDescription( string Name, BBox Bounds, IReadOnlyList<Part> Parts, IReadOnlyList<MaterialSlot> Materials );

	static readonly ConcurrentDictionary<(GameMount Mount, ulong Hash), MeshDescription> Prefetched = new();

	/// <summary>
	/// Main thread. Uses the prefetched description when there is one.
	/// </summary>
	public static Model Load( GameMount mount, RedResourceRef resource )
	{
		var description = Prefetched.TryRemove( (mount, resource.Hash), out var prefetched ) ? prefetched : Describe( mount, resource );
		return Build( mount, description );
	}

	/// <summary>
	/// Thread-safe. Parses and decodes a mesh and describes its materials, ready for the main-thread
	/// <see cref="Load"/> through <see cref="GameMount.GetModel(RedResourceRef)"/>. Only prefetch meshes that
	/// will be loaded; failures are left for that load to report.
	/// </summary>
	public static void Prefetch( GameMount mount, RedResourceRef resource )
	{
		if ( resource is null || resource.IsEmpty || Prefetched.ContainsKey( (mount, resource.Hash) ) ) return;

		try
		{
			var description = Describe( mount, resource );
			foreach ( var external in description.Materials.Select( m => m?.External ).Where( r => r is not null ) )
				MaterialConverter.Describe( mount, external );

			Prefetched.TryAdd( (mount, resource.Hash), description );
		}
		catch ( Exception )
		{
			// Load converts again and logs the failure through the mount's cache.
		}
	}

	/// <summary>
	/// Drop one prefetched mesh that won't be loaded after all, e.g. its sector streamed out before it was built.
	/// </summary>
	public static void DiscardPrefetched( GameMount mount, RedResourceRef resource ) => Prefetched.TryRemove( (mount, resource.Hash), out _ );

	/// <summary>
	/// Drop prefetched meshes that were never loaded. Call when the mount shuts down.
	/// </summary>
	public static void ClearPrefetched( GameMount mount )
	{
		foreach ( var key in Prefetched.Keys.Where( k => k.Mount == mount ) )
			Prefetched.TryRemove( key, out _ );
	}

	static MeshDescription Describe( GameMount mount, RedResourceRef resource )
	{
		var file = mount.OpenCr2w( resource ) ?? throw new FileNotFoundException( $"Mesh {resource} isn't in the archives." );
		var mesh = file.Root;
		if ( mesh?.Type != "CMesh" ) throw new InvalidDataException( $"{resource} is a {mesh?.Type ?? "empty file"}, not a CMesh." );

		var blob = mesh.Object( "renderResourceBlob" );
		if ( blob?.Type != "rendRenderMeshBlob" ) throw new NotSupportedException( $"{resource} has no render mesh blob ({blob?.Type ?? "none"})." );

		var header = blob.Object( "header" ) ?? throw new InvalidDataException( $"{resource} has no render mesh header." );
		var buffer = blob.Buffer( "renderBuffer" )?.Data ?? throw new InvalidDataException( $"{resource} has no render buffer." );
		var quantization = new RenderMeshDecoder.Quantization( header.Vector( "quantizationScale" ), header.Vector( "quantizationOffset" ) );

		var name = resource.Path is null ? $"cyberpunk2077/0x{resource.Hash:x16}" : ResourcePath.ToMountPath( resource.Path );
		var materials = new MeshMaterials( mount, mesh, name );
		var chunks = header.Objects( "renderChunkInfos" ).ToList();
		var lod = MostDetailedLod( chunks );
		var parts = new List<Part>();

		for ( var i = 0; i < chunks.Count; i++ )
		{
			var chunk = chunks[i];
			if ( !IsInLod( chunk, lod ) || !RendersInScene( chunk ) ) continue;

			RenderMeshDecoder.Geometry geometry;
			try
			{
				geometry = RenderMeshDecoder.Decode( header, chunk, buffer, quantization );
			}
			catch ( NotSupportedException e )
			{
				Log.Warning( $"Skipping render chunk {i} of {resource}: {e.Message}" );
				continue;
			}

			var twoSided = chunk.Get<string[]>( "renderMask" )?.Contains( "MCF_IsTwoSided" ) == true;
			parts.Add( new Part( geometry.Vertices, geometry.Indices, geometry.Bounds, materials.SlotForChunk( i ), twoSided ) );
		}

		if ( parts.Count == 0 ) throw new InvalidDataException( $"{resource} has no chunks rendered in the scene (shadow-only or empty mesh)." );

		return new MeshDescription( name, Bounds( mesh, parts ), parts, materials.Slots );
	}

	/// <summary>
	/// Main thread.
	/// </summary>
	static Model Build( GameMount mount, MeshDescription description )
	{
		var materials = description.Materials.Select( slot => BuildMaterial( mount, slot ) ).ToArray();
		var twoSided = new Dictionary<Material, Material>();
		var builder = Model.Builder.WithName( description.Name ).WithViewBounds( description.Bounds );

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
			builder.AddMesh( mesh );
		}

		return builder.Create();
	}

	static Material BuildMaterial( GameMount mount, MaterialSlot slot )
	{
		if ( slot?.External is { } external ) return mount.GetMaterial( external ) ?? MaterialConverter.Fallback;
		if ( slot?.Local is not { } local ) return MaterialConverter.Fallback;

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
	/// The lowest LOD any chunk is in, as a mask bit. Chunks without a mask are in every LOD.
	/// </summary>
	static long MostDetailedLod( List<RedObject> chunks )
	{
		var all = chunks.Where( c => c.Has( "lodMask" ) ).Aggregate( 0L, ( mask, c ) => mask | c.Integer( "lodMask" ) );
		return all & -all;
	}

	static bool IsInLod( RedObject chunk, long lod ) => lod == 0 || !chunk.Has( "lodMask" ) || (chunk.Integer( "lodMask" ) & lod) != 0;

	/// <summary>
	/// Shadow proxies and other chunks that aren't drawn in the scene. A missing mask is the default, drawn.
	/// </summary>
	static bool RendersInScene( RedObject chunk ) => chunk.Get<string[]>( "renderMask" ) is not { } mask || mask.Contains( "MCF_RenderInScene" );

	/// <summary>
	/// The mesh's own bounding box, grown to cover the decoded chunks.
	/// </summary>
	static BBox Bounds( RedObject mesh, List<Part> parts )
	{
		var bounds = BBox.FromBoxes( parts.Select( p => p.Bounds ) );
		if ( mesh.Object( "boundingBox" ) is not { } box ) return bounds;

		var a = RedSpace.Position( box.Vector( "Min" ) );
		var b = RedSpace.Position( box.Vector( "Max" ) );
		return bounds.AddBBox( new BBox( Vector3.Min( a, b ), Vector3.Max( a, b ) ) );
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
				return external.ElementAtOrDefault( index ) is RedResourceRef { IsEmpty: false } reference ? new MaterialSlot( reference, null ) : null;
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
