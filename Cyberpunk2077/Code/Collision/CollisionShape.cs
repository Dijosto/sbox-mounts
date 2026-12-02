namespace Cyberpunk2077;

internal enum CollisionShapeKind
{
	Box,
	Sphere,
	Capsule,
	Convex,
	Mesh,
}

/// <summary>
/// A cooked collision mesh from the geometry cache, in engine space before its shape's transform: a convex hull's
/// points (no <see cref="Indices"/>), or a triangle mesh.
/// </summary>
internal sealed record CollisionMesh( Vector3[] Vertices, int[] Indices );

/// <summary>
/// One of the game's collision shapes, in scene space. <see cref="Transform"/> places the shape, and its scale stretches
/// it along the shape's own axes. <see cref="Size"/>, in inches before that scale: a box's half extents, a sphere's
/// radius in x, a capsule's radius in x and half the length of its axis in y. The capsule's axis is the shape's z
/// axis. Convex and triangle mesh shapes name their mesh in the geometry cache by
/// <see cref="Mesh"/>: its collision sector and hash.
/// </summary>
internal readonly record struct CollisionShape( CollisionShapeKind Kind, Transform Transform, Vector3 Size = default, (ulong Sector, ulong Hash) Mesh = default );

/// <summary>
/// The collision a node record places: shapes the game creates once the player is within
/// <see cref="StreamingDistance"/> (inches) of <see cref="Bounds"/>, both in scene space.
/// </summary>
internal sealed record CollisionEntry( BBox Bounds, float StreamingDistance, CollisionShape[] Shapes )
{
	/// <summary>
	/// Any thread. The meshes the entry's shapes use, read from the geometry cache. Meshes that couldn't be read are
	/// left out, with a warning.
	/// </summary>
	public Dictionary<(ulong Sector, ulong Hash), CollisionMesh> ReadMeshes( CollisionCache cache )
	{
		var meshes = new Dictionary<(ulong Sector, ulong Hash), CollisionMesh>();
		string failure = null;
		var failed = 0;

		foreach ( var shape in Shapes )
		{
			if ( shape.Kind is not (CollisionShapeKind.Convex or CollisionShapeKind.Mesh) || meshes.ContainsKey( shape.Mesh ) ) continue;

			CollisionMesh mesh = null;
			try
			{
				mesh = cache.Mesh( shape.Mesh.Sector, shape.Mesh.Hash ) ?? throw new InvalidDataException( "it isn't in the geometry cache" );
			}
			catch ( InvalidDataException e )
			{
				failed++;
				failure ??= $"{shape.Mesh.Hash:x16}: {e.Message}";
			}

			meshes[shape.Mesh] = mesh;
		}

		if ( failed > 0 )
			Log.Warning( $"Left out {failed} collision meshes, e.g. {failure}" );

		return meshes;
	}
}
