using Cyberpunk2077.Red;
using System.Buffers.Binary;

namespace Cyberpunk2077;

/// <summary>
/// Reads a sector's worldCookedCollisionNode: the game's collision for the sector's content, in entries that each node
/// record places one of. Keeps the shapes that stop the player (see <see cref="CollisionCache.IsSolid"/>); their meshes
/// are read once they're needed (<see cref="CollisionEntry.ReadMeshes"/>).
/// </summary>
/// <remarks>
/// Native tail: VLQ byte length, then 48 byte entries: half extents Vector4 about the record's position, collision
/// sector hash uint64 at 16, the entry's
/// offset into compiledData uint32 at 24, then uint16 counts of actors, shapes, shape positions, shape rotations,
/// scales, materials, presets, shape indices and material indices from 28, and the entry's LOD byte.
/// <para>
/// An entry's compiled data holds, back to back: actors (48 bytes: world position as 3 fixed point int32, 4 bytes
/// padding, orientation quaternion (i, j, k, r) at 16, first shape uint16 at 32, shape count uint16 at 34, scale
/// index int16 at 36); shapes (32 bytes: 12 bytes of geometry, shape type byte at 12 (box, sphere, capsule, convex
/// mesh, triangle mesh), position index int16 at 20, rotation index int16 at 22, preset index byte at 24); shape
/// positions (Vector3); shape rotations (quaternions); scales (Vector3); material and preset name hashes (uint64);
/// shape indices (uint32) and material indices (byte). The geometry is a box's half extents, a sphere's radius, a
/// capsule's radius and the length of its axis between its caps' centers (along z, unlike PhysX's), or a mesh's hash
/// in the geometry cache. Shapes sit relative to their actor, and an actor's scale stretches its shapes' geometry.
/// </para>
/// </remarks>
internal static class CookedCollision
{
	const int EntrySize = 48;
	const int ActorSize = 48;
	const int ShapeSize = 32;
	const float FixedPointScale = 1f / (1 << 17);

	/// <summary>
	/// The collision entry a record places at <paramref name="center"/> (scene space), streamed within
	/// <paramref name="streamingDistance"/> meters, 0 for no limit. Null when the node has no such entry, or none of
	/// its shapes stop the player.
	/// </summary>
	public static CollisionEntry Read( CollisionCache cache, byte[] native, byte[] compiled, uint index, Vector3 center, float streamingDistance, Vector3 origin )
	{
		var offset = 0;
		var length = RedVlq.Read( native, ref offset );
		if ( length < 0 || length % EntrySize != 0 || offset + length != native.Length )
			throw new InvalidDataException( "Unexpected cooked collision layout." );

		if ( index >= length / EntrySize ) return null;

		var entry = native.AsSpan( offset + (int)index * EntrySize, EntrySize );
		var sector = BinaryPrimitives.ReadUInt64LittleEndian( entry[16..] );
		var actorCount = Count( entry, 28 );
		var shapeCount = Count( entry, 30 );
		var positionCount = Count( entry, 32 );
		var rotationCount = Count( entry, 34 );
		var scaleCount = Count( entry, 36 );
		var presetCount = Count( entry, 40 );

		var actors = (long)BinaryPrimitives.ReadUInt32LittleEndian( entry[24..] );
		var shapeInfos = actors + actorCount * ActorSize;
		var positions = shapeInfos + shapeCount * ShapeSize;
		var rotations = positions + positionCount * 12;
		var scales = rotations + rotationCount * 16;
		var presets = scales + scaleCount * 12 + Count( entry, 38 ) * 8;
		var end = presets + presetCount * 8 + Count( entry, 42 ) * 4 + Count( entry, 44 );
		if ( end > compiled.Length ) throw new InvalidDataException( "Cooked collision entry lies outside its data." );

		var shapes = new List<CollisionShape>();
		var data = compiled.AsSpan();
		for ( var a = 0; a < actorCount; a++ )
		{
			var actor = data.Slice( (int)actors + a * ActorSize, ActorSize );
			var pose = new Transform(
				RedSpace.Position( Fixed( actor, 0 ), Fixed( actor, 4 ), Fixed( actor, 8 ) ) - origin,
				Quaternion( actor, 16 ) );

			var scaleIndex = BinaryPrimitives.ReadInt16LittleEndian( actor[36..] );
			var scale = scaleIndex >= 0 && scaleIndex < scaleCount ? Scale( data, (int)scales + scaleIndex * 12 ) : Vector3.One;

			var first = Count( actor, 32 );
			var last = Math.Min( first + Count( actor, 34 ), shapeCount );
			for ( var s = first; s < last; s++ )
			{
				var shape = data.Slice( (int)shapeInfos + s * ShapeSize, ShapeSize );
				var preset = shape[24];
				if ( preset >= presetCount || !cache.IsSolid( BinaryPrimitives.ReadUInt64LittleEndian( data[((int)presets + preset * 8)..] ) ) ) continue;

				var position = BinaryPrimitives.ReadInt16LittleEndian( shape[20..] );
				var rotation = BinaryPrimitives.ReadInt16LittleEndian( shape[22..] );
				var local = new Transform(
					position >= 0 && position < positionCount ? Position( data, (int)positions + position * 12 ) : Vector3.Zero,
					rotation >= 0 && rotation < rotationCount ? Quaternion( data, (int)rotations + rotation * 16 ) : Rotation.Identity );

				if ( Shape( sector, shape, pose.ToWorld( local ).WithScale( scale ) ) is { } placed )
					shapes.Add( placed );
			}
		}

		if ( shapes.Count == 0 ) return null;

		var extents = Scale( entry, 0 ) * RedSpace.MetersToInches;
		var distance = streamingDistance > 0 ? streamingDistance * RedSpace.MetersToInches : float.PositiveInfinity;
		return new CollisionEntry( new BBox( center - extents, center + extents ), distance, [.. shapes] );
	}

