using Cyberpunk2077.Red;

namespace Cyberpunk2077;

/// <summary>
/// Where things are on a vehicle model, in model space: what the vehicle's prefab fits its seat, lights, controls and
/// handling to.
/// </summary>
internal sealed record VehicleLayout(
	float FrontRadius, float RearRadius, float FrontWidth, float RearWidth, BBox Bounds,
	Transform Seat, Transform SteeringWheel, Vector3 SteeringAxis, Vector3 LeftHand, Vector3 RightHand,
	Transform GasPedal, Transform BrakePedal, Transform ClutchPedal, Transform LeftHeadlight, Transform RightHeadlight, Transform Exhaust );

/// <summary>
/// Builds a drivable model of a vehicle appearance (<see cref="VehicleTemplate"/>): its meshes on a skeleton laid out
/// as the sandbox's four wheel vehicles expect, with a convex hull of the body to collide with.
/// </summary>
/// <remarks>
/// The bones, where {c} is fl, fr, rl or rr: <c>root</c>, the body; <c>wheel_{c}</c> at the wheel's centre, with
/// <c>wheel_{c}_steer</c> under it at the front and <c>wheel_{c}_spin</c> under that; <c>steering_wheel</c>, and
/// <c>pedal_gas</c>, <c>pedal_brake</c> and <c>pedal_clutch</c>. The deformation rig's bones go onto these: the wheels
/// onto the spin bones, the brakes onto the steer bones (or the wheel bones at the back), the swing arms onto the wheel
/// bones, the steering wheel and pedals onto theirs, and everything else, doors and hood included, onto the body. The
/// origin is on the ground between the wheels.
/// </remarks>
internal static class VehicleModelBuilder
{
	static readonly (string Corner, string Side, bool Front)[] Corners =
	[
		("fl", "front_left", true), ("fr", "front_right", true), ("rl", "back_left", false), ("rr", "back_right", false),
	];

	const int Root = 0;

	/// <summary>
	/// The body collides as this many convex hulls, front to back, so the bonnet and boot sit lower than the roof.
	/// </summary>
	const int HullSlices = 5;

	/// <summary>
	/// How far above the ground the hull starts, as a share of the tyres' radius.
	/// </summary>
	const float HullFloor = 0.4f;

	/// <summary>
	/// How many directions each hull is found in: the body's furthest vertex in each is one of its corners. The engine
	/// builds no hull at all from much more than 40 points.
	/// </summary>
	const int HullDirections = 40;

	/// <summary>
	/// Inches between pedals, where the rig doesn't say.
	/// </summary>
	const float PedalSpacing = 4;

	sealed record Bone( string Name, int Parent, Transform Rest );

	/// <summary>
	/// A drawn chunk, in model space before the origin goes down to the ground. <see cref="Body"/>: part of the hull.
	/// <see cref="Wheel"/>: a wheel's own mesh, rigid on its spin bone, which sizes the tyres.
	/// </summary>
	sealed record Chunk( SkinnedVertex[] Vertices, int[] Indices, Material Material, bool Body, bool Wheel );

