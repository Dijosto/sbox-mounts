using System.Numerics;
using Vec3 = System.Numerics.Vector3;

namespace RealVirtuality;

/// <summary>
/// Geometry-derived layout of a DayZ car model: wheel dimensions, crew seats, steering wheel, headlights, exhaust, and bounds.
/// </summary>
internal sealed class VehicleLayout
{
	public Vector3 MassCenter { get; init; }
	public float MassKg { get; init; } = 1000f;
	public float FrontWheelRadius { get; init; } = 15f;
	public float FrontTyreWidth { get; init; } = 8.5f;
	public float RearWheelRadius { get; init; } = 15f;
	public float RearTyreWidth { get; init; } = 8.5f;
	public Transform DriverSeat { get; init; } = new( new Vector3( 0, 14, 24 ), Rotation.Identity );
	public List<Transform> PassengerSeats { get; init; } = [];
	public Vector3 SteeringWheelPos { get; init; } = new( 18, 14, 38 );
	/// <summary>
	/// The steering column, pointing up and back at the driver, from the model's steering wheel animation.
	/// </summary>
	public Vector3 SteeringWheelAxis { get; init; } = Vector3.Backward;
	public Vector3 LeftHeadlightPos { get; init; } = new( 80, 26, 32 );
	public Vector3 RightHeadlightPos { get; init; } = new( 80, -26, 32 );
	public Vector3 LeftTaillightPos { get; init; } = new( -80, 26, 32 );
	public Vector3 RightTaillightPos { get; init; } = new( -80, -26, 32 );
	public Vector3[] WheelPositions { get; init; } = [];
	public Vector3 ExhaustPos { get; init; } = new( -80, -18, 14 );
	public BBox Bounds { get; init; } = BBox.FromPositionAndSize( Vector3.Up * 36f, new Vector3( 160, 72, 60 ) );
}

/// <summary>
/// Builds a rigged four-wheel drivable <see cref="Model"/> from a DayZ vehicle P3D, oriented +X forward,
/// merging doors, hood, trunk, interior, and engine onto the chassis root and rigging the four road wheels
/// + steering wheel onto the exact bone hierarchy expected by Sandbox's <c>FourWheelVehicle</c>.
/// </summary>
internal sealed class VehicleModelLoader( ArchiveAsset asset, DrivableVehicle vehicle ) : ResourceLoader<RvGameMount>
{
	static readonly string[] Corners = ["fl", "fr", "rl", "rr"];

	const int BoneRoot = 0;
	const int BoneWheelBase = 1; // 1..4: wheel_fl..wheel_rr
	const int BoneSpinBase = 5;  // 5..8: wheel_fl_spin..wheel_rr_spin
	const int BoneSteerWheel = 9;

	struct SkinnedVertex
	{
		public Vector3 Position;
		public Vector3 Normal;
		public Vector4 Tangent;
		public Color32 Color;
		public Vector2 UV;
		public Vector2 UV1;
		public Color32 Bones;
		public Color32 Weights;
	}

	static readonly VertexAttribute[] SkinLayout =
	[
		new( VertexAttributeType.Position, VertexAttributeFormat.Float32, 3 ),
		new( VertexAttributeType.Normal, VertexAttributeFormat.Float32, 3 ),
		new( VertexAttributeType.Tangent, VertexAttributeFormat.Float32, 4 ),
		new( VertexAttributeType.Color, VertexAttributeFormat.UInt8, 4 ),
		new( VertexAttributeType.TexCoord, VertexAttributeFormat.Float32, 2 ),
		new( VertexAttributeType.TexCoord, VertexAttributeFormat.Float32, 2, 1 ),
		new( VertexAttributeType.BlendIndices, VertexAttributeFormat.UInt8, 4 ),
		new( VertexAttributeType.BlendWeights, VertexAttributeFormat.UInt8, 4 )
	];

	internal VehicleLayout Layout { get; private set; }

	/// <summary>
	/// Lifts models authored around their centre (Arma 2/3) so the tyres rest on Z = 0. Set per load, on the loading thread.
	/// </summary>
	[ThreadStatic] static float zShift;

	static Vector3 ToCarPoint( Vec3 rv, bool flip180 )
	{
		var p = RvUtility.EnginePoint( rv );
		return flip180 ? new Vector3( -p.x, -p.y, p.z + zShift ) : new Vector3( p.x, p.y, p.z + zShift );
	}

	static Vector3 ToCarDir( Vec3 rv, bool flip180 )
	{
		var d = RvUtility.EngineDirection( rv );
		return flip180 ? new Vector3( -d.x, -d.y, d.z ) : d;
	}

	/// <summary>
	/// Detects whether the P3D faces -X in engine space (standard for DayZ/Arma cars) so we rotate 180 degrees
	/// around Z to face +X forward for Sandbox's FourWheelVehicle.
	/// </summary>
	static bool ShouldFlip180( OdolModel.MeshData lod0, Dictionary<string, Vector3> rawMemory )
	{
		// Check headlights first: headlights are always at the front of the car.
		if ( rawMemory.TryGetValue( "light_left", out var ll )
			|| rawMemory.TryGetValue( "light_1_1", out ll )
			|| rawMemory.TryGetValue( "l svetlo", out ll )
			|| rawMemory.TryGetValue( "light_l", out ll ) )
			return ll.x < 0f;

		// Otherwise check hood vs trunk proxy X.
		float hoodX = 0f, trunkX = 0f;
		bool hasHood = false, hasTrunk = false;
		foreach ( var proxy in lod0.Proxies )
		{
			string lower = proxy.Path.ToLowerInvariant();
			if ( lower.Contains( "hood" ) ) { hoodX = RvUtility.EnginePoint( proxy.Origin ).x; hasHood = true; }
			else if ( lower.Contains( "trunk" ) ) { trunkX = RvUtility.EnginePoint( proxy.Origin ).x; hasTrunk = true; }
		}
		if ( hasHood && hasTrunk )
			return hoodX < trunkX;
		if ( hasHood )
			return hoodX < 0f;

		return true;
	}

