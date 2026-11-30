namespace RealVirtuality;

/// <summary>
/// Deterministic ground cover generated in small tiles around the viewer. Render only.
/// </summary>
public sealed class RvGroundCover : Component
{
	public sealed class Plant
	{
		public string ModelPath { get; set; }
		public Vector3 ModelCenter { get; set; }
		public float Cumulative { get; set; }
		public float AffectedByWind { get; set; }
		public float Min { get; set; }
		public float Max { get; set; }
	}
	public sealed class Rule { public Plant[] Plants { get; set; } = []; }
	[Property] public Rule[] Rules { get; set; }
	[Property] public byte[] Surfaces { get; set; }
	[Property] public float GroundHue { get; set; }
	[Property] public float GroundTintStrength { get; set; } = 1;
	[Property] public float GridMetres { get; set; }
	[Property] public float DistanceMetres { get; set; }
	[Property] public Vector2[] RoadTriangles { get; set; } = [];
	/// <summary>
	/// Roadway floors of placed objects, in east/north metres, with each vertex's height above the terrain.
	/// </summary>
	[Property] public Vector3[] FloorTriangles { get; set; } = [];
	RoadFootprint roads;
	const int Side = 16;
	readonly Dictionary<(int X, int Y), Plant[]> visible = [];
	readonly Dictionary<(int X, int Y, Plant Plant), PlacementBatch> batches = [];
	readonly Queue<(int X, int Y)> pending = [];
	readonly Queue<(int X, int Y)> outgoing = [];
	bool retireNext;
	readonly Dictionary<string, Model> models = [];
	readonly Dictionary<Plant, VegetationLods> lods = [];
	(int X, int Y)? last;
	TerrainStorage terrain;
	readonly Dictionary<Plant, Func<RenderAttributes>> plantAttributes = [];

	protected override void OnStart()
	{
		if ( Application.IsDedicatedServer )
			return;
		var ground = GetComponent<Terrain>();
		terrain = ground?.Storage;
		var material = ground?.MaterialOverride;
		var satellite = material?.GetTexture( "g_tSatellite" );
		var cells = material?.GetTexture( "g_tCells" );
		var palette = material?.GetTexture( "g_tPalette" );
		var projection = material?.GetTexture( "g_tProjection" );
		var grid = material?.GetVector4( "g_vWorldGrid" ) ?? default;
		var origin = WorldPosition;
		plantAttributes.Clear();
		foreach ( var plant in (Rules ?? []).SelectMany( rule => rule.Plants ) )
		{
			var wind = new Vector2( plant.AffectedByWind, plant.ModelCenter.z );
			plantAttributes[plant] = () =>
			{
				var attributes = new RenderAttributes();
				attributes.Set( "RvGrassWind", wind );
				attributes.Set( "RvGrassGroundHue", GroundHue );
				attributes.Set( "RvGrassGroundTintStrength", GroundTintStrength );
				if ( satellite is not null )
				{
					attributes.Set( "RvGrassSatellite", satellite );
					attributes.Set( "RvGrassCells", cells );
					attributes.Set( "RvGrassPalette", palette );
					attributes.Set( "RvGrassProjection", projection );
					attributes.Set( "RvGrassGrid", grid );
					attributes.Set( "RvGrassOrigin", origin );
				}
				return attributes;
			};
		}
		roads = new RoadFootprint( RoadTriangles, FloorTriangles );
	}

	/// <summary>
	/// Tiles to fill around the current one, nearest first. Kept between refreshes.
	/// </summary>
	readonly List<(int X, int Y)> nearby = [];
	readonly Dictionary<(Model Model, Plant Plant), List<Transform>> buildGroups = [];
	readonly Stack<List<Transform>> listPool = [];
	readonly HashSet<PlacementBatch> dirtyBatches = [];

