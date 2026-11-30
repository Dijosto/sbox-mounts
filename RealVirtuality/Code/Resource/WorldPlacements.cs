using System.Threading;

namespace RealVirtuality;

/// <summary>
/// The objects a WRP places, sorted into the cells the streamer loads them by, with what each
/// placed model needs: whether it is drawn, solid, a road piece, or something that can break.
/// </summary>
internal sealed class WorldPlacements
{
	internal const int CellMetres = 128;

	/// <summary>
	/// Props repeated this often in a region are drawn as instances.
	/// </summary>
	const int RepeatThreshold = 3;

	/// <summary>
	/// A road piece is flat. Anything thicker with a road map type is an ordinary model.
	/// </summary>
	const float MaxRoadThickness = 0.25f;

	/// <summary>
	/// The widest a tree's trunk capsule gets, in metres.
	/// </summary>
	const float MaxTrunkRadius = 0.6f;

	/// <summary>
	/// Where small props share the road map type, only painted markings are this thin.
	/// </summary>
	const float MaxMarkingThickness = 0.01f;

	/// <summary>
	/// The static collision of a model: its meshes, and the surface to use where a face has none.
	/// </summary>
	internal sealed record PhysicsShape( OdolModel.MeshData[] Solids, string Surface );

	/// <summary>
	/// A model's collision, read the first time a cell needs it. A read that throws is tried again
	/// the next time, so a passing I/O error doesn't leave the model without collision for good.
	/// </summary>
	internal sealed class PhysicsSource( Func<PhysicsShape> read )
	{
		readonly object sync = new();
		PhysicsShape value;

		public PhysicsShape Value
		{
			get
			{
				lock ( sync )
					return value ??= read();
			}
		}
	}

	/// <summary>
	/// What the streamer needs to know about one placed model.
	/// </summary>
	internal sealed record Shape( bool Visible, OdolModel.MeshData Road, bool Vegetation, PhysicsSource Physics,
		bool BuildingShell = false, Vector3[] Contacts = null, bool Knockable = false, Trunk? Trunk = null,
		System.Numerics.Vector3[] Floor = null, LadderVolume[] Ladders = null, LampEmitter[] Lamps = null );

	internal readonly record struct LadderVolume( Vector3 LocalCenter, Vector3 LocalForward, float Height );
	internal readonly record struct WorldLadder( Vector3 Center, Rotation Rotation, float Height );
	internal readonly record struct LampEmitter( Vector3 LocalPosition, Color Color, float Radius );
	internal readonly record struct WorldLamp( Vector3 Position, Color Color, float Radius );

	/// <summary>
	/// A tree's collision, reduced to one capsule. A forest cell holds hundreds of trees, and their
	/// collision meshes together would be twenty times everything else in it.
	/// </summary>
	internal readonly record struct Trunk( Vector3 Base, Vector3 Top, float Radius );

	internal readonly record struct Solid( Transform Transform, OdolModel.MeshData[] Meshes, string Surface );

	internal sealed class Cell
	{
		public List<int> Objects { get; } = [];
		public (int Model, int[] Members)[] VisualGroups { get; set; } = [];
		public bool MayHaveCollision { get; set; }
	}

	public RvWorld Field { get; }

	/// <summary>
	/// By model index. Null where the model's file is missing.
	/// </summary>
	public Shape[] Shapes { get; }

	/// <summary>
	/// Objects that are projected onto the terrain instead of drawn.
	/// </summary>
	public List<int> RoadObjects { get; } = [];

	/// <summary>
	/// Objects that get their own game object, for a detailed building shell or a knockable lamp post.
	/// </summary>
	public List<int> StreamedProps { get; } = [];

	public Dictionary<(int East, int North), Cell> Cells { get; } = [];
	public Dictionary<(int East, int North), List<WorldLadder>> LadderCells { get; } = [];
	public Dictionary<(int East, int North), List<WorldLamp>> LampCells { get; } = [];