	protected override object Load()
	{
		var source = new OdolModel( asset.Read(), vehicle.TextureOverrides );
		var visuals = Enumerable.Range( 0, source.Resolutions.Length )
			.Where( i => LodResolution.IsVisual( source.Resolutions[i] ) )
			.OrderBy( i => source.Resolutions[i] )
			.ToArray();

		if ( visuals.Length == 0 )
			return null;

		var lod0 = source.ReadVisualLod( visuals[0], skinned: true );
		zShift = 0f;
		var rawMemory = ReadMemoryPoints( source, flip180: false );
		bool flip180 = ShouldFlip180( lod0, rawMemory );

		// Models authored around their centre sit with the tyres below the origin. Find that first and lift everything.
		var preMemory = flip180 ? ReadMemoryPoints( source, flip180: true ) : rawMemory;
		var preProxies = FindRoadWheelProxies( source, lod0, preMemory, flip180, out var preCenters, out var preRadii, out _ );
		if ( preProxies.All( p => p < 0 ) )
			FindRoadWheelBones( source, lod0, preMemory, flip180, out preCenters, out preRadii, out _ );
		// Older Arma cars use LandContact points for the tyre patches. Their wheel
		// selections can include the suspension and give an oversized visual radius.
		int contactLod = vehicle.ModelPath.StartsWith( "ca/wheeled", StringComparison.OrdinalIgnoreCase )
			? source.FindLod( LodResolution.LandContact ) : -1;
		var contacts = contactLod >= 0 ? source.ReadLod( contactLod ).Positions : null;
		SetGroundContacts( contacts, flip180, preCenters, preRadii );
		float minTireZ = Enumerable.Range( 0, 4 ).Min( i => preCenters[i].z - preRadii[i] );
		zShift = MathF.Abs( minTireZ ) > 1f ? -minTireZ : 0f;

		var memory = ReadMemoryPoints( source, flip180 );

		// Locate the four road wheel proxies, or fall back to bone-weighted wheels (Arma 2 / Arma 3).
		var wheelProxies = FindRoadWheelProxies( source, lod0, memory, flip180, out var wheelCenters, out var wheelRadii, out var wheelWidths );
		Dictionary<int, int> boneWheelMap = null;
		if ( wheelProxies.All( p => p < 0 ) )
			boneWheelMap = FindRoadWheelBones( source, lod0, memory, flip180, out wheelCenters, out wheelRadii, out wheelWidths );

		SetGroundContacts( contacts, flip180, wheelCenters, wheelRadii );

		// The steering wheel turns about the pivot and axis of the model's own steering animation, on its bone.
		var wheelAnimation = source.SteeringWheel;
		int driveWheelBone = wheelAnimation?.Bone ?? -1;
		Vector3? steerPivot = wheelAnimation is null ? null : ToCarPoint( wheelAnimation.Pivot, flip180 );
		var steerAxis = wheelAnimation is null ? Vector3.Backward : -ToCarDir( wheelAnimation.Axis, flip180 ).Normal;
		var rimCentre = steerPivot is { } rimPivot ? SteeringRimCentre( lod0, driveWheelBone, rimPivot, flip180 ) : null;

		var builder = Model.Builder.WithName( Path );
		var mass = float.IsFinite( source.Mass ) && source.Mass > 0 ? source.Mass : 1000f;
		builder.WithMass( mass );

		// Exact skeleton expected by Sandbox's FourWheelVehicle.Rig.Create().
		builder.AddBone( "root", Vector3.Zero, Rotation.Identity );
		for ( int i = 0; i < 4; i++ )
			builder.AddBone( $"wheel_{Corners[i]}", wheelCenters[i], Rotation.Identity, "root" );
		for ( int i = 0; i < 4; i++ )
			builder.AddBone( $"wheel_{Corners[i]}_spin", wheelCenters[i], Rotation.Identity, $"wheel_{Corners[i]}" );
		if ( steerPivot is { } pivot )
			builder.AddBone( "steering_wheel", pivot, Rotation.Identity, "root" );

		int[] lodSlots = visuals.Length switch
		{
			1 => [visuals[0]],
			2 => [visuals[0], visuals[1]],
			_ => [visuals[0], visuals[visuals.Length / 2], visuals[^1]]
		};

		var bounds = BBox.FromPositionAndSize( Vector3.Up * 36f, new Vector3( 140, 70, 56 ) );
		bool boundsInit = false;
		var proxyCache = new Dictionary<string, OdolModel>( StringComparer.OrdinalIgnoreCase );

		var closedPose = source.Doors.Any( d => d.Start != 0 )
			? Enumerable.Range( 0, source.BoneNames.Length ).Select( bone => RestPose( source, bone ) ).ToArray()
			: null;
		for ( int slot = 0; slot < lodSlots.Length; slot++ )
		{
			int lodIndex = lodSlots[slot];
			var geometry = slot == 0 ? lod0 : source.ReadVisualLod( lodIndex, skinned: closedPose is not null || boneWheelMap is { Count: > 0 } );
			geometry = BakeClosedPose( geometry, closedPose );
			float resolution = source.Resolutions[lodIndex];

			// Body mesh: only vertices explicitly bound to drivewheel AND within 16" of the steering wheel pivot
			// skin to BoneSteerWheel; everything else stays solidly on BoneRoot.
			foreach ( var group in geometry.Sections.Where( s => s.IsDrawable )
				.GroupBy( s => (s.Texture, s.Multi) ) )
			{
				if ( IsDamagedGlassSection( group.Key.Texture, group.Key.Multi ) )
					continue;
				var surface = VehicleSurface( group.Key.Texture, group.Key.Multi );
				var mesh = BuildSkinnedMesh( geometry, group, surface, flip180,
					slot == 0 ? driveWheelBone : -1, steerPivot, BoneSteerWheel, BoneRoot, boneWheelMap, wheelCenters, wheelRadii, out var meshBounds );
				builder.AddMesh( mesh, slot );
				if ( slot == 0 )
				{
					bounds = boundsInit ? bounds.AddBBox( meshBounds ) : meshBounds;
					boundsInit = true;
				}
			}

			// Attach proxies: road wheels skinned to wheel_*_spin, everything else (doors/hood/trunk/interior/engine) to root.
			var lodWheels = slot == 0 ? wheelProxies : FindRoadWheelProxies( source, geometry, memory, flip180, out _, out _, out _ );
			var wheelProxySet = new Dictionary<int, int>();
			for ( int c = 0; c < 4; c++ )
			{
				if ( lodWheels[c] >= 0 )
					wheelProxySet[lodWheels[c]] = c;
			}

			for ( int pIdx = 0; pIdx < geometry.Proxies.Length; pIdx++ )
			{
				var proxy = geometry.Proxies[pIdx];
				if ( IsCrewProxy( proxy.Path ) )
					continue;

				int targetBone = wheelProxySet.TryGetValue( pIdx, out int corner ) ? BoneSpinBase + corner : BoneRoot;

				if ( targetBone == BoneRoot && !IsVehiclePartProxy( proxy.Path ) )
					continue;

				AppendProxyMeshes( builder, proxy, resolution, RestPose( source, proxy.Bone ), targetBone, slot, flip180, proxyCache, ref bounds );
			}

			builder.WithLodDistance( slot, slot == 0 ? 0 : slot * 1600f );
		}

		// Build chassis collision trimmed above the wheel axles so raycast suspension carries the car cleanly.
		float minWheelAxleZ = wheelCenters.Min( c => c.z );
		AddChassisCollision( builder, source, bounds, minWheelAxleZ, flip180 );

		// Extract seats, steering wheel, headlights, taillights, and exhaust for VehiclePrefabLoader.
		ExtractSeats( lod0, bounds, flip180, wheelCenters, out var driverSeat, out var passengerSeats );
		ExtractHeadlights( memory, bounds, out var leftLight, out var rightLight );
		ExtractTaillights( memory, bounds, out var leftTail, out var rightTail );
		var finalSteerPos = rimCentre ?? steerPivot ?? new Vector3( driverSeat.Position.x + 17f, driverSeat.Position.y, driverSeat.Position.z + 17f );
		var exhaustPos = memory.TryGetValue( "exhaust_end", out var ex ) ? ex
			: new Vector3( bounds.Mins.x + 2f, -bounds.Size.y * 0.25f, bounds.Mins.z + 12f );

		Layout = new VehicleLayout
		{
			MassKg = mass,
			MassCenter = source.CenterOfMass is { } center ? ToCarPoint( center, flip180 ) : wheelCenters.Aggregate( Vector3.Zero, ( sum, point ) => sum + point ) / 4,
			FrontWheelRadius = (wheelRadii[0] + wheelRadii[1]) * 0.5f,
			FrontTyreWidth = (wheelWidths[0] + wheelWidths[1]) * 0.5f,
			RearWheelRadius = (wheelRadii[2] + wheelRadii[3]) * 0.5f,
			RearTyreWidth = (wheelWidths[2] + wheelWidths[3]) * 0.5f,
			DriverSeat = driverSeat,
			PassengerSeats = passengerSeats,
			SteeringWheelPos = finalSteerPos,
			SteeringWheelAxis = steerAxis,
			LeftHeadlightPos = leftLight,
			RightHeadlightPos = rightLight,
			LeftTaillightPos = leftTail,
			RightTaillightPos = rightTail,
			WheelPositions = wheelCenters,
			ExhaustPos = exhaustPos,
			Bounds = bounds
		};

		return builder.Create();
	}

