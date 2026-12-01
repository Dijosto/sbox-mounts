using Cyberpunk2077.Red;
using System.Buffers.Binary;

namespace Cyberpunk2077;

/// <summary>
/// A mesh placed in the world. Proxies, the game's low detail stand-ins, are visible between <paramref name="HideWithin"/>
/// and <paramref name="HideBeyond"/> meters of the camera: they hide up close where the detailed content takes over, and
/// far away where coarser proxies do. Everything else is visible out to its node's <paramref name="StreamingDistance"/>,
/// which is where the game hands it over to a proxy (detailed terrain to terrain proxies, for one). 0 for no limit.
/// Proxies that <paramref name="YieldsToDetail"/> (buildings and props, not terrain or roads) also give way wherever the
/// detail they stand in for has streamed in.
/// </summary>
internal readonly record struct MeshPlacement( RedResourceRef Mesh, Transform Transform, float HideWithin = 0, float HideBeyond = 0, float StreamingDistance = 0, bool YieldsToDetail = false );

internal readonly record struct LightPlacement( RedObject Light, Transform Transform );

/// <summary>
/// A worldReflectionProbeNode: its box is the node's scale, in meters, around its position.
/// </summary>
internal readonly record struct ProbePlacement( RedObject Probe, Transform Transform );

/// <summary>
/// A worldWaterPatchNode above sea level: a 10 m square of water surface (canals, reservoirs, pools), centred on its
/// transform. Patches at sea level are left out; the ocean covers them.
/// </summary>
internal readonly record struct WaterPlacement( Transform Transform );

/// <summary>
/// A mesh bent along a curve (road and rail segments); its shape is unique to the placement.
/// </summary>
internal readonly record struct BendedPlacement( BendedEntry Entry, Transform Transform );

/// <summary>
/// What one streaming sector places, in scene space (shifted by the reader's origin).
/// </summary>
internal sealed class SectorContent( string name )
{
	public string Name { get; } = name;
	public List<MeshPlacement> Meshes { get; } = [];
	public List<LightPlacement> Lights { get; } = [];
	public List<ProbePlacement> Probes { get; } = [];
	public List<WaterPlacement> Water { get; } = [];
	public List<BendedPlacement> Bended { get; } = [];

	/// <summary>
	/// The sector file and its in-place companion, which embed the bended meshes' source meshes.
	/// </summary>
	public Cr2wFile[] Containers { get; set; } = [];
}

/// <summary>
/// Reads the placements of a worldStreamingSector. A sector holds its nodes (shared definitions) and a node data buffer of
/// fixed size records, each placing one node: one node can be placed many times. Cooked nodes keep their per-placement
/// data in a native tail rather than in properties; their records pick an entry of it by index.
/// </summary>
/// <remarks>
/// Node data record, 144 bytes: position Vector4 (w unused) at 0, orientation quaternion (i, j, k, r) at 16, scale Vector3
/// at 32, pivot and streaming reference points (unused) at 44 to 80, a runtime pointer and hashes (unused) at 80 to 112,
/// node index uint16 at 112, flags at 114, streaming distances at 120 and 124, entry index uint32 at 128 for cooked nodes
/// (0xFFFFFFFF otherwise). Records are ordered by node range: range r starts at record variantIndices[r].
/// </remarks>
internal sealed class SectorReader
{
	const int RecordSize = 144;
	const int CookedStaticEntrySize = 33;
	const int CookedGenericProxyEntrySize = 41;
	const int InstancedEntrySize = 64;
	const int InstanceTransformSize = 48;

	/// <summary>
	/// Instance positions are fixed point with 17 fractional bits.
	/// </summary>
	const float FixedPointScale = 1f / (1 << 17);

	/// <summary>
	/// Nodes placing a single mesh from their "mesh" property at the record's transform.
	/// Proxies stand in for content further away: building and terrain proxies for whole blocks (the skyline before the
	/// detail streams in), road proxies for the bended roads, entity proxies for entities, which aren't built at all.
	/// Invalid proxies are left out (their near hide distance lies beyond their far one, so they never show), and
	/// occluders and decals aren't drawn.
	/// </summary>
	static readonly HashSet<string> MeshNodes =
	[
		"worldMeshNode",
		"worldStaticMeshNode",
		"worldRotatingMeshNode",
		"worldDynamicMeshNode",
		"worldClothMeshNode",
		"worldDecorationMeshNode",
		"worldPhysicalDestructionNode",
		"worldBakedDestructionNode",
		"worldAdvertisementNode",
		"worldRoadProxyMeshNode",
		"worldBuildingProxyMeshNode",
		"worldTerrainProxyMeshNode",
		"worldEntityProxyMeshNode",
		"worldDestructibleEntityProxyMeshNode",
		"worldDestructibleProxyMeshNode",
	];