	/// <summary>
	/// The WRP's south-west corner relative to the scene origin, which is the centre of the map.
	/// </summary>
	public Vector3 Origin { get; }

	readonly HashSet<(int East, int North, int Model)> repeatedProps = [];
	readonly double centreMetres;

	public WorldPlacements( RvWorld world, RvGameMount mount )
	{
		Field = world;
		centreMetres = (world.Resolution - 1) * 0.5 * world.CellMetres;

		float offset = (float)(centreMetres * RvUtility.Inches);
		Origin = new Vector3( offset, -offset, 0 );
		Shapes = world.Models.Select( path => ReadShape( mount, path ) ).ToArray();

		var counts = new Dictionary<(int, int, int), byte>();
		for ( int i = 0; i < world.Objects.Length; i++ )
		{
			var placed = world.Objects[i];
			var shape = Shapes[placed.Model];
			if ( shape?.Road is not null )
				RoadObjects.Add( i );

			if ( shape is null || (!shape.Visible && shape.Physics is null) || placed.Up.LengthSquared() <= 0 )
				continue;

			var key = ((int)MathF.Floor( placed.Position.X / CellMetres ), (int)MathF.Floor( placed.Position.Z / CellMetres ));
			if ( !Cells.TryGetValue( key, out var cell ) )
				Cells[key] = cell = new();

			if ( shape.Ladders is { Length: > 0 } ladders )
			{
				var tx = TransformOf( placed );
				if ( !LadderCells.TryGetValue( key, out var cellLadders ) )
					LadderCells[key] = cellLadders = [];

				foreach ( var ladder in ladders )
				{
					var worldForward = (tx.Rotation * ladder.LocalForward).WithZ( 0 );
					var rot = Rotation.LookAt( worldForward.LengthSquared > 0.001f ? worldForward.Normal : Vector3.Forward, Vector3.Up );
					cellLadders.Add( new( tx.PointToWorld( ladder.LocalCenter ), rot, ladder.Height * tx.UniformScale ) );
				}
			}

			if ( shape.Lamps is { Length: > 0 } lamps )
			{
				var tx = TransformOf( placed );
				if ( !LampCells.TryGetValue( key, out var cellLamps ) )
					LampCells[key] = cellLamps = [];

				foreach ( var lamp in lamps )
					cellLamps.Add( new( tx.PointToWorld( lamp.LocalPosition ), lamp.Color, lamp.Radius * tx.UniformScale ) );
			}

			if ( shape.BuildingShell || shape.Knockable )
			{
				// The cell streams a separate prop for its visual and collision model.
				if ( shape.Visible )
					StreamedProps.Add( i );

				continue;
			}

			cell.Objects.Add( i );
			cell.MayHaveCollision |= shape.Physics is not null || shape.Trunk is not null;

			if ( shape.Visible && !shape.Vegetation )
				CountRepeat( counts, (key.Item1 >> 2, key.Item2 >> 2, placed.Model) );
		}
		// Streaming and prefetch share these immutable model groups on every visit.
		foreach ( var cell in Cells.Values )
			cell.VisualGroups = cell.Objects.Where( i => Shapes[world.Objects[i].Model].Visible )
				.GroupBy( i => world.Objects[i].Model ).Select( group => (group.Key, group.ToArray()) ).ToArray();

	}

	void CountRepeat( Dictionary<(int, int, int), byte> counts, (int, int, int) group )
	{
		counts.TryGetValue( group, out byte count );
		if ( count >= RepeatThreshold )
			return;

		counts[group] = ++count;
		if ( count == RepeatThreshold )
			repeatedProps.Add( group );
	}

	/// <summary>
	/// Whether a model is placed several times in the 4x4 block of cells around this one.
	/// </summary>
	public bool RepeatsInRegion( Vector2Int cell, int model ) => repeatedProps.Contains( (cell.x >> 2, cell.y >> 2, model) );