	OdolModel LoadProxyModel( string path, Dictionary<string, OdolModel> cache )
	{
		if ( !cache.TryGetValue( path, out var model ) )
		{
			var p3d = Host.Find( path + ".p3d" );
			cache[path] = model = p3d is null ? null : new OdolModel( p3d.OpenRead );
		}
		return model;
	}

	/// <summary>
	/// Where a part on an animated bone rests: the game shows it at its animations' first phase. A part authored
	/// elsewhere, like the Olga's hood modelled open, is turned there by its own rotation and then its parents'.
	/// </summary>
	static Matrix4x4 RestPose( OdolModel owner, int bone )
	{
		var pose = Matrix4x4.Identity;
		for ( int depth = 0; (uint)bone < (uint)owner.BoneNames.Length && depth < owner.BoneNames.Length; depth++ )
		{
			if ( owner.Doors.Find( d => d.Bone == bone ) is { Sliding: false } door && door.Start != 0 )
			{
				pose *= Matrix4x4.CreateTranslation( -door.Pivot )
					* Matrix4x4.CreateFromAxisAngle( Vec3.Normalize( door.Axis ), door.Start )
					* Matrix4x4.CreateTranslation( door.Pivot );
			}

			string parent = owner.BoneParents[bone];
			bone = string.IsNullOrEmpty( parent ) ? -1 : Array.FindIndex( owner.BoneNames, n => n.Equals( parent, StringComparison.OrdinalIgnoreCase ) );
		}

		return pose;
	}

	// The hood panel is a proxy, but the hinges and springs are weighted chassis vertices.
	static OdolModel.MeshData BakeClosedPose( OdolModel.MeshData mesh, Matrix4x4[] pose )
	{
		if ( pose is null || mesh.Skin is null )
			return mesh;

		var positions = mesh.Positions.ToArray();
		var normals = mesh.Normals.ToArray();
		for ( int i = 0; i < positions.Length; i++ )
		{
			if ( !mesh.Weighted[i] )
				continue;
			var (bones, weights) = mesh.Skin[i];
			Vec3 position = default, normal = default;
			int total = 0;
			for ( int shift = 0; shift < 32; shift += 8 )
			{
				int weight = (int)(weights >> shift & 255);
				int bone = (int)(bones >> shift & 255);
				if ( weight == 0 || bone >= pose.Length )
					continue;
				position += Vec3.Transform( mesh.Positions[i], pose[bone] ) * weight;
				normal += Vec3.TransformNormal( mesh.Normals[i], pose[bone] ) * weight;
				total += weight;
			}
			if ( total == 0 )
				continue;
			positions[i] = position / total;
			if ( normal.LengthSquared() > 0 )
				normals[i] = Vec3.Normalize( normal );
		}
		return mesh with { Positions = positions, Normals = normals };
	}