	public static (Model Model, VehicleLayout Layout) Build( GameMount mount, string name, string entity, string appearance )
	{
		var template = VehicleTemplate.Read( mount, entity, appearance );
		var bones = Skeleton( template );
		var mapping = Mapping( template, bones );

		var chunks = new List<Chunk>();
		foreach ( var mesh in template.Meshes )
			chunks.AddRange( BuildChunks( mount, template, mesh, mapping ) );

		if ( chunks.Count == 0 ) throw new InvalidDataException( $"{entity} has no meshes to draw." );

		// Each wheel's bones go to the middle of its tyre, which the rig can have a little in from its outer face. They
		// only move along the axle, which the wheel turns about anyway.
		foreach ( var (corner, _, _) in Corners )
		{
			var spin = BoneIndex( bones, $"wheel_{corner}_spin" );
			var across = Spun( chunks, bones, spin ).Select( p => p.y ).ToList();
			if ( across.Count == 0 ) continue;

			var middle = (across.Max() + across.Min()) / 2;
			for ( var b = 0; b < bones.Count; b++ )
				if ( bones[b].Name.StartsWith( $"wheel_{corner}", StringComparison.Ordinal ) ) bones[b] = bones[b] with { Rest = bones[b].Rest.WithPosition( bones[b].Rest.Position + Vector3.Left * middle ) };
		}

		// The tyres' size: how far they reach from the axle, and along it
		IEnumerable<int> Axle( bool front ) => Corners.Where( c => c.Front == front ).Select( c => BoneIndex( bones, $"wheel_{c.Corner}_spin" ) );
		float Radius( bool front ) => Axle( front ).SelectMany( b => Spun( chunks, bones, b ) ).Select( p => p.WithY( 0 ).Length ).DefaultIfEmpty( 13 ).Max();
		float Width( bool front ) => Axle( front ).Select( b => Spun( chunks, bones, b ).Select( p => p.y ).ToList() )
			.Where( across => across.Count > 0 ).Select( across => across.Max() - across.Min() ).DefaultIfEmpty( 8 ).Max();

		var (frontRadius, rearRadius) = (Radius( true ), Radius( false ));
		var ground = new Vector3( 0, 0, Corners.Select( c => bones[BoneIndex( bones, $"wheel_{c.Corner}" )].Rest.Position.z - (c.Front ? frontRadius : rearRadius) ).Average() );

		var builder = Model.Builder.WithName( name );
		builder.AddBones( bones.Select( b => new ModelBuilder.Bone( b.Name, b.Parent >= 0 ? bones[b.Parent].Name : null, b.Rest.Position - ground, b.Rest.Rotation ) ).ToArray() );

		// Low-hanging bits such as mud flaps would drag along the ground: the hull stays clear of it, and the wheels hold
		// the car up
		var floor = MathF.Min( frontRadius, rearRadius ) * HullFloor;
		var hull = new List<Vector3>();
		var mins = new Vector3( float.MaxValue );
		var maxs = new Vector3( float.MinValue );

		foreach ( var chunk in chunks )
		{
			for ( var v = 0; v < chunk.Vertices.Length; v++ )
			{
				chunk.Vertices[v].Position -= ground;
				mins = Vector3.Min( mins, chunk.Vertices[v].Position );
				maxs = Vector3.Max( maxs, chunk.Vertices[v].Position );

				if ( chunk.Body && chunk.Vertices[v].BlendIndices.r == Root && chunk.Vertices[v].Position.z > floor ) hull.Add( chunk.Vertices[v].Position );
			}

			var built = new Mesh( chunk.Material );
			built.CreateVertexBuffer( chunk.Vertices.Length, chunk.Vertices );
			built.CreateIndexBuffer( chunk.Indices.Length, chunk.Indices );
			built.Bounds = BBox.FromPoints( chunk.Vertices.Select( x => x.Position ) );
			builder.AddMesh( built );
		}

		var bounds = new BBox( mins, maxs );
		builder.WithViewBounds( bounds );
		foreach ( var slice in Slices( hull ) )
			if ( HullCorners( slice ) is { Count: >= 4 } corners ) builder.AddCollisionHull( corners );

		Transform Rest( string bone ) => bones[BoneIndex( bones, bone )].Rest.WithPosition( bones[BoneIndex( bones, bone )].Rest.Position - ground );
		Transform At( Transform? placement, Transform fallback ) => placement is { } p ? RedSpace.ToEngine( p ).WithPosition( RedSpace.ToEngine( p ).Position - ground ) : fallback;

		var steering = Rest( "steering_wheel" );
		var seat = At( template.Bone( "seat_front_left" ), steering.WithPosition( steering.Position + new Vector3( -16, 0, -16 ) ) );
		var front = bounds.Maxs.x;
		var layout = new VehicleLayout(
			frontRadius, rearRadius, Width( true ), Width( false ), bounds,
			seat, steering, SteeringAxis( template ),
			At( template.Bone( "steering_left" ), steering ).Position, At( template.Bone( "steering_right" ), steering ).Position,
			Rest( "pedal_gas" ), Rest( "pedal_brake" ), Rest( "pedal_clutch" ),
			Headlight( template, "left", ground, new Vector3( front, bounds.Maxs.y * 0.7f, bounds.Center.z ) ),
			Headlight( template, "right", ground, new Vector3( front, bounds.Mins.y * 0.7f, bounds.Center.z ) ),
			At( template.Exhaust, new Transform( new Vector3( bounds.Mins.x, 0, bounds.Mins.z + 10 ) ) ).WithRotation( Rotation.LookAt( Vector3.Backward ) ) );

		return (builder.Create(), layout);
	}