	/// <summary>
	/// The static collision of every object in a cell.
	/// </summary>
	public IEnumerable<Solid> Solids( int east, int north, CancellationToken cancellation )
	{
		if ( !Cells.TryGetValue( (east, north), out var cell ) || !cell.MayHaveCollision )
			yield break;

		foreach ( int i in cell.Objects )
		{
			cancellation.ThrowIfCancellationRequested();

			var placed = Field.Objects[i];
			if ( Shapes[placed.Model].Physics?.Value is { Solids.Length: > 0 } physics )
				yield return new( TransformOf( placed ), physics.Solids, physics.Surface );
		}
	}

	/// <summary>
	/// The trunk of every tree in a cell, in the scene.
	/// </summary>
	public IEnumerable<Trunk> Trunks( int east, int north )
	{
		if ( !Cells.TryGetValue( (east, north), out var cell ) || !cell.MayHaveCollision )
			yield break;

		foreach ( int i in cell.Objects )
		{
			var placed = Field.Objects[i];
			if ( Shapes[placed.Model].Trunk is not { } trunk )
				continue;

			var transform = TransformOf( placed );
			yield return new( transform.PointToWorld( trunk.Base ), transform.PointToWorld( trunk.Top ), trunk.Radius * transform.UniformScale );
		}
	}

	/// <summary>
	/// Fits a capsule to a tree's collision level. A standing trunk runs up and a fallen one lies along
	/// its longest side; either way its thickness is taken from the first quarter of its length.
	/// </summary>
	static Trunk? ReadTrunk( OdolModel.MeshData mesh )
	{
		if ( mesh.Positions.Length < 3 )
			return null;

		var min = mesh.Positions.Aggregate( System.Numerics.Vector3.Min );
		var max = mesh.Positions.Aggregate( System.Numerics.Vector3.Max );
		var size = max - min;

		var along = size.Y >= MathF.Max( size.X, size.Z ) ? System.Numerics.Vector3.UnitY
			: size.X >= size.Z ? System.Numerics.Vector3.UnitX : System.Numerics.Vector3.UnitZ;
		float low = System.Numerics.Vector3.Dot( min, along ), length = System.Numerics.Vector3.Dot( size, along );
		if ( length <= 0 )
			return null;

		var foot = mesh.Positions.Where( v => System.Numerics.Vector3.Dot( v, along ) <= low + length * 0.25f ).ToArray();
		var centre = foot.Aggregate( System.Numerics.Vector3.Zero, ( sum, v ) => sum + v ) / foot.Length;
		centre -= along * System.Numerics.Vector3.Dot( centre, along );

		// The level often widens into the lowest branches or the roots. The typical vertex is on the trunk itself.
		var spread = foot.Select( v => (v - along * System.Numerics.Vector3.Dot( v, along ) - centre).Length() ).Order().ToArray();
		float radius = Math.Clamp( spread[spread.Length / 2], 0.1f, Math.Min( MaxTrunkRadius, length / 2 ) );

		var start = centre + along * (low + radius);
		return new( RvUtility.EnginePoint( start ), RvUtility.EnginePoint( start + along * (length - 2 * radius) ), radius * RvUtility.Inches );
	}

	/// <summary>
	/// An object's transform in the scene, which is centred on the map.
	/// </summary>
	public Transform TransformOf( WorldObject placed )
	{
		// Centre the horizontal axes before scaling. Round once, at the engine Transform boundary.
		var p = placed.Position;
		var position = new Vector3(
			(float)((p.Z - centreMetres) * RvUtility.Inches),
			(float)((centreMetres - p.X) * RvUtility.Inches),
			p.Y * RvUtility.Inches );

		var transform = new Transform( position,
			Rotation.LookAt( RvUtility.EngineDirection( placed.Forward ), RvUtility.EngineDirection( placed.Up ) ), placed.Up.Length() );

		return Shapes[placed.Model].Contacts is { } contacts ? FollowSlope( transform, contacts ) : transform;
	}