	readonly Dictionary<int, BendedEntry[]> _cookedBended = [];

	readonly GameMount _mount;
	readonly Cr2wFile _file;
	readonly WorldCell _clipTo;
	readonly Vector3 _origin;
	readonly SectorContent _content;

	readonly Dictionary<int, ulong[]> _cookedStatic = [];
	readonly Dictionary<int, GenericProxy[]> _genericProxies = [];
	readonly Dictionary<int, InstancedMeshes> _instanced = [];
	readonly Dictionary<ulong, Foliage> _foliage = [];
	readonly HashSet<int> _failed = [];
	string _firstFailure;

	/// <summary>
	/// The streaming distance of the record being placed, given to every mesh it places.
	/// </summary>
	float _streamingDistance;

	/// <summary>
	/// Terrain proxies sit this share of their hand-over distance lower, so where they overlap finer terrain near the
	/// hand-over, the finer terrain wins the depth test instead of z-fighting with it (about 2 m at 360 m).
	/// </summary>
	const float TerrainProxySink = 0.005f;

	/// <summary>
	/// Height in meters of the game's sea, which nearly all of its water patches tile, and how far off it a patch
	/// still counts as sea.
	/// </summary>
	internal const float SeaLevel = 0;
	const float SeaLevelTolerance = 0.25f;

	SectorReader( GameMount mount, Cr2wFile file, Vector3 origin, WorldCell clipTo, SectorContent content )
	{
		_mount = mount;
		_file = file;
		_origin = origin;
		_clipTo = clipTo;
		_content = content;
	}

	/// <summary>
	/// Read a sector for a cell's scene: recentered on the cell, and clipped to it when the sector is shared with neighbors.
	/// </summary>
	public static SectorContent Read( GameMount mount, WorldCellSector sector, WorldCell cell ) => Read( mount, sector, cell.Origin, sector.Clip ? cell : null );

	/// <summary>
	/// Read a sector, subtracting <paramref name="origin"/> from every placement and, when <paramref name="clipTo"/> is set,
	/// keeping only the placements inside that cell.
	/// </summary>
	public static SectorContent Read( GameMount mount, WorldCellSector sector, Vector3 origin, WorldCell clipTo )
	{
		var file = mount.OpenCr2w( sector.Sector ) ?? throw new FileNotFoundException( $"{sector.Sector} isn't in the archives." );
		var root = file.Root;
		if ( root?.Type != "worldStreamingSector" ) throw new InvalidDataException( $"{sector.Sector} isn't a streaming sector." );

		var nodes = root.Array( "nodes" );
		var data = root.Buffer( "nodeData" )?.Data ?? [];
		if ( data.Length % RecordSize != 0 ) throw new InvalidDataException( $"{sector.Sector}: node data is {data.Length} bytes, not whole records." );

		var rangeStarts = root.Array( "variantIndices" ).Select( v => Convert.ToInt64( v ) ).ToArray();
		var content = new SectorContent( System.IO.Path.GetFileNameWithoutExtension( sector.Sector.Path ?? sector.Sector.ToString() ) );
		var reader = new SectorReader( mount, file, origin, clipTo, content );

		var inplace = root.Ref( "externInplaceResource" ) is { IsEmpty: false } inplaceRef ? mount.OpenCr2w( inplaceRef ) : null;
		content.Containers = inplace is null ? [file] : [file, inplace];

		var range = 0;
		for ( var i = 0; i < data.Length / RecordSize; i++ )
		{
			while ( range + 1 < rangeStarts.Length && i >= rangeStarts[range + 1] ) range++;
			if ( !sector.IncludesRange( range ) ) continue;

			var record = reader.ReadRecord( data.AsSpan( i * RecordSize, RecordSize ) );
			if ( record.Node >= nodes.Count || nodes[record.Node] is not RedObject node ) continue;

			reader.Place( node, record );
		}

		if ( reader._failed.Count > 0 )
			Log.Warning( $"{sector.Sector}: skipped {reader._failed.Count} nodes that couldn't be read, e.g. {reader._firstFailure}" );

		return content;
	}