	void AppendProxyMeshes(
		ModelBuilder builder,
		OdolModel.Proxy proxy,
		float resolution,
		Matrix4x4 parentMatrix,
		int boneIndex,
		int lodSlot,
		bool flip180,
		Dictionary<string, OdolModel> cache,
		ref BBox bounds )
	{
		var partModel = LoadProxyModel( proxy.Path, cache );
		if ( partModel is null )
			return;

		int idx = partModel.VisualLods.OrderBy( i => Math.Abs( partModel.Resolutions[i] - resolution) ).FirstOrDefault( -1 );
		if ( idx < 0 )
			return;

		var part = LodResolution.IsVisual( partModel.Resolutions[idx] ) ? partModel.ReadVisualLod( idx ) : partModel.ReadLod( idx );
		var origin = proxy.Origin + proxy.Direction( partModel.ModelCenter );
		var matrix = new Matrix4x4(
			proxy.Right.X, proxy.Right.Y, proxy.Right.Z, 0,
			proxy.Up.X, proxy.Up.Y, proxy.Up.Z, 0,
			proxy.Forward.X, proxy.Forward.Y, proxy.Forward.Z, 0,
			origin.X, origin.Y, origin.Z, 1 ) * parentMatrix;

		if ( !Matrix4x4.Invert( matrix, out var inverse ) )
			return;

		var normalMatrix = Matrix4x4.Transpose( inverse );
		var indices = part.Indices;
		if ( matrix.GetDeterminant() < 0 )
		{
			indices = indices.ToArray();
			RvUtility.ReverseTriangles( indices );
		}

		var transformed = part with
		{
			Positions = part.Positions.Select( v => Vec3.Transform( v, matrix ) ).ToArray(),
			Normals = part.Normals.Select( v => Vec3.Normalize( Vec3.TransformNormal( v, normalMatrix ) ) ).ToArray(),
			Indices = indices
		};

		foreach ( var group in transformed.DrawGroups() )
		{
			if ( IsDamagedGlassSection( group.Key.Texture, group.Key.Multi ) )
				continue;
			if ( group.Key.Multi?.Name?.Contains( "penetration/", StringComparison.OrdinalIgnoreCase ) == true )
				continue;
			var surface = VehicleSurface( group.Key.Texture, group.Key.Multi );
			var mesh = BuildSkinnedMesh( transformed, group, surface, flip180, -1, null, boneIndex, boneIndex, null, null, null, out var meshBounds );
			builder.AddMesh( mesh, lodSlot );
			if ( lodSlot == 0 && meshBounds.Mins.z >= -2f )
				bounds = bounds.AddBBox( meshBounds );
		}
	}

	Material VehicleSurface( string texture, OdolModel.ModelMaterial mat )
	{
		var surface = Host.Surface( texture, mat );
		if ( mat is { Kind: OdolModel.MaterialKind.Layered, SpecularPower: > 0, SpecularTint: { } tint }
			&& mat.Name.StartsWith( "dz/vehicles/wheeled/", StringComparison.OrdinalIgnoreCase ) )
		{
			var paint = surface.CreateCopy();
			paint.Set( "g_flPaintGloss", Math.Clamp( MathF.Max( tint.X, MathF.Max( tint.Y, tint.Z ) ), 0, 1 ) );
			paint.Set( "g_flPaintRoughness", MathF.Pow( 2f / (2f + mat.SpecularPower), 0.25f ) );
			return paint;
		}
		return surface;
	}

	static bool IsDamagedGlassSection( string texture, OdolModel.ModelMaterial mat )
	{
		string tex = texture ?? "";
		string name = mat?.Name ?? "";
		bool isGlass = mat?.Kind == OdolModel.MaterialKind.Glass || tex.Contains( "glass", StringComparison.OrdinalIgnoreCase ) || name.Contains( "glass", StringComparison.OrdinalIgnoreCase )
			|| name.Contains( "window", StringComparison.OrdinalIgnoreCase );
		if ( !isGlass )
			return false;
		// Inner panes are added onto the view for their reflection; they hold nothing to blend over it.
		if ( mat?.AddBlend == true )
			return true;
		return tex.Contains( "damage", StringComparison.OrdinalIgnoreCase )
			|| tex.Contains( "destruct", StringComparison.OrdinalIgnoreCase )
			|| name.Contains( "damage", StringComparison.OrdinalIgnoreCase )
			|| name.Contains( "destruct", StringComparison.OrdinalIgnoreCase );
	}

	int[] FindRoadWheelProxies(
		OdolModel source,
		OdolModel.MeshData lod,
		Dictionary<string, Vector3> memory,
		bool flip180,
		out Vector3[] centers,
		out float[] radii,
		out float[] widths )
	{
		var result = new int[] { -1, -1, -1, -1 };
		var cArr = new Vector3[] { new( 56, 30, 15 ), new( 56, -30, 15 ), new( -56, 30, 15 ), new( -56, -30, 15 ) };
		var rArr = new float[] { 15f, 15f, 15f, 15f };
		var wArr = new float[] { 8.5f, 8.5f, 8.5f, 8.5f };

		var candidates = new List<(int ProxyIndex, Vector3 Center, float Radius, float Width)>();
		var tempCache = new Dictionary<string, OdolModel>( StringComparer.OrdinalIgnoreCase );

		for ( int i = 0; i < lod.Proxies.Length; i++ )
		{
			var proxy = lod.Proxies[i];
			if ( !IsRoadWheelProxy( proxy.Path ) )
				continue;

			if ( (uint)proxy.Bone < (uint)source.BoneNames.Length
				&& source.BoneNames[proxy.Bone].Contains( "spare", StringComparison.OrdinalIgnoreCase ) )
				continue;

			var wheelModel = LoadProxyModel( proxy.Path, tempCache );
			var origin = proxy.Origin + (wheelModel is not null ? proxy.Direction( wheelModel.ModelCenter ) : Vec3.Zero);
			var center = ToCarPoint( origin, flip180 );
			float radius = 15f;
			float width = 8.5f;

			if ( wheelModel is not null )
			{
				int wLod = wheelModel.VisualLods.OrderBy( l => wheelModel.Resolutions[l] ).FirstOrDefault( -1 );
				if ( wLod >= 0 )
				{
					var wMesh = wheelModel.ReadVisualLod( wLod );
					if ( wMesh.Positions.Length > 0 )
					{
						var min = new Vector3( float.MaxValue );
						var max = new Vector3( float.MinValue );
						foreach ( var v in wMesh.Positions )
						{
							var p = ToCarPoint( v, flip180 );
							min = Vector3.Min( min, p );
							max = Vector3.Max( max, p );
						}
						radius = Math.Clamp( (max.z - min.z) * 0.5f, 9f, 34f );
						width = Math.Clamp( max.y - min.y, 4f, 22f );
					}
				}
			}

			candidates.Add( (i, center, radius, width) );
		}

		// Spatial assignment in +X-forward, +Y-left car space guarantees FL/FR are ALWAYS the front wheels
		// and RL/RR are ALWAYS the rear wheels after any 180-degree flip.
		if ( candidates.Count >= 4 )
		{
			// The frontmost and rearmost wheel on each side; a truck's middle axle follows the rear one.
			var left = candidates.Where( c => c.Center.y >= 0 ).OrderByDescending( c => c.Center.x ).ToList();
			var right = candidates.Where( c => c.Center.y < 0 ).OrderByDescending( c => c.Center.x ).ToList();

			void Assign( int corner, (int ProxyIndex, Vector3 Center, float Radius, float Width) c )
			{
				result[corner] = c.ProxyIndex;
				cArr[corner] = c.Center;
				rArr[corner] = c.Radius;
				wArr[corner] = c.Width;
			}

			if ( left.Count >= 1 ) Assign( 0, left[0] );     // FL (+X, +Y)
			if ( right.Count >= 1 ) Assign( 1, right[0] );   // FR (+X, -Y)
			if ( left.Count >= 2 ) Assign( 2, left[^1] );    // RL (-X, +Y)
			if ( right.Count >= 2 ) Assign( 3, right[^1] );  // RR (-X, -Y)
		}

		centers = cArr;
		radii = rArr;
		widths = wArr;
		return result;
	}