	/// <summary>
	/// The body, then each wheel's bones, the steering wheel and the pedals, where the rig has them. Engine space.
	/// </summary>
	static List<Bone> Skeleton( VehicleTemplate template )
	{
		Transform At( string bone, Transform fallback ) => template.Bone( bone ) is { } rest ? RedSpace.ToEngine( rest ) : fallback;

		var bones = new List<Bone> { new( "root", -1, Transform.Zero ) };
		foreach ( var (corner, side, front) in Corners )
		{
			var centre = new Transform( At( $"wheel_{side}", Transform.Zero ).Position );
			bones.Add( new Bone( $"wheel_{corner}", Root, centre ) );
			if ( front ) bones.Add( new Bone( $"wheel_{corner}_steer", bones.Count - 1, centre ) );
			bones.Add( new Bone( $"wheel_{corner}_spin", bones.Count - 1, centre ) );
		}

		var steering = At( "steering_wheel_turn", At( "steering_wheel", new Transform( new Vector3( 20, 18, 25 ) ) ) );
		bones.Add( new Bone( "steering_wheel", Root, steering ) );

		// The pedals swing about the car's left axis, so their rotations don't matter. Rigs that keep them all in one
		// place get them spread out under the driver's feet.
		var brake = At( "break_pedal", At( "pedals", steering.WithPosition( steering.Position + new Vector3( 15, 0, -22 ) ) ) ).Position;
		var gas = At( "throttle_pedal", new Transform( brake ) ).Position;
		if ( gas.Distance( brake ) < 1 ) gas = brake + Vector3.Right * PedalSpacing;

		bones.Add( new Bone( "pedal_gas", Root, new Transform( gas ) ) );
		bones.Add( new Bone( "pedal_brake", Root, new Transform( brake ) ) );
		bones.Add( new Bone( "pedal_clutch", Root, new Transform( brake + Vector3.Left * PedalSpacing ) ) );
		return bones;
	}

	static int BoneIndex( List<Bone> bones, string name ) => bones.FindIndex( b => b.Name == name );

	/// <summary>
	/// Which of the model's bones each rig bone goes onto: its own if it has one, else its parent's.
	/// </summary>
	static int[] Mapping( VehicleTemplate template, List<Bone> bones )
	{
		var own = new Dictionary<string, string>( StringComparer.Ordinal )
		{
			["steering_wheel_turn"] = "steering_wheel",
			["steering_wheel"] = "steering_wheel",
			["throttle_pedal"] = "pedal_gas",
			["break_pedal"] = "pedal_brake",
		};

		foreach ( var (corner, side, front) in Corners )
		{
			own[$"wheel_{side}"] = $"wheel_{corner}_spin";
			own[$"break_{side}"] = front ? $"wheel_{corner}_steer" : $"wheel_{corner}";
			own[$"swingarm_{side}"] = $"wheel_{corner}";
		}

		var rig = template.Rig;
		var mapping = new int[rig.Count];
		for ( var bone = 0; bone < rig.Count; bone++ )
		{
			mapping[bone] = own.TryGetValue( rig.BoneNames[bone], out var name ) ? BoneIndex( bones, name )
				: rig.Parents[bone] >= 0 ? mapping[rig.Parents[bone]]
				: Root;
		}

		return mapping;
	}