	/// <summary>
	/// A node instance: its node, entry (for nodes placing several things), position and transform, and the distance in
	/// meters the game shows it within (0 if unset).
	/// </summary>
	readonly record struct NodeRecord( int Node, uint Entry, float X, float Y, float Z, Transform Transform, float StreamingDistance );

	NodeRecord ReadRecord( ReadOnlySpan<byte> record )
	{
		var x = Float( record, 0 );
		var y = Float( record, 4 );
		var z = Float( record, 8 );
		var transform = new Transform(
			RedSpace.Position( x, y, z ) - _origin,
			RedSpace.Rotation( Float( record, 16 ), Float( record, 20 ), Float( record, 24 ), Float( record, 28 ) ),
			RedSpace.Scale( Float( record, 32 ), Float( record, 36 ), Float( record, 40 ) ) );

		var streamingDistance = Float( record, 124 );

		return new NodeRecord(
			BinaryPrimitives.ReadUInt16LittleEndian( record[112..] ),
			BinaryPrimitives.ReadUInt32LittleEndian( record[128..] ),
			x, y, z, transform,
			float.IsFinite( streamingDistance ) && streamingDistance is > 0 and < 1e6f ? streamingDistance : 0 );
	}

	void Place( RedObject node, in NodeRecord record )
	{
		if ( _failed.Contains( record.Node ) || !node.Bool( "isVisibleInGame", true ) ) return;

		// Instanced mesh records sit at the origin and are clipped per instance instead.
		if ( _clipTo is not null && node.Type != "worldInstancedMeshNode" && !_clipTo.Contains( record.X, record.Y ) ) return;

		try
		{
			_streamingDistance = record.StreamingDistance;
			switch ( node.Type )
			{
				case "worldStaticLightNode":
					_content.Lights.Add( new LightPlacement( node, record.Transform ) );
					break;
				case "worldReflectionProbeNode":
					_content.Probes.Add( new ProbePlacement( node, record.Transform ) );
					break;
				case "worldWaterPatchNode":
					if ( MathF.Abs( record.Z - SeaLevel ) > SeaLevelTolerance )
						_content.Water.Add( new WaterPlacement( record.Transform ) );
					break;
				case "worldTerrainMeshNode":
					AddMesh( node.Ref( "meshRef" ), record.Transform );
					break;
				case "worldInstancedDestructibleMeshNode":
					PlaceDestructibleInstances( node, record );
					break;
				case "worldCookedStaticMeshNode":
					PlaceCookedStatic( node, record );
					break;
				case "worldCookedGenericProxyMeshNode":
					PlaceGenericProxy( node, record );
					break;
				case "worldInstancedMeshNode":
					PlaceInstanced( node, record );
					break;
				case "worldFoliageNode":
					PlaceFoliage( node, record );
					break;
				case "worldCookedBendedMeshNode":
					PlaceCookedBended( node, record );
					break;
				case "worldBendedMeshNode":
					if ( BendedMesh.Read( node ) is { } bended ) _content.Bended.Add( new BendedPlacement( bended, record.Transform ) );
					break;
				default:
					if ( MeshNodes.Contains( node.Type ) )
					{
						var near = node.Float( "nearAutoHideDistance" );
						var transform = record.Transform;
						if ( node.Type == "worldTerrainProxyMeshNode" )
							transform.Position -= Vector3.Up * near * TerrainProxySink * RedSpace.MetersToInches;

						// Terrain proxies sit sunk below the detailed terrain, and roads don't cover the buildings they
						// stand in among: only building and prop proxies need to give way to their detail
						var yields = node.Type is not ("worldTerrainProxyMeshNode" or "worldRoadProxyMeshNode");
						AddMesh( node.Ref( "mesh" ), transform, near, node.Float( "forceAutoHideDistance" ), yields );
					}
					break;
			}
		}
		catch ( InvalidDataException e )
		{
			_failed.Add( record.Node );
			_firstFailure ??= $"{node.Type}: {e.Message}";
		}
	}