	void SetGroundContacts( Vec3[] contacts, bool flip180, Vector3[] centers, float[] radii )
	{
		if ( contacts is not { Length: >= 2 } ) return;
		bool bike = MathF.Abs( centers[0].y - centers[1].y ) < 12f && MathF.Abs( centers[2].y - centers[3].y ) < 12f;
		if ( !bike )
		{
			AlignTyresToGround( contacts, flip180, centers, radii, vehicle.WheelCircumference );
			return;
		}

		// A bike tyre can have a row of contacts up its curved ends.
		// Use the footprint on the ground, where the vehicle weight is actually supported.
		var points = contacts.Select( p => ToCarPoint( p, flip180 ) ).ToArray();
		float bottom = points.Min( p => p.z );
		var footprint = points.Where( p => p.z <= bottom + 1f ).ToArray();
		if ( footprint.Length < 2 ) return;
		var bounds = BBox.FromPoints( footprint );
		for ( int i = 0; i < 4; i++ )
		{
			float x = i < 2 ? bounds.Maxs.x : bounds.Mins.x;
			float y = i % 2 == 0 ? bounds.Maxs.y : bounds.Mins.y;
			centers[i] = new Vector3( x, y, bottom + radii[i] );
		}
	}

	static void AlignTyresToGround( Vec3[] contacts, bool flip180, Vector3[] centers, float[] radii, float circumference )
	{
		if ( contacts is not { Length: >= 4 } || circumference <= 0 )
			return;

		float radius = circumference * RvUtility.Inches / MathF.Tau;
		var patches = contacts.Select( p => ToCarPoint( p, flip180 ) ).ToArray();
		for ( int i = 0; i < centers.Length; i++ )
		{
			var hub = centers[i];
			var patch = patches.MinBy( point => (point - hub).WithZ( 0 ).LengthSquared );
			if ( (patch - hub).WithZ( 0 ).Length > radius )
				continue;
			centers[i] = hub.WithZ( patch.z + radius );
			radii[i] = radius;
		}
	}