	/// <summary>
	/// A mesh's drawn chunks, in model space and skinned to the model's bones.
	/// </summary>
	static IEnumerable<Chunk> BuildChunks( GameMount mount, VehicleTemplate template, VehicleMesh mesh, int[] mapping )
	{
		var file = MeshConverter.Open( mount, mesh.Mesh );
		if ( file is null )
		{
			Log.Warning( $"Vehicle mesh {mesh.Mesh} ({mesh.Name}) isn't in the archives." );
			yield break;
		}

		MeshConverter.MeshDescription description;
		int[] bones;
		Transform placement = default;
		Vector3 scale = default;

		try
		{
			if ( mesh.Skinned )
			{
				var names = file.Array( "boneNames" ).Select( n => n as string ).ToArray();
				var inverseBinds = file.Objects( "boneRigMatrices" ).Select( RedMatrix.From ).ToArray();
				var rigBones = names.Select( template.Rig.IndexOf ).ToArray();
				if ( inverseBinds.Length != names.Length ) throw new InvalidDataException( "its bind matrices don't match its bones" );

				var skin = rigBones.Select( ( b, i ) => inverseBinds[i].Then( b >= 0 ? RedMatrix.From( template.Rest[b] ) : RedMatrix.Identity ) ).ToArray();
				bones = rigBones.Select( b => b >= 0 ? mapping[b] : Root ).ToArray();
				description = MeshConverter.Prepare( mount, file, mesh.Mesh.ToString(), skin, null, weights: true, appearance: mesh.Appearance );
			}
			else
			{
				bones = [mesh.Bone is not null && template.Rig.IndexOf( mesh.Bone ) is >= 0 and var bone ? mapping[bone] : Root];
				placement = RedSpace.ToEngine( mesh.Placement );
				scale = RedSpace.Scale( mesh.Scale.x, mesh.Scale.y, mesh.Scale.z );
				description = MeshConverter.Prepare( mount, file, mesh.Mesh.ToString(), null, null, appearance: mesh.Appearance );
			}
		}
		catch ( Exception e )
		{
			Log.Warning( e, $"Couldn't read vehicle mesh {mesh.Mesh} ({mesh.Name})" );
			yield break;
		}

		// Chunks without a LOD of their own beside ones with, such as a tyre's flat and torn variants, aren't drawn
		var hasLods = description.Parts.Any( p => p.Lods != 0 );
		var seen = new List<MeshConverter.Part>();
		foreach ( var part in description.Parts )
		{
			if ( hasLods ? (part.Lods & 1) == 0 : part.Lods != 0 && (part.Lods & 1) == 0 ) continue;
			if ( part.Chunk < 64 && (mesh.ChunkMask >> part.Chunk & 1) == 0 ) continue;

			var alternative = seen.Any( earlier => IsAlternative( description, earlier, part ) );
			seen.Add( part );
			if ( alternative ) continue;

			var vertices = new SkinnedVertex[part.Vertices.Length];
			for ( var v = 0; v < vertices.Length; v++ )
			{
				if ( mesh.Skinned )
				{
					var (meshBones, weights) = (part.Weights[v].Bones, part.Weights[v].Weights);
					vertices[v] = new SkinnedVertex( part.Vertices[v], new Color32( Map( meshBones.r ), Map( meshBones.g ), Map( meshBones.b ), Map( meshBones.a ) ), weights );
				}
				else
				{
					vertices[v] = new SkinnedVertex( Place( part.Vertices[v], placement, scale ), new Color32( (byte)bones[0], 0, 0, 0 ), new Color32( 255, 0, 0, 0 ) );
				}
			}

			var slot = description.Materials[part.MaterialSlot];
			var wheel = !mesh.Skinned && mesh.Bone?.StartsWith( "wheel_", StringComparison.Ordinal ) == true;
			yield return new Chunk( vertices, part.Indices, Material( mount, slot, part.TwoSided ), IsBody( mesh ), wheel );
		}

		byte Map( byte meshBone ) => (byte)(meshBone < bones.Length ? bones[meshBone] : Root);
	}

	/// <summary>
	/// Whether a chunk is another version of an earlier one: a bumper's lights and trims repeated for each of its
	/// options, a wheel in two levels of detail, an interior with its low-detail stand-in (an "_lod" material), all at
	/// the mesh's most detailed LOD. The game shows one at a time; drawn together they fight over the same pixels.
	/// </summary>
	static bool IsAlternative( MeshConverter.MeshDescription description, MeshConverter.Part earlier, MeshConverter.Part part )
	{
		var (a, b) = (earlier.Bounds, part.Bounds);
		var mins = Vector3.Max( a.Mins, b.Mins );
		var maxs = Vector3.Min( a.Maxs, b.Maxs );
		if ( mins.x > maxs.x || mins.y > maxs.y || mins.z > maxs.z ) return false;

		// Flat pieces have no volume, so the overlap is measured with each side at least a tenth of an inch
		static float Volume( Vector3 size ) => Math.Max( size.x, 0.1f ) * Math.Max( size.y, 0.1f ) * Math.Max( size.z, 0.1f );
		var shared = Volume( maxs - mins );
		var overlap = shared / (Volume( a.Size ) + Volume( b.Size ) - shared);
		var apart = (a.Center - b.Center).Length;
		if ( overlap < 0.9f || apart > 0.05f * Math.Max( a.Size.Length, b.Size.Length ) ) return false;

		return earlier.MaterialSlot == part.MaterialSlot || IsLodMaterial( description.Materials[part.MaterialSlot] );
	}

	static bool IsLodMaterial( MeshConverter.MaterialSlot slot ) =>
		slot?.Name[(slot.Name.LastIndexOf( '/' ) + 1)..] is { } name && (name.StartsWith( "lod_", StringComparison.OrdinalIgnoreCase ) || name.Contains( "_lod", StringComparison.OrdinalIgnoreCase ));

	/// <summary>
	/// The body's vertices in slices along its length, each overlapping the next a little so they join up.
	/// </summary>
	static IEnumerable<List<Vector3>> Slices( List<Vector3> points )
	{
		if ( points.Count == 0 ) yield break;

		var box = BBox.FromPoints( points );
		var length = box.Size.x / HullSlices;
		for ( var i = 0; i < HullSlices; i++ )
		{
			var (from, to) = (box.Mins.x + length * (i - 0.1f), box.Mins.x + length * (i + 1.1f));
			yield return points.Where( p => p.x >= from && p.x <= to ).ToList();
		}
	}