	protected override void OnUpdate()
	{
		if ( terrain is null || Scene.Camera is not { } camera || Surfaces is null || Rules is null || GridMetres <= 0 )
			return;
		float cell = GridMetres * RvUtility.Inches;
		float tile = Side * cell;
		var local = camera.WorldPosition - WorldPosition;
		var center = ((int)MathF.Floor( local.x / tile ), (int)MathF.Floor( local.y / tile ));
		if ( last == center && pending.Count == 0 && outgoing.Count == 0 )
			return;
		var start = System.Diagnostics.Stopwatch.GetTimestamp();
		if ( last != center )
		{
			last = center;
			float reach = DistanceMetres / (Side * GridMetres);
			int radius = (int)Math.Clamp( MathF.Ceiling( reach ), 1, 12 );
			// Minimum gap between the patch and any eye position in the current tile.
			int GapSquared( (int X, int Y) key )
			{
				int dx = Math.Max( 0, Math.Abs( key.X - center.Item1 ) - 1 );
				int dy = Math.Max( 0, Math.Abs( key.Y - center.Item2 ) - 1 );
				return dx * dx + dy * dy;
			}
			outgoing.Clear();
			foreach ( var key in visible.Keys )
			{
				if ( Math.Abs( key.X - center.Item1 ) > radius || Math.Abs( key.Y - center.Item2 ) > radius || GapSquared( key ) > reach * reach )
					outgoing.Enqueue( key );
			}
			nearby.Clear();
			for ( int y = center.Item2 - radius; y <= center.Item2 + radius; y++ )
				for ( int x = center.Item1 - radius; x <= center.Item1 + radius; x++ )
					if ( !visible.ContainsKey( (x, y) ) && GapSquared( (x, y) ) <= reach * reach )
						nearby.Add( (x, y) );
			int DistanceSquared( (int X, int Y) key ) => (key.X - center.Item1) * (key.X - center.Item1) + (key.Y - center.Item2) * (key.Y - center.Item2);
			nearby.Sort( ( a, b ) => DistanceSquared( a ).CompareTo( DistanceSquared( b ) ) );
			pending.Clear();
			foreach ( var key in nearby )
				pending.Enqueue( key );
		}
		// Both queues are replanned from the resident tiles if the player turns back.
		// Alternate whole tiles so a teleport can start showing destination cover immediately.
		while ( pending.Count > 0 || outgoing.Count > 0 )
		{
			if ( outgoing.Count > 0 && (retireNext || pending.Count == 0) )
			{
				var key = outgoing.Dequeue();
				foreach ( var plant in visible[key] )
				{
					var id = (key.X >> 2, key.Y >> 2, plant);
					var batch = batches[id];
					if ( batch.RemoveCell( new Vector2Int( key.X, key.Y ), deferPublish: true ) )
					{
						dirtyBatches.Add( batch );
						continue;
					}
					dirtyBatches.Remove( batch );
					batch.Release();
					batches.Remove( id );
				}
				visible.Remove( key );
				retireNext = false;
			}
			else
			{
				var key = pending.Dequeue();
				visible.Add( key, Build( key.X, key.Y, cell ) );
				retireNext = true;
			}
			if ( System.Diagnostics.Stopwatch.GetElapsedTime( start ).TotalMilliseconds >= 1 )
				break;
		}

		if ( dirtyBatches.Count > 0 )
		{
			foreach ( var batch in dirtyBatches )
				batch.Publish();
			dirtyBatches.Clear();
		}
	}

