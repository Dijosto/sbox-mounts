using Cyberpunk2077.Red;
using System.Buffers.Binary;

namespace Cyberpunk2077;

/// <summary>
/// An affine transform in game space, row-vector convention as RED stores Matrix: p' = p.x X + p.y Y + p.z Z + W.
/// </summary>
internal readonly record struct RedMatrix( Vector3 X, Vector3 Y, Vector3 Z, Vector3 W )
{
	public static readonly RedMatrix Identity = new( new Vector3( 1, 0, 0 ), new Vector3( 0, 1, 0 ), new Vector3( 0, 0, 1 ), Vector3.Zero );

	public Vector3 TransformPoint( Vector3 p ) => X * p.x + Y * p.y + Z * p.z + W;

	public Vector3 TransformDirection( Vector3 d ) => X * d.x + Y * d.y + Z * d.z;

	/// <summary>
	/// This transform, then <paramref name="next"/>.
	/// </summary>
	public RedMatrix Then( RedMatrix next ) => new( next.TransformDirection( X ), next.TransformDirection( Y ), next.TransformDirection( Z ), next.TransformPoint( W ) );

	/// <summary>
	/// A RED <c>Matrix</c> struct: rows X, Y, Z, W as Vector4 (only xyz used).
	/// </summary>
	public static RedMatrix From( RedObject matrix ) => matrix is null ? Identity : new( matrix.Vector( "X" ), matrix.Vector( "Y" ), matrix.Vector( "Z" ), matrix.Vector( "W" ) );

	/// <summary>
	/// A rigid transform held in game space.
	/// </summary>
	public static RedMatrix From( Transform transform ) => new(
		transform.Rotation * new Vector3( 1, 0, 0 ), transform.Rotation * new Vector3( 0, 1, 0 ), transform.Rotation * new Vector3( 0, 0, 1 ), transform.Position );

	/// <summary>
	/// 16 little-endian floats, rows X, Y, Z, W.
	/// </summary>
	public static RedMatrix Read( ReadOnlySpan<byte> data ) => new( Row( data, 0 ), Row( data, 16 ), Row( data, 32 ), Row( data, 48 ) );

	static Vector3 Row( ReadOnlySpan<byte> data, int offset ) => new(
		BinaryPrimitives.ReadSingleLittleEndian( data[offset..] ),
		BinaryPrimitives.ReadSingleLittleEndian( data[(offset + 4)..] ),
		BinaryPrimitives.ReadSingleLittleEndian( data[(offset + 8)..] ) );
}

/// <summary>
/// One bended mesh placement: a skinned mesh (roads, rails, cables, pipes) whose bones are posed along a spline.
/// <see cref="Pose"/> holds one transform per mesh bone, in the space of the node record placing it; <see cref="Bounds"/>
/// is the deformed box in that space (game coordinates). <see cref="Appearance"/> is the appearance name's FNV-1a 64 hash
/// ("default" in every cooked node seen).
/// </summary>
internal sealed record BendedEntry( RedResourceRef Mesh, ulong Appearance, RedMatrix[] Pose, BBox Bounds );

/// <summary>
/// Decodes bended mesh placements and builds their deformed models.
/// </summary>
/// <remarks>
/// Road and rail meshes (".../road_meshes/bended/br_*.mesh") are straight segments skinned to a row of bones
/// ("RoadBone0".."RoadBoneN", <c>boneRigMatrices</c> being their inverse bind poses). A placement poses each bone; a
/// vertex lands at the weighted sum of p · rig[b] · pose[b]. The meshes are usually embedded in the sector
/// (<c>localInplaceResource</c>) or in its <c>externInplaceResource</c> (.streamingsector_inplace) file.
/// Checked against cooked nodes: every posed vertex falls inside its entry's deformed box.
/// </remarks>
internal static class BendedMesh
{
	const int EntrySize = 30;
	const int MatrixSize = 64;
	const int BoxSize = 32;

