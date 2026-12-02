using Cyberpunk2077.Red;
using System.Buffers.Binary;

namespace Cyberpunk2077;

/// <summary>
/// Night City's cooked collision meshes, and which collision presets stand in a walker's way.
/// </summary>
/// <remarks>
/// Sectors place collision shapes, and their convex and triangle meshes live in the city's geometry cache: one
/// buffer per collision sector of PhysX cooked meshes back to back, plus one for meshes every sector can use. A mesh is
/// found by its collision sector and its hash, falling back to the shared buffer. Only the meshes' vertices and
/// triangles are read; PhysX's acceleration structures after them are left alone.
/// <para>
/// Any thread. The index loads on first use. Buffers are decompressed whole, so the last few are kept: neighbouring
/// sectors draw on the same ones.
/// </para>
/// </remarks>
internal sealed class CollisionCache( GameMount mount )
{
	const string GeometryCachePath = @"base\worlds\03_night_city\sectors\_generated\collisions\03_night_city.geometry_cache";
	const string PresetsPath = @"engine\physics\collision_presets.json";

	/// <summary>
	/// The preset of the player's character controller: a shape stops the player when its collision type is in this
	/// preset's mask.
	/// </summary>
	const string PlayerPreset = "Player Collision";

	/// <summary>
	/// Decompressed geometry buffers kept for the next reads, in bytes.
	/// </summary>
	const long KeptBytes = 64 * 1024 * 1024;

	const uint TriangleMeshVersion = 15;
	const uint ConvexMeshVersion = 13;

	/// <summary>
	/// PhysX's triangle mesh serial flags: indices stored as bytes, or as shorts; otherwise as ints.
	/// </summary>
	const uint ByteIndices = 1 << 2;
	const uint ShortIndices = 1 << 3;

	sealed class Index
	{
		public readonly Dictionary<(ulong Sector, ulong Hash), int> Geometries = [];
		public RedBuffer[] Buffers;
		public int[] Buffer;
		public int[] Offset;
		public int[] Size;
	}

	readonly Lazy<HashSet<ulong>> _solid = new( () => SolidPresets( mount ) );
	readonly Lazy<Index> _index = new( () => Load( mount ) );
	readonly LinkedList<(int Buffer, byte[] Data)> _kept = [];
	long _keptBytes;

	/// <summary>
	/// Whether shapes with this preset (by name hash) stop the player. Unknown presets don't.
	/// </summary>
	public bool IsSolid( ulong preset ) => _solid.Value.Contains( preset );

	/// <summary>
	/// A cooked mesh by its collision sector and hash. Null when the cache doesn't have it.
	/// </summary>
	/// <exception cref="InvalidDataException">The mesh isn't one this reads.</exception>
	public CollisionMesh Mesh( ulong sector, ulong hash )
	{
		var index = _index.Value;
		if ( !index.Geometries.TryGetValue( (sector, hash), out var geometry ) && !index.Geometries.TryGetValue( (0, hash), out geometry ) )
			return null;

		var data = BufferData( index, index.Buffer[geometry] );
		var offset = index.Offset[geometry];
		var size = index.Size[geometry];
		if ( offset < 0 || size < 0 || (long)offset + size > data.Length )
			throw new InvalidDataException( $"Collision mesh {hash:x16} lies outside its buffer." );

		return Decode( data.AsSpan( offset, size ) );
	}

	byte[] BufferData( Index index, int buffer )
	{
		lock ( _kept )
		{
			for ( var node = _kept.First; node is not null; node = node.Next )
			{
				if ( node.Value.Buffer != buffer ) continue;

				_kept.Remove( node );
				_kept.AddFirst( node );
				return node.Value.Data;
			}
		}

		// Two threads asking for the same buffer at once may both decompress it; only one copy is kept
		var source = index.Buffers[buffer];
		var data = new byte[source.Size];
		source.ReadInto( data );

		lock ( _kept )
		{
			if ( _kept.Any( k => k.Buffer == buffer ) ) return data;

			_kept.AddFirst( (buffer, data) );
			_keptBytes += data.Length;
			while ( _keptBytes > KeptBytes && _kept.Count > 1 )
			{
				_keptBytes -= _kept.Last.Value.Data.Length;
				_kept.RemoveLast();
			}
		}

		return data;
	}