	static Dictionary<int, int> FindRoadWheelBones(
		OdolModel source,
		OdolModel.MeshData lod,
		Dictionary<string, Vector3> memory,
		bool flip180,
		out Vector3[] centers,
		out float[] radii,
		out float[] widths )
	{
		var cArr = new Vector3[] { new( 56, 30, 15 ), new( 56, -30, 15 ), new( -56, 30, 15 ), new( -56, -30, 15 ) };
		var rArr = new float[] { 15f, 15f, 15f, 15f };
		var wArr = new float[] { 8.5f, 8.5f, 8.5f, 8.5f };
		var map = new Dictionary<int, int>();

		static string WheelCornerKey( string name )
		{
			string l = name.ToLowerInvariant();
			if ( l.Contains( "spare" ) || l.Contains( "rezerva" ) || l.Contains( "drivewheel" ) || l.Contains( "volant" )
				|| l.Contains( "steering_wheel" ) || l.Contains( "destruct" ) || l.Contains( "damage" ) )
				return null;

			foreach ( var prefix in new[]
			{
				"wheel_1_1", "wheel_1_2", "wheel_1_3", "wheel_1_4",
				"wheel_2_1", "wheel_2_2", "wheel_2_3", "wheel_2_4",
				"wheel_fl", "wheel_fr", "wheel_rl", "wheel_rr",
				"wheel_lf", "wheel_rf", "wheel_lb", "wheel_rb",
				"levy predni", "pravy predni", "levy zadni", "pravy zadni",
				"levy prostredni", "pravy prostredni"
			} )
			{
				if ( l.Contains( prefix ) )
					return prefix;
			}

			return l.Contains( "wheel" ) || l.Contains( "kolo" ) ? l : null;
		}

		static bool IsNonSpinWheelBone( string name )
		{
			string l = name.ToLowerInvariant();
			return l.Contains( "damper" ) || l.Contains( "steering" ) || l.Contains( "tlumic" )
				|| l.Contains( "zatoc" ) || l.Contains( "hub" ) || l.Contains( "caliper" ) || l.Contains( "brake" );
		}

		// Each bone resolves to the first wheel corner key along its parent chain so damper/steering/hide sub-bones stay with the wheel.
		var cornerOf = new string[source.BoneNames.Length];
		var isSpinBone = new bool[source.BoneNames.Length];
		for ( int b = 0; b < cornerOf.Length; b++ )
		{
			string key = null;
			int cur = b;
			for ( int depth = 0; cur >= 0 && depth < cornerOf.Length; depth++ )
			{
				if ( WheelCornerKey( source.BoneNames[cur] ) is { } found )
				{
					key = found;
					break;
				}

				string parent = source.BoneParents[cur];
				cur = string.IsNullOrEmpty( parent ) ? -1 : Array.FindIndex( source.BoneNames, n => n.Equals( parent, StringComparison.OrdinalIgnoreCase ) );
			}

			cornerOf[b] = key;
			isSpinBone[b] = key is not null && !IsNonSpinWheelBone( source.BoneNames[b] );
		}

		var spinBoxes = new Dictionary<string, (Vector3 Min, Vector3 Max, Vector3 Sum, int Count)>( StringComparer.Ordinal );
		var allBoxes = new Dictionary<string, (Vector3 Min, Vector3 Max, Vector3 Sum, int Count)>( StringComparer.Ordinal );
		for ( int v = 0; v < lod.Positions.Length; v++ )
		{
			if ( lod.Skin is null || lod.Weighted is null || !lod.Weighted[v] )
				continue;

			int bone = DominantBone( lod.Skin[v] );
			if ( (uint)bone >= (uint)cornerOf.Length || cornerOf[bone] is not { } key )
				continue;

			var p = ToCarPoint( lod.Positions[v], flip180 );
			allBoxes.TryGetValue( key, out var allBox );
			allBoxes[key] = allBox.Count == 0
				? (p, p, p, 1)
				: (Vector3.Min( allBox.Min, p ), Vector3.Max( allBox.Max, p ), allBox.Sum + p, allBox.Count + 1);

			if ( isSpinBone[bone] )
			{
				spinBoxes.TryGetValue( key, out var spinBox );
				spinBoxes[key] = spinBox.Count == 0
					? (p, p, p, 1)
					: (Vector3.Min( spinBox.Min, p ), Vector3.Max( spinBox.Max, p ), spinBox.Sum + p, spinBox.Count + 1);
			}
		}

		var candidates = new List<(string Key, Vector3 Center, float Radius, float Width)>();
		foreach ( var (key, allBox) in allBoxes )
		{
			var box = spinBoxes.TryGetValue( key, out var sb ) && sb.Count >= 12 ? sb : allBox;
			if ( box.Count < 12 )
				continue;

			var mean = box.Sum / box.Count;
			var center = new Vector3( mean.x, (box.Min.y + box.Max.y) * 0.5f, mean.z );
			float radius = Math.Clamp( MathF.Max( (box.Max.z - box.Min.z) * 0.5f, (box.Max.x - box.Min.x) * 0.5f ), 11f, 34f );
			float width = Math.Clamp( box.Max.y - box.Min.y, 4f, 22f );

			// Prefer authored PhysX wheel axis/bound memory points when present on Arma 2/3 models.
			if ( memory.TryGetValue( $"{key}_axis", out var axisPt ) || memory.TryGetValue( $"{key}_center", out axisPt ) )
			{
				center = axisPt;
				if ( memory.TryGetValue( $"{key}_bound", out var boundPt ) )
				{
					float dz = MathF.Abs( axisPt.z - boundPt.z );
					radius = Math.Clamp( dz > 8f ? dz : axisPt.Distance( boundPt ), 10f, 34f );
				}
			}

			else if ( memory.TryGetValue( $"{key}_bound", out var contact ) )
			{
				center = contact + Vector3.Up * radius;
			}

			candidates.Add( (key, center, radius, width) );
		}

		// Some Arma wheels have contact markers but no individually weighted tyre mesh.
		foreach ( var (name, contact) in memory )
		{
			if ( !name.StartsWith( "wheel_", StringComparison.OrdinalIgnoreCase ) || !name.EndsWith( "_bound", StringComparison.OrdinalIgnoreCase ) )
				continue;

			string key = name[..^6].ToLowerInvariant();
			if ( candidates.Any( c => c.Key == key ) )
				continue;

			float radius = 15f;
			var center = contact + Vector3.Up * radius;
			if ( memory.TryGetValue( $"{key}_axis", out var axis ) || memory.TryGetValue( $"{key}_center", out axis ) )
			{
				center = axis;
				radius = Math.Clamp( axis.Distance( contact ), 9f, 34f );
			}
			candidates.Add( (key, center, radius, 8.5f) );
		}

		if ( candidates.Any( c => c.Key == "pravy predni" ) && candidates.Any( c => c.Key == "pravy zadni" )
			&& !candidates.Any( c => c.Key.StartsWith( "levy " ) ) )
		{
			// Motorbikes have one spinning mesh per axle. Split its contact across the tread
			// for the four-support controller and bind the visible tyre only once.
			for ( int i = 0; i < 4; i++ )
			{
				var wheel = candidates.First( c => c.Key == (i < 2 ? "pravy predni" : "pravy zadni") );
				float half = Math.Clamp( wheel.Width * 0.25f, 1f, 4f );
				cArr[i] = wheel.Center + Vector3.Left * (i % 2 == 0 ? half : -half);
				rArr[i] = wheel.Radius;
				wArr[i] = half * 2f;
				if ( i % 2 != 0 ) continue;
				for ( int b = 0; b < cornerOf.Length; b++ )
					if ( cornerOf[b] == wheel.Key ) map[b] = (isSpinBone[b] ? BoneSpinBase : BoneWheelBase) + i;
			}
		}
		else if ( candidates.Count >= 4 )
		{
			var left = candidates.Where( c => c.Center.y >= 0 ).OrderByDescending( c => c.Center.x ).ToList();
			var right = candidates.Where( c => c.Center.y < 0 ).OrderByDescending( c => c.Center.x ).ToList();

			void Assign( int corner, (string Key, Vector3 Center, float Radius, float Width) c )
			{
				for ( int b = 0; b < cornerOf.Length; b++ )
				{
					if ( cornerOf[b] == c.Key )
						map[b] = (isSpinBone[b] ? BoneSpinBase : BoneWheelBase) + corner;
				}

				cArr[corner] = c.Center;
				rArr[corner] = c.Radius;
				wArr[corner] = c.Width;
			}

			if ( left.Count >= 1 ) Assign( 0, left[0] );
			if ( right.Count >= 1 ) Assign( 1, right[0] );
			if ( left.Count >= 2 ) Assign( 2, left[^1] );
			if ( right.Count >= 2 ) Assign( 3, right[^1] );
		}

		centers = cArr;
		radii = rArr;
		widths = wArr;
		return map;
	}

	/// <summary>
	/// Whether a vertex is weighted to the steering wheel's bone and part of the wheel near its pivot. The rest
	/// of the column stays on the body.
	/// </summary>
	static bool OnSteeringWheel( OdolModel.MeshData lod, int vertex, int bone, Vector3 pivot, bool flip180 ) =>
		bone >= 0 && lod.Skin is not null && lod.Weighted is not null && lod.Weighted[vertex]
		&& DominantBone( lod.Skin[vertex] ) == bone && ToCarPoint( lod.Positions[vertex], flip180 ).Distance( pivot ) <= SteeringWheelReach;

	const float SteeringWheelReach = 16f;

	/// <summary>
	/// The middle of the wheel the driver holds, which can sit down the column from the animation's pivot.
	/// </summary>
	static Vector3? SteeringRimCentre( OdolModel.MeshData lod, int bone, Vector3 pivot, bool flip180 )
	{
		Vector3 sum = Vector3.Zero;
		int count = 0;
		for ( int i = 0; i < lod.Positions.Length; i++ )
		{
			if ( !OnSteeringWheel( lod, i, bone, pivot, flip180 ) )
				continue;
			sum += ToCarPoint( lod.Positions[i], flip180 );
			count++;
		}

		return count == 0 ? null : sum / count;
	}

	static int DominantBone( (uint Bones, uint Weights) skin )
	{
		int bestBone = -1;
		int bestWeight = 0;
		for ( int j = 0; j < 4; j++ )
		{
			int w = (int)((skin.Weights >> (8 * j)) & 0xFF);
			if ( w > bestWeight )
			{
				bestWeight = w;
				bestBone = (int)((skin.Bones >> (8 * j)) & 0xFF);
			}
		}
		return bestBone;
	}