	/// <summary>
	/// Entries of a worldCookedBendedMeshNode, from its native tail (<see cref="Cr2wFile.NativeField"/>); a node data
	/// record placing the node picks one by its entry index. Thread-safe.
	/// </summary>
	/// <remarks>
	/// Tail: VLQ byte length, then 30 byte entries (mesh path hash uint64, appearance name hash uint64, first pose
	/// matrix uint32, pose matrix count uint32, entry index uint16, 4 flag bytes); VLQ count of 64 byte pose matrices;
	/// VLQ count of 32 byte deformed boxes (min, max Vector4), one per entry.
	/// </remarks>
	public static BendedEntry[] ReadCooked( byte[] tail )
	{
		ArgumentNullException.ThrowIfNull( tail );

		var offset = 0;
		var entryBytes = ReadVlq( tail, ref offset );
		if ( entryBytes < 0 || entryBytes % EntrySize != 0 || offset + entryBytes > tail.Length ) throw new InvalidDataException( "Unexpected cooked bended mesh layout." );

		var entriesStart = offset;
		var entryCount = entryBytes / EntrySize;
		offset += entryBytes;

		var matrixCount = ReadVlq( tail, ref offset );
		if ( matrixCount < 0 || offset + (long)matrixCount * MatrixSize > tail.Length ) throw new InvalidDataException( "Cooked bended mesh matrices are truncated." );

		var matricesStart = offset;
		offset += matrixCount * MatrixSize;

		var boxCount = ReadVlq( tail, ref offset );
		if ( boxCount != entryCount || offset + boxCount * BoxSize != tail.Length ) throw new InvalidDataException( "Unexpected cooked bended mesh boxes." );

		var entries = new BendedEntry[entryCount];
		for ( var i = 0; i < entryCount; i++ )
		{
			var entry = tail.AsSpan( entriesStart + i * EntrySize, EntrySize );
			var first = BinaryPrimitives.ReadUInt32LittleEndian( entry[16..] );
			var count = BinaryPrimitives.ReadUInt32LittleEndian( entry[20..] );
			if ( first + (long)count > matrixCount ) throw new InvalidDataException( "Cooked bended mesh entry points past its matrices." );

			var pose = new RedMatrix[count];
			for ( var b = 0; b < count; b++ )
				pose[b] = RedMatrix.Read( tail.AsSpan( matricesStart + (int)(first + b) * MatrixSize, MatrixSize ) );

			var box = tail.AsSpan( offset + i * BoxSize, BoxSize );
			entries[i] = new BendedEntry(
				new RedResourceRef( null, BinaryPrimitives.ReadUInt64LittleEndian( entry ) ),
				BinaryPrimitives.ReadUInt64LittleEndian( entry[8..] ),
				pose,
				new BBox( Read3( box, 0 ), Read3( box, 16 ) ) );
		}

		return entries;
	}

	/// <summary>
	/// The placement of an uncooked worldBendedMeshNode: mesh, deformationData (one Matrix per bone) and deformedBox.
	/// Assumed to share the cooked nodes' conventions; no uncooked bended node was found in the base game's sectors.
	/// </summary>
	public static BendedEntry Read( RedObject node )
	{
		var box = node.Object( "deformedBox" );
		return new BendedEntry(
			node.Ref( "mesh" ),
			0,
			node.Objects( "deformationData" ).Select( RedMatrix.From ).ToArray(),
			box is null ? default : new BBox( box.Vector( "Min" ), box.Vector( "Max" ) ) );
	}

	/// <summary>
	/// Thread-safe. Finds the entry's mesh (embedded in one of <paramref name="containers"/>, typically the sector and its
	/// extern inplace file, else in the archives) and decodes it deformed, with its materials described and their
	/// textures prefetched. Build the result with <see cref="MeshConverter.Build(GameMount, MeshConverter.MeshDescription)"/>
	/// on the main thread, or drop it with <see cref="MeshConverter.Discard"/>. Results aren't cached: each placement
	/// has its own shape.
	/// </summary>
	public static MeshConverter.MeshDescription Prepare( GameMount mount, BendedEntry entry, params Cr2wFile[] containers )
	{
		var mesh = containers.Select( c => c?.Embedded( entry.Mesh ) ).FirstOrDefault( m => m is not null )
			?? mount.OpenCr2w( entry.Mesh )?.Root
			?? throw new FileNotFoundException( $"Bended mesh {entry.Mesh} isn't embedded in its sector or in the archives." );

		var rig = mesh.Objects( "boneRigMatrices" ).Select( RedMatrix.From ).ToArray();
		if ( rig.Length == 0 ) throw new InvalidDataException( $"Bended mesh {entry.Mesh} has no bones." );
		if ( entry.Pose.Length != rig.Length ) throw new InvalidDataException( $"Bended mesh {entry.Mesh} has {rig.Length} bones but its placement poses {entry.Pose.Length}." );

		var skin = new RedMatrix[rig.Length];
		for ( var b = 0; b < skin.Length; b++ )
			skin[b] = rig[b].Then( entry.Pose[b] );

		var name = entry.Mesh.Path is null ? $"cyberpunk2077/0x{entry.Mesh.Hash:x16}" : ResourcePath.ToMountPath( entry.Mesh.Path );
		return MeshConverter.Prepare( mount, mesh, $"{name}/bended", skin, ToEngine( entry.Bounds ) );
	}

	static BBox ToEngine( BBox red )
	{
		var a = RedSpace.Position( red.Mins );
		var b = RedSpace.Position( red.Maxs );
		return new BBox( Vector3.Min( a, b ), Vector3.Max( a, b ) );
	}

	static Vector3 Read3( ReadOnlySpan<byte> data, int offset ) => new(
		BinaryPrimitives.ReadSingleLittleEndian( data[offset..] ),
		BinaryPrimitives.ReadSingleLittleEndian( data[(offset + 4)..] ),
		BinaryPrimitives.ReadSingleLittleEndian( data[(offset + 8)..] ) );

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