	static Index Load( GameMount mount )
	{
		var index = new Index();

		var root = mount.OpenCr2w( GeometryCachePath )?.Root;
		if ( root?.Type != "physicsGeometryCache" )
		{
			// Unless the mount shut down under the read
			if ( mount.Archives is not null ) Log.Warning( $"{GeometryCachePath} is missing; Night City has no mesh collision." );
			index.Buffers = [];
			index.Buffer = index.Offset = index.Size = [];
			return index;
		}

		// Sector entries count geometries: entry i owns sectorGeometries [entryOffset, entryOffset + entrySize), and
		// sectorCacheEntries gives each its bytes within the entry's buffer. The always loaded sector comes last.
		var sectors = root.Objects( "sectorEntries" ).ToList();
		var buffers = root.Array( "bufferTableSectors" ).Select( b => b as RedBuffer ).ToList();
		if ( sectors.Count != buffers.Count ) throw new InvalidDataException( "Geometry cache sectors and buffers don't match." );

		var shared = root.Object( "alwaysLoadedSector" );
		sectors.Add( shared );
		buffers.Add( root.Buffer( "alwaysLoadedSectorDDB" ) );

		var keys = root.Array( "sectorGeometries" );
		var entries = root.Array( "sectorCacheEntries" );
		if ( keys.Count != entries.Count ) throw new InvalidDataException( "Geometry cache keys and entries don't match." );

		index.Buffers = [.. buffers];
		index.Buffer = new int[keys.Count];
		index.Offset = new int[keys.Count];
		index.Size = new int[keys.Count];

		for ( var s = 0; s < sectors.Count; s++ )
		{
			var sector = sectors[s];
			var sectorHash = s == sectors.Count - 1 ? 0 : (ulong)sector.Integer( "sectorHash" );
			var first = sector.Integer( "entryOffset" );
			var count = sector.Integer( "entrySize" );
			if ( buffers[s] is null || first < 0 || count < 0 || first + count > keys.Count )
				throw new InvalidDataException( $"Geometry cache sector {s} is out of range." );

			for ( var g = (int)first; g < first + count; g++ )
			{
				if ( keys[g] is not RedObject keyObject || entries[g] is not RedObject entry ) continue;

				var key = keyObject.Bytes( "ta" );
				if ( key.Length < 8 ) continue;

				index.Geometries[(sectorHash, BinaryPrimitives.ReadUInt64LittleEndian( key ))] = g;
				index.Buffer[g] = s;
				index.Offset[g] = (int)entry.Integer( "entryOffset" );
				index.Size[g] = (int)entry.Integer( "entrySize" );
			}
		}

		return index;
	}

	/// <summary>
	/// The name hashes of the presets whose collision types the player's mask includes.
	/// </summary>
	static HashSet<ulong> SolidPresets( GameMount mount )
	{
		var presets = mount.OpenCr2w( PresetsPath )?.Root?.Object( "root" )?.Objects( "presets" ).ToList() ?? [];
		var player = presets.FirstOrDefault( p => p.String( "Name" ) == PlayerPreset );
		if ( player is null )
		{
			if ( mount.Archives is not null ) Log.Warning( $"{PresetsPath} has no \"{PlayerPreset}\" preset; Night City has no collision." );
			return [];
		}

		var mask = player.Array( "CollisionMask" ).OfType<string>().ToHashSet();
		return presets
			.Where( p => p.Array( "CollisionType" ).OfType<string>().Any( mask.Contains ) )
			.Select( p => NameHash( p.String( "Name" ) ) )
			.ToHashSet();
	}

	/// <summary>
	/// A CName's hash: FNV-1a 64 of the name as it is.
	/// </summary>
	static ulong NameHash( string name )
	{
		var hash = 0xCBF29CE484222325;
		foreach ( var b in System.Text.Encoding.UTF8.GetBytes( name ?? "" ) )
			hash = (hash ^ b) * 0x100000001B3;

		return hash;
	}