	void AddMesh( RedResourceRef mesh, in Transform transform, float hideWithin = 0, float hideBeyond = 0, bool yieldsToDetail = false )
	{
		// Destruction nodes can reference a .physicalscene instead of a mesh
		if ( mesh is null || mesh.IsEmpty || mesh.Path?.EndsWith( ".mesh", StringComparison.Ordinal ) == false ) return;

		_content.Meshes.Add( new MeshPlacement( mesh, transform, hideWithin, hideBeyond, _streamingDistance, yieldsToDetail ) );
	}

	/// <summary>
	/// A cooked bended mesh node batches many bended entries; each record places one at its own transform.
	/// </summary>
	void PlaceCookedBended( RedObject node, in NodeRecord record )
	{
		if ( !_cookedBended.TryGetValue( record.Node, out var entries ) )
			_cookedBended[record.Node] = entries = BendedMesh.ReadCooked( Native( node ) );

		if ( record.Entry < entries.Length )
			_content.Bended.Add( new BendedPlacement( entries[record.Entry], record.Transform ) );
	}

	/// <summary>
	/// The node's instanceTransforms (position and orientation) are relative to each record placing it.
	/// </summary>
	void PlaceDestructibleInstances( RedObject node, in NodeRecord record )
	{
		var mesh = node.Ref( "mesh" );
		foreach ( var instance in node.Objects( "instanceTransforms" ) )
		{
			var local = new Transform( RedSpace.Position( instance.Vector( "position" ) ), Orientation( instance.Object( "orientation" ) ) );
			AddMesh( mesh, record.Transform.ToWorld( local ) );
		}
	}

	/// <summary>
	/// A cooked static mesh node batches many single meshes; each record places one entry at its own transform.
	/// Tail: VLQ byte length, then 33 byte entries: mesh path hash uint64, appearance name hash uint64, auto-hide distance
	/// float, uint32, 9 bytes of flags.
	/// </summary>
	void PlaceCookedStatic( RedObject node, in NodeRecord record )
	{
		if ( !_cookedStatic.TryGetValue( record.Node, out var meshes ) )
			_cookedStatic[record.Node] = meshes = ReadCookedStatic( Native( node ) );

		if ( record.Entry < meshes.Length )
			AddMesh( new RedResourceRef( null, meshes[record.Entry] ), record.Transform );
	}

	static ulong[] ReadCookedStatic( byte[] tail )
	{
		var offset = 0;
		var length = ReadVlq( tail, ref offset );
		if ( length < 0 || length % CookedStaticEntrySize != 0 || offset + length != tail.Length )
			throw new InvalidDataException( "Unexpected cooked static mesh layout." );

		var meshes = new ulong[length / CookedStaticEntrySize];
		for ( var i = 0; i < meshes.Length; i++ )
			meshes[i] = BinaryPrimitives.ReadUInt64LittleEndian( tail.AsSpan( offset + i * CookedStaticEntrySize ) );

		return meshes;
	}

	readonly record struct GenericProxy( ulong Mesh, float HideWithin, float HideBeyond );

	/// <summary>
	/// A cooked generic proxy node batches the stand-ins of a district's buildings and props; each record places one
	/// entry at its own transform. Tail: VLQ byte length, then 41 byte entries: mesh path hash uint64, appearance name
	/// hash uint64, far auto-hide distance float at 16, 17 bytes of flags, near auto-hide distance float at 37.
	/// </summary>
	void PlaceGenericProxy( RedObject node, in NodeRecord record )
	{
		if ( !_genericProxies.TryGetValue( record.Node, out var proxies ) )
			_genericProxies[record.Node] = proxies = ReadGenericProxies( Native( node ) );

		if ( record.Entry < proxies.Length && proxies[record.Entry] is var proxy )
			AddMesh( new RedResourceRef( null, proxy.Mesh ), record.Transform, proxy.HideWithin, proxy.HideBeyond, yieldsToDetail: true );
	}