	static CollisionShape? Shape( ulong sector, ReadOnlySpan<byte> shape, Transform transform ) => shape[12] switch
	{
		0 => new CollisionShape( CollisionShapeKind.Box, transform, RedSpace.Scale( Float( shape, 0 ), Float( shape, 4 ), Float( shape, 8 ) ) * RedSpace.MetersToInches ),
		1 => new CollisionShape( CollisionShapeKind.Sphere, transform, new Vector3( Float( shape, 0 ), 0, 0 ) * RedSpace.MetersToInches ),
		2 => new CollisionShape( CollisionShapeKind.Capsule, transform, new Vector3( Float( shape, 0 ), Float( shape, 4 ) * 0.5f, 0 ) * RedSpace.MetersToInches ),
		3 => new CollisionShape( CollisionShapeKind.Convex, transform, Mesh: (sector, BinaryPrimitives.ReadUInt64LittleEndian( shape )) ),
		4 => new CollisionShape( CollisionShapeKind.Mesh, transform, Mesh: (sector, BinaryPrimitives.ReadUInt64LittleEndian( shape )) ),
		_ => null,
	};

	static int Count( ReadOnlySpan<byte> data, int offset ) => BinaryPrimitives.ReadUInt16LittleEndian( data[offset..] );

	static float Float( ReadOnlySpan<byte> data, int offset ) => BinaryPrimitives.ReadSingleLittleEndian( data[offset..] );

	static float Fixed( ReadOnlySpan<byte> data, int offset ) => BinaryPrimitives.ReadInt32LittleEndian( data[offset..] ) * FixedPointScale;

	static Vector3 Position( ReadOnlySpan<byte> data, int offset ) => RedSpace.Position( Float( data, offset ), Float( data, offset + 4 ), Float( data, offset + 8 ) );

	/// <summary>
	/// Per-axis sizes, and scales, swap axes like any other (see <see cref="RedSpace.Scale"/>).
	/// </summary>
	static Vector3 Scale( ReadOnlySpan<byte> data, int offset ) => RedSpace.Scale( Float( data, offset ), Float( data, offset + 4 ), Float( data, offset + 8 ) );

	static Rotation Quaternion( ReadOnlySpan<byte> data, int offset ) =>
		RedSpace.Rotation( Float( data, offset ), Float( data, offset + 4 ), Float( data, offset + 8 ), Float( data, offset + 12 ) ).Normal;
}