	static Mesh BuildSkinnedMesh(
		OdolModel.MeshData data,
		IEnumerable<OdolModel.Section> sections,
		Material surface,
		bool flip180,
		int driveWheelSourceBone,
		Vector3? steerPivot,
		int driveWheelTargetBone,
		int defaultTargetBone,
		Dictionary<int, int> boneWheelMap,
		Vector3[] wheelCenters,
		float[] wheelRadii,
		out BBox meshBounds )
	{
		var vertices = new List<SkinnedVertex>();
		var indices = new List<int>();
		var remap = new Dictionary<int, int>();

		foreach ( var section in sections )
		{
			for ( int i = section.First; i < section.End; i++ )
			{
				int src = data.Indices[i];
				if ( !remap.TryGetValue( src, out int index ) )
				{
					index = vertices.Count;
					remap.Add( src, index );

					var pos = ToCarPoint( data.Positions[src], flip180 );
					var normal = ToCarDir( data.Normals[src], flip180 );
					normal = normal.LengthSquared > 1e-6f ? normal.Normal : Vector3.Up;
					var tangent = Vector3.Cross( Math.Abs( normal.z ) < 0.9f ? Vector3.Up : Vector3.Left, normal ).Normal;
					var uv = data.UV[src];
					var uv1 = data.UV1[src];

					int bone = defaultTargetBone;
					if ( steerPivot is { } pivot && OnSteeringWheel( data, src, driveWheelSourceBone, pivot, flip180 ) )
						bone = driveWheelTargetBone;
					else if ( boneWheelMap is { Count: > 0 } && data.Skin is not null && data.Weighted is not null && data.Weighted[src]
						&& boneWheelMap.TryGetValue( DominantBone( data.Skin[src] ), out int wheelBone ) )
					{
						int corner = (wheelBone >= BoneSpinBase ? wheelBone - BoneSpinBase : wheelBone - BoneWheelBase);
						if ( wheelCenters is null || wheelRadii is null || (uint)corner >= 4 || pos.Distance( wheelCenters[corner] ) <= wheelRadii[corner] * 1.45f )
							bone = wheelBone;
					}

					vertices.Add( new SkinnedVertex
					{
						Position = pos,
						Normal = normal,
						Tangent = new Vector4( tangent, -1f ),
						Color = Color32.White,
						UV = new Vector2( uv.X, uv.Y ),
						UV1 = new Vector2( uv1.X, uv1.Y ),
						Bones = new Color32( (byte)bone, 0, 0, 0 ),
						Weights = new Color32( 255, 0, 0, 0 )
					} );
				}

				indices.Add( index );
			}
		}

		RvUtility.ReverseTriangles( indices );

		var mesh = new Mesh( surface );
		mesh.CreateVertexBuffer<SkinnedVertex>( vertices.Count, SkinLayout, vertices.ToArray().AsSpan() );
		mesh.CreateIndexBuffer( indices.Count, indices );
		meshBounds = vertices.Count > 0
			? BBox.FromPoints( vertices.Select( v => v.Position ) )
			: BBox.FromPositionAndSize( Vector3.Zero, Vector3.One );
		mesh.Bounds = meshBounds;
		return mesh;
	}

	static void AddChassisCollision( ModelBuilder builder, OdolModel source, BBox visualBounds, float minAxleZ, bool flip180,
		List<BBox> tires = null, List<Vector3> compressed = null )
	{
		float floorZ = minAxleZ + 4f;
		Vector3 ClearTireTravel( Vector3 point )
		{
			for ( int i = 0; i < (tires?.Count ?? 0); i++ )
			{
				var tire = tires[i];
				if ( MathF.Abs( point.x - tire.Center.x ) <= tire.Extents.x + 2 && MathF.Abs( point.y - tire.Center.y ) <= tire.Extents.y + 2 )
					point.z = MathF.Max( point.z, tire.Mins.z + compressed[i].z );
			}
			return point;
		}
		foreach ( float resolution in new[] { LodResolution.PhysXGeometry, LodResolution.Geometry } )
		{
			int geomLod = source.FindLod( resolution );
			if ( geomLod < 0 )
				continue;

			var components = new List<int[]>();
			var geom = source.ReadLod( geomLod, components );
			int added = 0;
			foreach ( var comp in components )
			{
				var pts = comp.Select( i => ToCarPoint( geom.Positions[i], flip180 ) )
					.Select( ClearTireTravel )
					.Select( p => resolution == LodResolution.PhysXGeometry ? p : p.WithZ( MathF.Max( p.z, floorZ ) ) )
					.ToArray();
				if ( pts.Length < 4 )
					continue;

				var hullBounds = BBox.FromPoints( pts );
				if ( hullBounds.Size.x < 2f || hullBounds.Size.y < 2f || hullBounds.Size.z < 2f )
					continue;

				builder.AddCollisionHull( pts );
				added++;
			}

			if ( added > 0 )
				return;
		}

		var mins = new Vector3( visualBounds.Mins.x * 0.92f, visualBounds.Mins.y * 0.88f, MathF.Max( visualBounds.Mins.z, floorZ ) );
		var maxs = new Vector3( visualBounds.Maxs.x * 0.92f, visualBounds.Maxs.y * 0.88f, visualBounds.Maxs.z * 0.92f );
		if ( maxs.z <= mins.z + 8f )
			maxs.z = mins.z + 32f;
		var box = new BBox( mins, maxs );
		builder.AddCollisionBox( box.Extents, box.Center );
	}

	static Dictionary<string, Vector3> ReadMemoryPoints( OdolModel source, bool flip180 )
	{
		var map = new Dictionary<string, Vector3>( StringComparer.OrdinalIgnoreCase );
		foreach ( var (name, pt) in source.ReadMemoryPoints() )
			map.TryAdd( name, ToCarPoint( pt - source.ModelCenter, flip180 ) );
		return map;
	}

	/// <summary>
	/// How far a seated citizen's hip is above its root, the seat position, at <see cref="CrewSitHeight"/>.
	/// Estimated from the engine's chair prefabs, not measured.
	/// </summary>
	internal const float CrewHipHeight = 18f;

	/// <summary>
	/// The chair prefabs' sit offset that <see cref="CrewHipHeight"/> goes with.
	/// </summary>
	internal const float CrewSitHeight = 0.224f;