	static GenericProxy[] ReadGenericProxies( byte[] tail )
	{
		var offset = 0;
		var length = ReadVlq( tail, ref offset );
		if ( length < 0 || length % CookedGenericProxyEntrySize != 0 || offset + length != tail.Length )
			throw new InvalidDataException( "Unexpected cooked generic proxy layout." );

		var proxies = new GenericProxy[length / CookedGenericProxyEntrySize];
		for ( var i = 0; i < proxies.Length; i++ )
		{
			var entry = tail.AsSpan( offset + i * CookedGenericProxyEntrySize, CookedGenericProxyEntrySize );
			proxies[i] = new GenericProxy(
				BinaryPrimitives.ReadUInt64LittleEndian( entry ),
				Distance( BinaryPrimitives.ReadSingleLittleEndian( entry[37..] ) ),
				Distance( BinaryPrimitives.ReadSingleLittleEndian( entry[16..] ) ) );
		}

		return proxies;
	}

	static float Distance( float meters ) => float.IsFinite( meters ) && meters is > 0 and < 1e6f ? meters : 0;

	sealed record InstancedMeshes( ulong[] Meshes, (int First, int Count)[] Instances, byte[] Transforms );

	/// <summary>
	/// An instanced mesh node holds several meshes, each with a run of world space instance transforms in
	/// cookedWorldTransformsBuffer; each record places one mesh's run.
	/// Tail: VLQ 0, VLQ count, count 64 byte entries (world bounds min and max Vector4, mesh path hash uint64 at 32,
	/// appearance name hash uint64 at 40, distance, flags), VLQ count, count uint32 runs (first instance in the low
	/// 16 bits, instance count in the high 16 bits).
	/// Instance transform, 48 bytes: position as 3 fixed point int32, 4 bytes padding, orientation quaternion (i, j, k, r)
	/// at 16, scale Vector3 at 32, 4 bytes padding.
	/// </summary>
	void PlaceInstanced( RedObject node, in NodeRecord record )
	{
		if ( !_instanced.TryGetValue( record.Node, out var instanced ) )
			_instanced[record.Node] = instanced = ReadInstanced( Native( node ), node.Buffer( "cookedWorldTransformsBuffer" )?.Data ?? [] );

		if ( record.Entry >= instanced.Meshes.Length ) return;

		var mesh = new RedResourceRef( null, instanced.Meshes[record.Entry] );
		var (first, count) = instanced.Instances[record.Entry];
		for ( var i = first; i < first + count; i++ )
		{
			var data = instanced.Transforms.AsSpan( i * InstanceTransformSize, InstanceTransformSize );
			var x = BinaryPrimitives.ReadInt32LittleEndian( data ) * FixedPointScale;
			var y = BinaryPrimitives.ReadInt32LittleEndian( data[4..] ) * FixedPointScale;
			if ( _clipTo is not null && !_clipTo.Contains( x, y ) ) continue;

			var instance = new Transform(
				RedSpace.Position( x, y, BinaryPrimitives.ReadInt32LittleEndian( data[8..] ) * FixedPointScale ) - _origin,
				RedSpace.Rotation( Float( data, 16 ), Float( data, 20 ), Float( data, 24 ), Float( data, 28 ) ),
				RedSpace.Scale( Float( data, 32 ), Float( data, 36 ), Float( data, 40 ) ) );

			AddMesh( mesh, instance );
		}
	}

	static InstancedMeshes ReadInstanced( byte[] tail, byte[] transforms )
	{
		var offset = 0;
		var unknown = ReadVlq( tail, ref offset );
		var count = ReadVlq( tail, ref offset );
		if ( unknown != 0 || count < 0 || offset + count * InstancedEntrySize > tail.Length )
			throw new InvalidDataException( "Unexpected instanced mesh layout." );

		var meshes = new ulong[count];
		for ( var i = 0; i < count; i++ )
			meshes[i] = BinaryPrimitives.ReadUInt64LittleEndian( tail.AsSpan( offset + i * InstancedEntrySize + 32 ) );

		offset += count * InstancedEntrySize;
		if ( ReadVlq( tail, ref offset ) != count || offset + count * 4 != tail.Length )
			throw new InvalidDataException( "Unexpected instanced mesh layout." );

		var instances = new (int, int)[count];
		for ( var i = 0; i < count; i++ )
		{
			var run = BinaryPrimitives.ReadUInt32LittleEndian( tail.AsSpan( offset + i * 4 ) );
			var first = (int)(run & 0xFFFF);
			var instanceCount = (int)(run >> 16);
			if ( (first + instanceCount) * InstanceTransformSize > transforms.Length )
				throw new InvalidDataException( "Instance run is outside the transform buffer." );

			instances[i] = (first, instanceCount);
		}

		return new InstancedMeshes( meshes, instances, transforms );
	}