	/// <summary>
	/// Walls and fences with two land contact points lean along the terrain between them
	/// rather than standing level on their placement transform.
	/// </summary>
	Transform FollowSlope( Transform transform, Vector3[] contacts )
	{
		var a = transform.PointToWorld( contacts[0] );
		var b = transform.PointToWorld( contacts[1] );
		var span = b - a;
		if ( span.WithZ( 0 ).Length < 1 )
			return transform;

		var target = span.WithZ( HeightAt( b ) - HeightAt( a ) );
		transform.Rotation = Rotation.LookAt( target, Vector3.Up ) * Rotation.LookAt( span, Vector3.Up ).Inverse * transform.Rotation;

		a = transform.PointToWorld( contacts[0] );
		b = transform.PointToWorld( contacts[1] );
		transform.Position += Vector3.Up * ((HeightAt( a ) - a.z + HeightAt( b ) - b.z) * 0.5f);
		return transform;
	}

	float HeightAt( Vector3 point )
	{
		var rv = (point + Origin) / (RvUtility.Inches * Field.CellMetres);
		int n = Field.Resolution;
		float east = Math.Clamp( -rv.y, 0, n - 1 ), north = Math.Clamp( rv.x, 0, n - 1 );
		int x = Math.Min( (int)east, n - 2 ), y = Math.Min( (int)north, n - 2 );
		int row = y * n + x;
		float u = east - x, v = north - y;

		// Storage X runs north, storage Y runs west; the native collider splits each quad across b-d.
		var heights = Field.Heights;
		return RvUtility.TriangleHeight( heights[row + 1], heights[row + n + 1], heights[row + n], heights[row], v, 1 - u ) * RvUtility.Inches;
	}

	static Shape ReadShape( RvGameMount mount, string path )
	{
		var asset = mount.Find( path );
		if ( asset is null )
			return null;

		var model = new OdolModel( asset.OpenRead );
		int visual = Array.FindIndex( model.Resolutions, LodResolution.IsVisual );

		if ( visual >= 0 && model.IsRoad )
		{
			var road = model.ReadLod( visual );
			bool sharedType = model.MapType == 22 && mount.Profile.SmallPropsUseRoadType;
			float maxThickness = sharedType ? MaxMarkingThickness : MaxRoadThickness;
			// A pond is as flat as a road and shares its map type, but it is water, not paint on the ground.
			bool water = mount.Profile.FlowMapSuffix is not null && road.Sections.Any( section => section.Multi?.Kind == OdolModel.MaterialKind.Water );
			if ( !water && (road.Positions.Length == 0 || road.Positions.Max( v => v.Y ) - road.Positions.Min( v => v.Y ) < maxThickness) )
				return new( false, road, false, null );
		}

		bool vegetation = model.IsVegetation;
		var physics = !vegetation && model.Resolutions.Any( LodResolution.IsCollision )
			? new PhysicsSource( () => ReadPhysics( mount, asset ) )
			: null;

		// The slope property sits on the collision levels, which a flat piece like a kerb can leave empty.
		Vector3[] contacts = null;
		int contactLod = model.FindLod( LodResolution.LandContact );
		if ( physics is not null && contactLod >= 0 )
		{
			var points = model.ReadLod( contactLod ).Positions.Select( RvUtility.EnginePoint ).Distinct().Take( 3 ).ToArray();
			if ( points.Length == 2 && FollowsSlope( model ) )
				contacts = points;
		}

		bool buildingShell = visual >= 0 && mount.Definitions.HasBuildingShell( path );

		// Lamp posts are tagged the way trees are: they fall over when hit.
		int geometry = model.FindLod( LodResolution.Geometry );
		bool knockable = geometry >= 0 && path.Contains( "/lamps/", StringComparison.OrdinalIgnoreCase ) && model.ReadLod( geometry ).TreeDamage;

		Trunk? trunk = vegetation && !model.IsBush && RvWorldStreaming.TreeCollision && geometry >= 0 ? ReadTrunk( model.ReadLod( geometry ) ) : null;

		bool scatter = mount.Profile.ScatterModels.Contains( path.ToLowerInvariant() );
		int roadway = vegetation ? -1 : model.FindLod( LodResolution.Roadway );
		var floor = roadway >= 0 ? Triangles( model.ReadLod( roadway ) ) : null;
		var ladders = vegetation ? null : ReadLadders( model );
		var lamps = vegetation ? null : ReadLamps( mount, model, path, visual );
		return new( visual >= 0, null, vegetation, scatter || knockable ? null : physics, buildingShell, contacts, knockable, trunk, floor, ladders, lamps );
	}