	/// <summary>
	/// The seated dummy's eyes, from its hip: its head sits a little ahead of and above the proxy origin.
	/// </summary>
	internal static readonly Vector3 CrewEyeFromHip = new( 3.5f, 0, 30.5f );

	static void ExtractSeats( OdolModel.MeshData lod, BBox bounds, bool flip180, Vector3[] wheelCenters, out Transform driver, out List<Transform> passengers )
	{
		// In Sandbox's BaseChair (matching buggy.prefab: sit z=11.8, eye z=51.2), SeatPosition sits near
		// the cabin floor (~54" below roof) so the seated player's head stays cleanly inside the cabin.
		float seatZ = MathF.Max( bounds.Mins.z + 4f, bounds.Maxs.z - 54f );

		driver = new Transform( new Vector3( bounds.Center.x * 0.05f, bounds.Size.y * 0.22f, seatZ ), Rotation.Identity );
		passengers = [];
		bool foundDriver = false;
		bool uazDriver = false;

		foreach ( var proxy in lod.Proxies )
		{
			string file = proxy.Path[(proxy.Path.LastIndexOf( '/' ) + 1)..];
			if ( !IsCrewProxy( proxy.Path ) )
				continue;

			// The crew proxy's origin is the seated dummy's hip on the cushion.
			var pos = ToCarPoint( proxy.Origin, flip180 ) - Vector3.Up * CrewHipHeight;
			var tx = new Transform( pos, Rotation.Identity );

			if ( file.Contains( "driver", StringComparison.OrdinalIgnoreCase ) && !foundDriver )
			{
				driver = tx;
				foundDriver = true;
				uazDriver = proxy.Path.EndsWith( "/uaz/driver", StringComparison.OrdinalIgnoreCase );
			}
			else
			{
				passengers.Add( tx );
			}
		}
		// The UAZ driver animation starts at ground level. The adjacent passenger proxy is on the cushion.
		if ( uazDriver && passengers.Count > 0 )
		{
			float driverX = driver.Position.x;
			var pos = passengers.MinBy( seat => MathF.Abs( seat.Position.x - driverX ) ).Position;
			float centerY = wheelCenters.Average( p => p.y );
			driver = new Transform( pos.WithY( 2f * centerY - pos.y ), Rotation.Identity );
		}
	}

	static bool ValidLamp( Vector3 pt, BBox bounds, bool front ) =>
		bounds.Grow( 10f ).Contains( pt ) && (front ? pt.x > bounds.Center.x : pt.x < bounds.Center.x);

	static void ExtractHeadlights( Dictionary<string, Vector3> memory, BBox bounds, out Vector3 left, out Vector3 right )
	{
		float frontX = bounds.Maxs.x - 4f;
		float sideY = bounds.Size.y * 0.34f;
		float lampZ = bounds.Mins.z + bounds.Size.z * 0.45f;

		Vector3 Pick( Vector3 fallback, params string[] keys )
		{
			foreach ( var k in keys )
			{
				if ( memory.TryGetValue( k, out var pt ) && ValidLamp( pt, bounds, front: true ) )
					return pt;
			}
			return fallback;
		}

		left = Pick( new Vector3( frontX, sideY, lampZ ), "light_l_flare", "light_left", "light_1_1", "l svetlo", "light_l" );
		right = Pick( new Vector3( frontX, -sideY, lampZ ), "light_r_flare", "light_right", "light_2_1", "p svetlo", "light_r" );
	}

	static void ExtractTaillights( Dictionary<string, Vector3> memory, BBox bounds, out Vector3 left, out Vector3 right )
	{
		float backX = bounds.Mins.x - 1f;
		float sideY = bounds.Size.y * 0.36f;
		float lampZ = bounds.Mins.z + bounds.Size.z * 0.44f;

		Vector3 Pick( Vector3 fallback, params string[] keys )
		{
			foreach ( var k in keys )
			{
				if ( memory.TryGetValue( k, out var pt ) && ValidLamp( pt, bounds, front: false ) )
					return pt;
			}
			return fallback;
		}

		left = Pick( new Vector3( backX, sideY, lampZ ), "l_rearlight_pos", "light_back_l", "light_brake_l", "light_1_2", "brzdove svetlo" );
		right = Pick( new Vector3( backX, -sideY, lampZ ), "r_rearlight_pos", "light_back_r", "light_brake_r", "light_2_2" );
	}

	static bool IsCrewProxy( string path )
	{
		string file = path[(path.LastIndexOf( '/' ) + 1)..];
		// DayZ door names contain driver, codriver and cargo too. Its seat proxies have an explicit crew prefix.
		if ( path.StartsWith( "dz/", StringComparison.OrdinalIgnoreCase ) )
			return file.StartsWith( "crew_", StringComparison.OrdinalIgnoreCase );

		return file.StartsWith( "crew_", StringComparison.OrdinalIgnoreCase )
			|| file.Contains( "driver", StringComparison.OrdinalIgnoreCase )
			|| file.Contains( "cargo", StringComparison.OrdinalIgnoreCase )
			|| file.Contains( "commander", StringComparison.OrdinalIgnoreCase )
			|| file.Contains( "gunner", StringComparison.OrdinalIgnoreCase );
	}

	static bool IsRoadWheelProxy( string path )
	{
		// Only the file name: every car part lives under dz/vehicles/wheeled/.
		string file = path[(path.LastIndexOf( '/' ) + 1)..].ToLowerInvariant();
		return file.Contains( "wheel" )
			&& !file.Contains( "destroyed" )
			&& !file.Contains( "damage" )
			&& !file.Contains( "ruined" )
			&& !file.Contains( "spare" );
	}

	static bool IsVehiclePartProxy( string path )
	{
		string lower = path.ToLowerInvariant();
		if ( lower.Contains( "destroyed" ) || lower.Contains( "aban" ) || lower.Contains( "wreck" ) || lower.Contains( "damage" ) )
			return false;
		// Skip duplicate interior glass overlays so car windows stay clear.
		if ( lower.Contains( "interior_glass" ) )
			return false;
		// Skip internal engine/radiator and penetration roof proxies: on Offroad_02 (Humvee) and Truck_01/02
		// they are authored in local space extending below Y=0 (-0.65m) and clip straight out under the bumper.
		if ( lower.Contains( "_engine" ) || lower.EndsWith( "engine" ) || lower.EndsWith( "_roof" ) )
			return false;

		return lower.StartsWith( "dz/vehicles/", StringComparison.OrdinalIgnoreCase );
	}
}