	/// <summary>
	/// Compiled foliage populations, usually embedded in the sector. dataBuffer is structure of arrays over
	/// populationCount instances: positions (Vector3), uniform scales (float), orientations (4 halves: i, j, k, r),
	/// then bucketCount 8 byte buckets (unused). Instances are relative to the record placing the node.
	/// </summary>
	sealed record Foliage( byte[] Data, int Count );

	void PlaceFoliage( RedObject node, in NodeRecord record )
	{
		var mesh = node.Ref( "mesh" );
		var resource = node.Ref( "foliageResource" );
		if ( mesh is null || mesh.IsEmpty || resource is null || resource.IsEmpty ) return;

		if ( !_foliage.TryGetValue( resource.Hash, out var foliage ) )
			_foliage[resource.Hash] = foliage = ReadFoliage( _file.Embedded( resource ) ?? _mount.OpenCr2w( resource )?.Root );

		var span = node.Object( "populationSpanInfo" );
		var first = span?.Integer( "stancesBegin" ) ?? 0;
		var count = span?.Integer( "stancesCount" ) ?? 0;
		if ( first < 0 || count < 0 || first + count > foliage.Count )
			throw new InvalidDataException( "Foliage span is outside its population." );

		var data = foliage.Data.AsSpan();
		var scales = foliage.Count * 12;
		var orientations = foliage.Count * 16;
		for ( var i = (int)first; i < first + count; i++ )
		{
			var position = RedSpace.Position( Float( data, i * 12 ), Float( data, i * 12 + 4 ), Float( data, i * 12 + 8 ) );
			var q = data[(orientations + i * 8)..];
			var rotation = RedSpace.Rotation( ReadHalf( q, 0 ), ReadHalf( q, 2 ), ReadHalf( q, 4 ), ReadHalf( q, 6 ) ).Normal;

			AddMesh( mesh, record.Transform.ToWorld( new Transform( position, rotation, Float( data, scales + i * 4 ) ) ) );
		}
	}

	static Foliage ReadFoliage( RedObject resource )
	{
		if ( resource?.Type != "worldFoliageCompiledResource" ) throw new InvalidDataException( "Foliage resource is missing." );

		var count = resource.Integer( "populationCount" );
		var buckets = resource.Integer( "bucketCount" );
		var data = resource.Buffer( "dataBuffer" )?.Data ?? [];
		if ( count < 0 || buckets < 0 || data.Length != count * 24 + buckets * 8 )
			throw new InvalidDataException( $"Unexpected foliage layout (version {resource.Integer( "version" )})." );

		return new Foliage( data, (int)count );
	}

	static byte[] Native( RedObject node ) => node.Get<byte[]>( Cr2wFile.NativeField ) ?? throw new InvalidDataException( "Cooked node has no native data." );

	static Rotation Orientation( RedObject quaternion ) => quaternion is null
		? Rotation.Identity
		: RedSpace.Rotation( quaternion.Float( "i" ), quaternion.Float( "j" ), quaternion.Float( "k" ), quaternion.Float( "r", 1 ) );

	static float Float( ReadOnlySpan<byte> data, int offset ) => BinaryPrimitives.ReadSingleLittleEndian( data[offset..] );

	static float ReadHalf( ReadOnlySpan<byte> data, int offset ) => (float)BinaryPrimitives.ReadHalfLittleEndian( data[offset..] );

	/// <summary>
	/// RED's variable length integer: the first byte holds the sign (0x80), a continuation flag (0x40) and 6 bits;
	/// each following byte a continuation flag (0x80) and the next 7 bits.
	/// </summary>
	static int ReadVlq( ReadOnlySpan<byte> data, ref int offset )
	{
		if ( offset >= data.Length ) throw new InvalidDataException( "Truncated variable length integer." );

		int b = data[offset++];
		var negative = (b & 0x80) != 0;
		var value = b & 0x3F;
		var more = (b & 0x40) != 0;
		for ( var shift = 6; more; shift += 7 )
		{
			if ( offset >= data.Length || shift > 27 ) throw new InvalidDataException( "Malformed variable length integer." );

			b = data[offset++];
			value |= (b & 0x7F) << shift;
			more = (b & 0x80) != 0;
		}

		return negative ? -value : value;
	}
}