	static LadderVolume[] ReadLadders( OdolModel model )
	{
		int memory = model.FindLod( LodResolution.Memory );
		if ( memory < 0 )
			return null;

		var points = new Dictionary<string, int>( StringComparer.OrdinalIgnoreCase );
		var positions = model.ReadLod( memory, pointSelections: points ).Positions;
		if ( positions.Length == 0 || points.Count < 2 )
			return null;

		List<LadderVolume> result = null;
		foreach ( var (name, startIdx) in points )
		{
			if ( (uint)startIdx >= (uint)positions.Length )
				continue;

			string endName = null;
			if ( name.EndsWith( "start", StringComparison.OrdinalIgnoreCase ) )
				endName = string.Concat( name.AsSpan( 0, name.Length - 5 ), "end" );
			else if ( name.StartsWith( "start", StringComparison.OrdinalIgnoreCase ) && name.Length > 5 && int.TryParse( name.AsSpan( 5 ), out _ ) )
				endName = string.Concat( "end", name.AsSpan( 5 ) );
			else
				continue;

			if ( !points.TryGetValue( endName, out int endIdx ) || (uint)endIdx >= (uint)positions.Length )
				continue;

			var a = RvUtility.EnginePoint( positions[startIdx] );
			var b = RvUtility.EnginePoint( positions[endIdx] );
			var bottom = a.z <= b.z ? a : b;
			var top = a.z <= b.z ? b : a;
			float height = top.z - bottom.z;
			if ( height < 40f || (top - bottom).WithZ( 0 ).Length > 60f )
				continue;

			var center = (bottom + top) * 0.5f;
			var toOrigin = (-center).WithZ( 0 );
			var forward = toOrigin.LengthSquared > 1f ? toOrigin.Normal : Vector3.Forward;
			(result ??= []).Add( new( center, forward, height ) );
		}

		return result?.ToArray();
	}

