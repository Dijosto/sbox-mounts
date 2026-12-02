namespace Cyberpunk2077;

/// <summary>
/// Static collision built from some of the game's own collision shapes (see <see cref="CookedCollision"/>), which
/// are in scene space.
/// </summary>
[Title( "World Collision" ), Category( "Cyberpunk 2077" ), Icon( "fence" )]
public sealed class WorldCollider : Collider
{
	/// <summary>
	/// Tag on the city's collision, as on other mounts' world geometry.
	/// </summary>
	const string Tag = "world";

	internal ArraySegment<CollisionShape> Shapes { get; set; }

	/// <summary>
	/// The meshes of the convex and triangle mesh shapes. One that's missing leaves its shapes out.
	/// </summary>
	internal IReadOnlyDictionary<(ulong Sector, ulong Hash), CollisionMesh> Meshes { get; set; }

	/// <summary>
	/// A mesh's vertices placed in the body's space. Shapes are only ever created on the main thread, one at a time.
	/// </summary>
	static Vector3[] _placed = [];

	/// <summary>
	/// A static collider for some shapes, on a hidden object of its own. The shapes aren't saved, so neither is it.
	/// </summary>
	internal static GameObject Create( GameObject parent, ArraySegment<CollisionShape> shapes, IReadOnlyDictionary<(ulong Sector, ulong Hash), CollisionMesh> meshes )
	{
		var go = new GameObject( parent, false, "Collision" ) { NetworkMode = NetworkMode.Never };
		go.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.Hidden;
		go.Tags.Add( Tag );

		var collider = go.AddComponent<WorldCollider>();
		collider.Shapes = shapes;
		collider.Meshes = meshes;
		collider.Static = true;

		go.Enabled = true;
		return go;
	}

	protected override IEnumerable<PhysicsShape> CreatePhysicsShapes( PhysicsBody targetBody, Transform local )
	{
		var created = new List<PhysicsShape>( Shapes.Count );
		foreach ( var shape in Shapes )
		{
			if ( Create( targetBody, shape, local.ToWorld( shape.Transform ) ) is { } physics )
				created.Add( physics );
		}

		return created;
	}

	PhysicsShape Create( PhysicsBody body, in CollisionShape shape, Transform transform )
	{
		var scale = transform.Scale;
		switch ( shape.Kind )
		{
			case CollisionShapeKind.Box:
				return body.AddBoxShape( transform.Position, transform.Rotation, shape.Size * scale, false );

			case CollisionShapeKind.Sphere:
				return body.AddSphereShape( transform.Position, shape.Size.x * MathF.Max( scale.x, MathF.Max( scale.y, scale.z ) ), false );

			case CollisionShapeKind.Capsule:
				var axis = transform.Rotation.Up * (shape.Size.y * scale.z);
				return body.AddCapsuleShape( transform.Position - axis, transform.Position + axis, shape.Size.x * MathF.Max( scale.x, scale.y ), false );

			default:
				if ( Meshes?.GetValueOrDefault( shape.Mesh ) is not { } mesh ) return null;

				var points = Place( mesh.Vertices, transform );
				return mesh.Indices is null
					? body.AddHullShape( Vector3.Zero, Rotation.Identity, points, false )
					: body.AddMeshShape( points, mesh.Indices );
		}
	}

	static Span<Vector3> Place( Vector3[] vertices, in Transform transform )
	{
		if ( _placed.Length < vertices.Length )
			_placed = new Vector3[vertices.Length];

		for ( var i = 0; i < vertices.Length; i++ )
			_placed[i] = transform.PointToWorld( vertices[i] );

		return _placed.AsSpan( 0, vertices.Length );
	}
}