	/// <summary>
	/// Points on the convex hull of a cloud: the furthest point in each of many directions spread over the sphere,
	/// stretched to the cloud's box so they're as dense along its length as across it.
	/// </summary>
	static List<Vector3> HullCorners( List<Vector3> points )
	{
		if ( points.Count == 0 ) return [];

		var box = BBox.FromPoints( points );
		var corners = new HashSet<Vector3>();
		for ( var i = 0; i < HullDirections; i++ )
		{
			// A Fibonacci sphere
			var z = 1 - 2 * (i + 0.5f) / HullDirections;
			var around = MathF.PI * (3 - MathF.Sqrt( 5 )) * i;
			var r = MathF.Sqrt( 1 - z * z );
			var direction = new Vector3( MathF.Cos( around ) * r * box.Size.x, MathF.Sin( around ) * r * box.Size.y, z * box.Size.z );
			corners.Add( points.MaxBy( p => Vector3.Dot( p - box.Center, direction ) ) );
		}

		return corners.ToList();
	}

	/// <summary>
	/// What the hull is made of: the body and everything fixed to it, not the wheels, glass or interior.
	/// </summary>
	static bool IsBody( VehicleMesh mesh ) => mesh.Bone?.StartsWith( "wheel_", StringComparison.Ordinal ) != true
		&& !mesh.Name.StartsWith( "window", StringComparison.Ordinal ) && !mesh.Name.StartsWith( "interior", StringComparison.Ordinal );

	static Vertex Place( Vertex vertex, Transform placement, Vector3 scale )
	{
		vertex.Position = placement.PointToWorld( vertex.Position * scale );
		vertex.Normal = (placement.Rotation * (vertex.Normal / scale)).Normal;
		var tangent = new Vector3( vertex.Tangent.x, vertex.Tangent.y, vertex.Tangent.z );
		vertex.Tangent = new Vector4( (placement.Rotation * (tangent * scale)).Normal, vertex.Tangent.w );
		return vertex;
	}

	static Material Material( GameMount mount, MeshConverter.MaterialSlot slot, bool twoSided )
	{
		if ( slot?.Description is not { } description ) return MaterialConverter.Fallback;

		try
		{
			return mount.KeepMaterial( twoSided && !description.TwoSided ? description with { TwoSided = true } : description );
		}
		catch ( Exception e )
		{
			Log.Warning( e, $"Couldn't build material {slot.Name}" );
			return MaterialConverter.Fallback;
		}
	}

	/// <summary>
	/// The vertices of a wheel's own meshes, from its spin bone. Not what else spins with it, such as a drive shaft
	/// reaching in.
	/// </summary>
	static IEnumerable<Vector3> Spun( List<Chunk> chunks, List<Bone> bones, int spin ) => chunks
		.Where( c => c.Wheel )
		.SelectMany( c => c.Vertices )
		.Where( v => v.BlendIndices.r == spin )
		.Select( v => v.Position - bones[spin].Rest.Position );

	/// <summary>
	/// The steering column's axis, pointing at the driver: of the steering wheel's axes, the one most along the car.
	/// </summary>
	static Vector3 SteeringAxis( VehicleTemplate template )
	{
		if ( (template.Bone( "steering_wheel_turn" ) ?? template.Bone( "steering_wheel" )) is not { } wheel ) return new Vector3( -0.94f, 0, 0.34f );

		var rotation = RedSpace.ToEngine( wheel ).Rotation;
		var axis = new[] { rotation.Forward, rotation.Left, rotation.Up }.MaxBy( a => MathF.Abs( a.x ) );
		return axis.x > 0 ? -axis : axis;
	}

	/// <summary>
	/// A headlight's place, shining the way the game aims it: down its light's local Y axis.
	/// </summary>
	static Transform Headlight( VehicleTemplate template, string side, Vector3 ground, Vector3 fallback )
	{
		var light = template.SpotLights.Where( l => l.Key.StartsWith( $"head_light_{side}", StringComparison.Ordinal ) ).OrderBy( l => l.Key ).Select( l => (Transform?)l.Value ).FirstOrDefault();
		if ( light is not { } placement ) return new Transform( fallback );

		var direction = RedSpace.Direction( placement.Rotation * new Vector3( 0, 1, 0 ) );
		return new Transform( RedSpace.Position( placement.Position ) - ground, Rotation.LookAt( direction ) );
	}
}