	static LampEmitter[] ReadLamps( RvGameMount mount, OdolModel model, string path, int visual )
	{
		bool isRunway = mount.Profile.RunwayLightFolder is { } runway && path.StartsWith( runway, StringComparison.OrdinalIgnoreCase );
		bool isStreetLamp = (mount.Profile.StreetLampFolder is { } lampDir && path.StartsWith( lampDir, StringComparison.OrdinalIgnoreCase ))
			|| path.Contains( "/lamps/", StringComparison.OrdinalIgnoreCase )
			|| path.Contains( "/lampposts/", StringComparison.OrdinalIgnoreCase )
			|| path.Contains( "lampa", StringComparison.OrdinalIgnoreCase );

		if ( !isStreetLamp && !isRunway )
			return null;

		Color color;
		float radius;
		if ( isRunway )
		{
			color = path.Contains( "red", StringComparison.OrdinalIgnoreCase ) ? new Color( 1.0f, 0.22f, 0.15f )
				: path.Contains( "green", StringComparison.OrdinalIgnoreCase ) ? new Color( 0.25f, 1.0f, 0.35f )
				: path.Contains( "blue", StringComparison.OrdinalIgnoreCase ) ? new Color( 0.25f, 0.50f, 1.0f )
				: new Color( 1.0f, 0.88f, 0.65f );
			radius = 14f * RvUtility.Inches;
		}
		else
		{
			bool cool = path.Contains( "halogen", StringComparison.OrdinalIgnoreCase )
				|| path.Contains( "solar", StringComparison.OrdinalIgnoreCase )
				|| path.Contains( "airport", StringComparison.OrdinalIgnoreCase );
			color = cool ? new Color( 0.95f, 0.90f, 0.78f ) : new Color( 1.0f, 0.76f, 0.45f );
			radius = 26f * RvUtility.Inches;
		}

		var emitters = new List<LampEmitter>();
		int memory = model.FindLod( LodResolution.Memory );
		if ( memory >= 0 )
		{
			var points = new Dictionary<string, int>( StringComparer.OrdinalIgnoreCase );
			var positions = model.ReadLod( memory, pointSelections: points ).Positions;
			foreach ( var (name, idx) in points )
			{
				if ( (uint)idx >= (uint)positions.Length )
					continue;
				if ( !name.Contains( "light", StringComparison.OrdinalIgnoreCase ) && !name.Contains( "svetlo", StringComparison.OrdinalIgnoreCase ) )
					continue;
				if ( name.Contains( "dir", StringComparison.OrdinalIgnoreCase ) || name.Contains( "end", StringComparison.OrdinalIgnoreCase ) || name.Contains( "hit", StringComparison.OrdinalIgnoreCase ) )
					continue;

				emitters.Add( new( RvUtility.EnginePoint( positions[idx] ), color, radius ) );
			}
		}

		if ( emitters.Count == 0 && visual >= 0 )
		{
			var positions = model.ReadLod( visual ).Positions;
			if ( positions.Length > 0 )
			{
				float sumX = 0, sumZ = 0, maxY = float.MinValue;
				foreach ( var p in positions )
				{
					sumX += p.X;
					sumZ += p.Z;
					if ( p.Y > maxY )
						maxY = p.Y;
				}
				var top = new System.Numerics.Vector3( sumX / positions.Length, maxY - 0.25f, sumZ / positions.Length );
				emitters.Add( new( RvUtility.EnginePoint( top ), color, radius ) );
			}
		}

		return emitters.Count > 0 ? emitters.ToArray() : null;
	}

	/// <summary>
	/// A mesh's triangles as three positions each, or null when it has none.
	/// </summary>
	static System.Numerics.Vector3[] Triangles( OdolModel.MeshData mesh )
	{
		int count = mesh.Indices.Length - mesh.Indices.Length % 3;
		if ( count == 0 )
			return null;

		var corners = new System.Numerics.Vector3[count];
		for ( int i = 0; i < count; i++ )
			corners[i] = mesh.Positions[mesh.Indices[i]];
		return corners;
	}

	static bool FollowsSlope( OdolModel model ) =>
		Enumerable.Range( 0, model.Resolutions.Length )
			.Any( i => LodResolution.IsCollision( model.Resolutions[i] ) && model.ReadLod( i ).SlopeLandContact );

	static PhysicsShape ReadPhysics( RvGameMount mount, ArchiveAsset asset )
	{
		var attachments = new AttachedModelParts( mount );
		var model = new OdolModel( asset.OpenRead );

		var meshes = Enumerable.Range( 0, model.Resolutions.Length )
			.Where( i => LodResolution.IsCollision( model.Resolutions[i] ) )
			.SelectMany( i =>
			{
				var mesh = model.ReadLod( i ).WithOpenedDoors( model.Doors );
				return attachments.Parts( mesh, model.Resolutions[i] ).Prepend( mesh );
			} )
			.Where( mesh => mesh.Indices.Length != 0 )
			.ToArray();

		int fire = model.FindLod( LodResolution.FireGeometry );
		var surface = meshes.Length > 0 && fire >= 0 ? mount.DominantImpactSurface( model.ReadLod( fire ).WithOpenedDoors( model.Doors ) ) : null;
		return new( meshes, surface );
	}
}