	Plant[] Build( int x, int y, float spacing )
	{
		buildGroups.Clear();
		int n = terrain.Resolution;
		float pitch = terrain.TerrainSize / n;
		float zScale = terrain.TerrainHeight / ushort.MaxValue;
		uint rng = unchecked((uint)(x * 73856093 ^ y * 19349663)) | 1;
		float RandomUnit()
		{
			rng ^= rng << 13;
			rng ^= rng >> 17;
			rng ^= rng << 5;
			return (rng >> 8) * (1f / 16777216);
		}
		for ( int j = 0; j < Side; j++ )
			for ( int i = 0; i < Side; i++ )
			{
				float px = (Side * x + i + RandomUnit()) * spacing, py = (Side * y + j + RandomUnit()) * spacing;
				float sx = px / pitch - 0.5f, sy = py / pitch - 0.5f;
				if ( sx < 0 || sy < 0 || sx >= n - 1 || sy >= n - 1 )
					continue;
				int north = (int)sx, east = (int)(n - 1 - sy);
				var rule = Surfaces[north * n + east];
				if ( rule == 0 || rule >= Rules.Length )
					continue;
				// Match the terrain shader's east/north metre coordinates at the planting point.
				float metresPerSample = pitch / RvUtility.Inches;
				if ( roads.Contains( (n - 1 - sy) * metresPerSample, sx * metresPerSample ) )
					continue;
				float roll = RandomUnit();
				Plant choice = null;
				foreach ( var plant in Rules[rule].Plants )
					if ( roll < plant.Cumulative )
					{
						choice = plant;
						break;
					}
				if ( choice is null )
					continue;
				if ( !models.TryGetValue( choice.ModelPath, out var model ) )
					models[choice.ModelPath] = model = Model.Load( choice.ModelPath );
				if ( !model.IsValid() || model.IsError )
					continue;
				int row = (int)sy * n + north;
				var h = terrain.HeightMap;
				float a = h[row], b = h[row + 1], c = h[row + n + 1], d = h[row + n];
				float u = sx - north, v = sy - (int)sy;
				float z = RvUtility.TriangleHeight( a, b, c, d, u, v );
				bool lower = u + v <= 1;
				float dzdx = (lower ? b - a : c - d) * zScale / pitch;
				float dzdy = (lower ? d - a : c - b) * zScale / pitch;
				var normal = new Vector3( -dzdx, -dzdy, 1 ).Normal;
				var rotation = Rotation.FromToRotation( Vector3.Up, normal ) * Rotation.FromYaw( RandomUnit() * 360 );
				float scale = choice.Min + RandomUnit() * (choice.Max - choice.Min);
				// Restore the authored planting origin, including any below-ground card geometry.
				var position = WorldPosition + new Vector3( px, py, z * zScale ) + rotation * (choice.ModelCenter * scale);
				var transform = new Transform( position, rotation, scale );
				var batch = (model, choice);
				if ( !buildGroups.TryGetValue( batch, out var instances ) )
				{
					instances = listPool.Count > 0 ? listPool.Pop() : [];
					buildGroups[batch] = instances;
				}
				instances.Add( transform );
			}
		var plants = new Plant[buildGroups.Count];
		int index = 0;
		foreach ( var ((model, plant), instances) in buildGroups )
		{
			var id = (x >> 2, y >> 2, plant);
			if ( !batches.TryGetValue( id, out var batch ) )
			{
				if ( !lods.TryGetValue( plant, out var levels ) )
					lods[plant] = levels = new VegetationLods( model, plantAttributes[plant] );
				batches[id] = batch = new PlacementBatch( Scene.SceneWorld, model, levels, DistanceMetres * RvUtility.Inches,
					Math.Max( 0, model.Bounds.Maxs.z + plant.ModelCenter.z ) * plant.AffectedByWind );
			}
			var local = model.Bounds;
			var bounds = local.Transform( instances[0] );
			var origins = new BBox( instances[0].Position, instances[0].Position );
			float height = Math.Max( 0, local.Maxs.z + plant.ModelCenter.z );
			float margin = 0;
			foreach ( var instance in instances )
			{
				bounds = bounds.AddBBox( local.Transform( instance ) );
				origins = origins.AddPoint( instance.Position );
				margin = Math.Max( margin, height * instance.UniformScale * plant.AffectedByWind );
			}
			batch.SetCell( new Vector2Int( x, y ), instances.ToArray(), null, bounds.Grow( margin ), origins, deferPublish: true );
			dirtyBatches.Add( batch );
			plants[index++] = plant;
			instances.Clear();
			listPool.Push( instances );
		}
		buildGroups.Clear();
		return plants;
	}

	protected override void OnDisabled()
	{
		foreach ( var batch in batches.Values )
			batch.Release();
		batches.Clear();
		// Rebuilt on demand. Each level holds render attributes that bind the terrain's textures.
		lods.Clear();
		models.Clear();
		visible.Clear();
		pending.Clear();
		outgoing.Clear();
		retireNext = false;
		last = null;
	}
}