	/// <summary>
	/// A PhysX cooked mesh. Header: "NXS", an endianness byte, the mesh type ("MESH" or "CVXM"), uint32 version.
	/// <para>
	/// Triangle mesh: midphase uint32, serial flags uint32, vertex count uint32, triangle count uint32, vertices
	/// (3 floats each), then triangles as byte, short or int indices by the flags.
	/// </para>
	/// <para>
	/// Convex mesh: serial flags uint32, then the hull: "ICE" header "CLHL" (and from version 8 down, a second, "CVHL"),
	/// hull vertex count, edge count, polygon count and polygon index count as uint32, then the hull's vertices.
	/// </para>
	/// </summary>
	static CollisionMesh Decode( ReadOnlySpan<byte> data )
	{
		var reader = new SpanReader( data );
		var type = Header( ref reader, "NXS", out var version );

		if ( type == "MESH" )
		{
			if ( version != TriangleMeshVersion ) throw new InvalidDataException( $"Triangle mesh version {version} isn't supported." );

			reader.UInt32();
			var flags = reader.UInt32();
			var vertexCount = reader.UInt32();
			var triangles = reader.UInt32();
			if ( triangles > int.MaxValue / 3 ) throw new InvalidDataException( "Collision mesh is too large." );

			var vertices = Vertices( ref reader, vertexCount );

			var indices = new int[triangles * 3];
			for ( var i = 0; i < indices.Length; i++ )
			{
				indices[i] = (flags & ByteIndices) != 0 ? reader.Byte() : (flags & ShortIndices) != 0 ? reader.UInt16() : (int)reader.UInt32();
				if ( (uint)indices[i] >= vertices.Length ) throw new InvalidDataException( "Collision mesh index is out of range." );
			}

			return new CollisionMesh( vertices, indices );
		}

		if ( type == "CVXM" )
		{
			if ( version != ConvexMeshVersion ) throw new InvalidDataException( $"Convex mesh version {version} isn't supported." );

			reader.UInt32();
			if ( Header( ref reader, "ICE", out var hullVersion ) != "CLHL" ) throw new InvalidDataException( "Convex mesh has no hull." );
			if ( hullVersion <= 8 ) Header( ref reader, "ICE", out _ );

			var count = reader.UInt32() & 0xFF;
			reader.UInt32();
			reader.UInt32();
			reader.UInt32();
			return new CollisionMesh( Vertices( ref reader, count ), null );
		}

		throw new InvalidDataException( $"Collision mesh type {type} isn't supported." );
	}

	static string Header( ref SpanReader reader, string magic, out uint version )
	{
		if ( reader.Text( 3 ) != magic ) throw new InvalidDataException( $"Expected a PhysX {magic} header." );

		reader.Byte();
		var type = reader.Text( 4 );
		version = reader.UInt32();
		return type;
	}

	static Vector3[] Vertices( ref SpanReader reader, uint count )
	{
		if ( count > reader.Remaining / 12 ) throw new InvalidDataException( "Collision mesh is truncated." );

		var vertices = new Vector3[count];
		for ( var i = 0; i < vertices.Length; i++ )
			vertices[i] = RedSpace.Position( reader.Single(), reader.Single(), reader.Single() );

		return vertices;
	}

	ref struct SpanReader( ReadOnlySpan<byte> data )
	{
		readonly ReadOnlySpan<byte> _data = data;
		int _offset;

		public readonly int Remaining => _data.Length - _offset;

		ReadOnlySpan<byte> Take( int count )
		{
			if ( count > Remaining ) throw new InvalidDataException( "Collision mesh is truncated." );

			var span = _data.Slice( _offset, count );
			_offset += count;
			return span;
		}

		public byte Byte() => Take( 1 )[0];
		public ushort UInt16() => BinaryPrimitives.ReadUInt16LittleEndian( Take( 2 ) );
		public uint UInt32() => BinaryPrimitives.ReadUInt32LittleEndian( Take( 4 ) );
		public float Single() => BinaryPrimitives.ReadSingleLittleEndian( Take( 4 ) );
		public string Text( int length ) => System.Text.Encoding.ASCII.GetString( Take( length ) );
	}
}
