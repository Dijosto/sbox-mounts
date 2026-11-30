using Sandbox.Rendering;
using Sandbox.Volumes;

namespace RealVirtuality;

/// <summary>
/// Self-contained Real Virtuality ocean: infinite clipmap mesh driven by rv_sea.shader,
/// matching CPU/GPU Gerstner waves, static swimming/buoyancy volume, and underwater fog.
/// </summary>
public sealed class RvSea : Component, Component.ExecuteInEditor
{
	const int MaxClipmapLevels = 20;
	const int MinClipmapCells = 16;
	const int MaxClipmapCells = 64;
	const float BaseDetailCell = 4f;
	const float ClipmapShiftHysteresis = 0.2f;
	const float GravityInches = 386.0886f;
	const float OceanDepth = 8192f;
	const float DefaultExtent = 131072f;
	const int TerrainCullSize = 256;
	const int TerrainCullMips = 9; // 256 down to 1
	const float TerrainCullMargin = 64f;

	static readonly string[] WaveAttributeNames = ["Wave0", "Wave1", "Wave2", "Wave3"];
	static readonly float[] WaveRatios = [1f, 0.62f, 0.37f, 0.21f];
	static readonly float[] WaveAngles = [0f, 31f, -24f, 57f];
	static readonly float[] WaveWeights = [0.50f, 0.27f, 0.15f, 0.08f];

	[Property] public Material Material { get; set; }
	[Property] public float Extent { get; set; } = DefaultExtent;
	[Property] public float WaveHeight { get; set; } = 9f;
	[Property] public float WaveLength { get; set; } = 630f;
	[Property] public float WaveWidth { get; set; } = 630f;
	[Property] public float WaveSteepness { get; set; } = 0.4f;
	[Property] public float WaveDirection { get; set; }
	[Property] public float DetailSpeed { get; set; } = 0.8f;
	[Property] public Color UnderwaterFogColor { get; set; } = new( 0.03015f, 0.07155f, 0.09045f );
	[Property] public Color DeepWaterColor { get; set; }
	[Property] public float DeepWaterDepth { get; set; }
	[Property] public float UnderwaterFogStart { get; set; }
	[Property] public float UnderwaterFogDistance { get; set; } = 562f;

	/// <summary>
	/// Optional island landscape reflection cubemap set at runtime by RvLandscapeReflection.
	/// </summary>
	internal Texture ReflectionCube { get; set; }
	internal Texture WeatherReflectionCube { get; set; }
	internal float ReflectionBlend { get; set; }
	internal Vector3 ProbeSkyColor { get; set; }
	internal Vector3 SkyColor { get; set; }
	internal Vector3 HorizonColor { get; set; }
	internal float Overcast { get; set; }
	internal Vector3 SunIrradiance { get; set; }
	internal Vector3 AmbientIrradiance { get; set; }

	/// <summary>
	/// Dynamic time-of-day tint/scale applied to the reflection cubemap by RvEnvironment.
	/// </summary>
	internal Color ReflectionTint { get; set; } = Color.White;

	readonly record struct ClipmapLayout( int Cells, float BaseCell, int Levels, int Shift )
	{
		public int Extent => Cells / 2 + 4;
		public int Hole => Cells / 4 + 1;
	}

	readonly Vector4[] waves = new Vector4[4];
	readonly HashSet<Rigidbody> touchingBodies = [];
	readonly List<Collider> buoyancyContacts = [];

	(float Direction, float Length, float Width)? builtWaveSettings;
	ClipmapLayout builtLayout;
	Vector2 builtHalfSize;
	float builtRise;
	float builtHorizontal;
	Material builtMaterial;

	GameObject surfaceObject;
	ModelRenderer renderer;
	GameObject volumeObject;
	BoxCollider volume;
	GameObject underwaterObject;
	Fog underwaterFog;

	// Conservative terrain dry-land mask used for both coarse CPU culling and GPU clipmap vertex culling.
	bool terrainCullBuilt;
	byte[] terrainDryMask;
	Texture terrainCullTexture;
	Vector3 terrainOrigin;
	float terrainSize;
	float builtTerrainCullZ;

	protected override void OnEnabled()
	{
		EnsureVolume();
		if ( Application.IsDedicatedServer )
			return;

		EnsureSurface();
		UpdateSurface( Scene?.Camera );
	}

	// After every camera has moved this frame, so the clipmap is centred on the eye that renders it.
	protected override void OnPreRender()
	{
		if ( Application.IsDedicatedServer )
			return;

		var viewer = Scene?.Camera;
		UpdateSurface( viewer );
		UpdateUnderwater( viewer );
	}

	protected override void OnFixedUpdate()
	{
		if ( Scene.IsEditor || !volume.IsValid() || !volume.Active || Time.Delta <= 0 )
			return;

		UpdateWaves();
		buoyancyContacts.Clear();
		touchingBodies.Clear();
		volume.GetTouching( buoyancyContacts );
		foreach ( var collider in buoyancyContacts )
		{
			if ( !collider.IsValid() )
				continue;

			var body = collider.Rigidbody;
			if ( !body.IsValid() || !touchingBodies.Add( body ) || !body.PhysicsBody.IsValid() )
				continue;

			if ( body.PhysicsBody.BodyType != PhysicsBodyType.Dynamic || body.IsProxy )
				continue;

			var bounds = body.PhysicsBody.GetBounds();
			float surfaceZ = SampleSurface( new Vector2( bounds.Center.x, bounds.Center.y ), out var normal );
			if ( bounds.Mins.z > surfaceZ )
				continue;

			body.ApplyBuoyancy( new Plane( new Vector3( bounds.Center.x, bounds.Center.y, surfaceZ ), normal ),
				1000, 0.15f, 0.45f, Vector3.Zero, Time.Delta );
		}
		buoyancyContacts.Clear();
		touchingBodies.Clear();
	}

	protected override void OnDisabled()
	{
		DestroyChild( ref surfaceObject );
		renderer = null;
		builtLayout = default;
		builtMaterial = null;

		if ( volume.IsValid() )
			volume.Enabled = false;
		DestroyChild( ref volumeObject );
		volume = null;

		DestroyChild( ref underwaterObject );
		underwaterFog = null;

		terrainCullTexture?.Dispose();
		terrainCullTexture = null;
		terrainDryMask = null;
		terrainCullBuilt = false;

		touchingBodies.Clear();
		buoyancyContacts.Clear();
	}

	static void DestroyChild( ref GameObject obj )
	{
		if ( obj.IsValid() )
		{
			obj.Enabled = false;
			obj.Destroy();
		}
		obj = null;
	}

	void EnsureSurface()
	{
		if ( surfaceObject.IsValid() )
			return;

		surfaceObject = new GameObject( GameObject, false, "Sea surface" );
		surfaceObject.Flags = GameObjectFlags.NotSaved | GameObjectFlags.Hidden | GameObjectFlags.NotNetworked;
		surfaceObject.Tags.Add( "water-surface" );
		renderer = surfaceObject.Components.Create<ModelRenderer>();
		renderer.RenderType = ModelRenderer.ShadowRenderType.Off;
		surfaceObject.Enabled = true;
	}

	void EnsureVolume()
	{
		if ( volumeObject.IsValid() )
			return;

		float size = MathF.Max( DefaultExtent, Extent );
		float rise = MathF.Max( 0f, WaveHeight );
		volumeObject = new GameObject( GameObject, false, "Sea fluid volume" );
		volumeObject.Flags = GameObjectFlags.NotSaved | GameObjectFlags.Hidden | GameObjectFlags.NotNetworked;
		volumeObject.Tags.Add( "water" );
		volumeObject.WorldTransform = new Transform( new Vector3( 0, 0, WorldPosition.z ), Rotation.Identity, 1 );
		volume = volumeObject.Components.Create<BoxCollider>();
		volume.IsTrigger = true;
		volume.Static = true;
		volume.Surface = Surface.FindByName( "water" );
		volume.Center = new Vector3( 0, 0, (rise - OceanDepth) * 0.5f );
		volume.Scale = new Vector3( size, size, OceanDepth + rise );
		volumeObject.Enabled = true;
	}

	void UpdateSurface( CameraComponent viewer )
	{
		EnsureSurface();
		if ( !renderer.IsValid() )
			return;

		var material = Material;
		if ( !material.IsValid() )
		{
			surfaceObject.Enabled = false;
			return;
		}

		UpdateWaves();

		var eye = viewer.IsValid() ? viewer.WorldPosition : WorldPosition;
		float reach = ViewReach( viewer );
		float cullZ = WorldPosition.z + MathF.Max( 0f, WaveHeight ) + TerrainCullMargin;
		EnsureTerrainCull( cullZ );

		if ( IsCompletelyUnderTerrain( eye, reach ) )
		{
			surfaceObject.Enabled = false;
			return;
		}

		surfaceObject.Enabled = true;

		float nearest = MathF.Abs( eye.z - WorldPosition.z );
		if ( viewer.IsValid() && viewer.Orthographic )
			nearest = viewer.OrthographicHeight * 0.5f;

		var layout = SelectClipmap( nearest, reach, builtLayout );

		var center = new Vector2( MathF.Round( eye.x / 256f ) * 256f, MathF.Round( eye.y / 256f ) * 256f );
		float half = (layout.Extent + 2) * layout.BaseCell * MathF.Pow( 2, layout.Levels - 1 ) + 256f;
		var renderHalfSize = new Vector2( half, half );
		float rise = MathF.Max( 0.1f, MathF.Max( 0f, WaveHeight ) );
		float horizontal = WaveHeight > 0
			? MathF.Max( 4f, MathF.Max( WaveLength, WaveWidth ) ) * Math.Clamp( WaveSteepness, 0f, 1f ) / MathF.Tau
			: 0f;

		if ( builtHalfSize != renderHalfSize || builtLayout != layout
			|| builtRise != rise || builtHorizontal != horizontal
			|| builtMaterial != material )
		{
			RebuildMesh( layout, renderHalfSize, rise, horizontal, material );
		}

		surfaceObject.WorldTransform = new Transform( new Vector3( center.x, center.y, WorldPosition.z ), Rotation.Identity, 1 );

		var attrs = renderer.Attributes;
		attrs.Set( "SeaLevel", WorldPosition.z );
		attrs.Set( "GridCamera", eye );
		attrs.Set( "ClipmapLevels", builtLayout.Levels );
		attrs.Set( "ClipmapCells", builtLayout.Cells );
		attrs.Set( "ClipmapBaseCell", builtLayout.BaseCell );
		attrs.Set( "WaveTime", (float)Time.NowDouble );
		attrs.Set( "WaveHeight", MathF.Max( 0f, WaveHeight ) );
		attrs.Set( "WaveSteepness", Math.Clamp( WaveSteepness, 0f, 1f ) );
		for ( int i = 0; i < 4; i++ )
			attrs.Set( WaveAttributeNames[i], waves[i] );

		attrs.Set( "DetailTime", (float)(Time.NowDouble * DetailSpeed) );
		bool hasCube = ReflectionCube.IsValid();
		attrs.Set( "HasReflectionCube", hasCube );
		attrs.Set( "SeaReflectionBlend", ReflectionBlend );
		if ( WeatherReflectionCube.IsValid() )
			attrs.Set( "WeatherReflectionCube", WeatherReflectionCube );
		attrs.Set( "SeaProbeSky", ProbeSkyColor );
		attrs.Set( "SeaSky", SkyColor );
		attrs.Set( "SeaHorizon", HorizonColor );
		attrs.Set( "SeaOvercast", Overcast );
		attrs.Set( "SeaSunLight", SunIrradiance );
		attrs.Set( "SeaAmbientLight", AmbientIrradiance );
		if ( hasCube )
			attrs.Set( "ReflectionCube", ReflectionCube );
		attrs.Set( "ReflectionTint", new Vector3( ReflectionTint.r, ReflectionTint.g, ReflectionTint.b ) );

		bool hasTerrainCull = terrainCullTexture.IsValid() && terrainSize > 0f;
		attrs.Set( "HasTerrainCull", hasTerrainCull );
		if ( hasTerrainCull )
		{
			attrs.Set( "TerrainCull", terrainCullTexture );
			attrs.Set( "TerrainBounds", new Vector4( terrainOrigin.x, terrainOrigin.y, 1f / terrainSize, terrainSize / TerrainCullSize ) );
		}
	}

	void EnsureTerrainCull( float cullZ )
	{
		if ( terrainCullBuilt && MathF.Abs( builtTerrainCullZ - cullZ ) < 1f )
			return;

		var terrain = Scene?.GetAllComponents<Terrain>().FirstOrDefault();
		var storage = terrain?.Storage;
		var heightMap = storage?.HeightMap;
		if ( !terrain.IsValid() || storage is null || heightMap is null || storage.Resolution < 2 || storage.TerrainSize <= 0f )
			return;

		int n = storage.Resolution;
		terrainOrigin = terrain.WorldPosition;
		terrainSize = storage.TerrainSize;
		float heightScale = storage.TerrainHeight / ushort.MaxValue;

		// Build a conservative 256x256 dry-land mask: 255 only when every heightmap sample in the cell is strictly above cullZ.
		var raw = new byte[TerrainCullSize * TerrainCullSize];
		for ( int gy = 0; gy < TerrainCullSize; gy++ )
		{
			int y0 = Math.Max( 0, gy * n / TerrainCullSize - 1 );
			int y1 = Math.Min( n - 1, (gy + 1) * n / TerrainCullSize + 1 );
			for ( int gx = 0; gx < TerrainCullSize; gx++ )
			{
				int x0 = Math.Max( 0, gx * n / TerrainCullSize - 1 );
				int x1 = Math.Min( n - 1, (gx + 1) * n / TerrainCullSize + 1 );
				ushort minH = ushort.MaxValue;
				for ( int sy = y0; sy <= y1; sy++ )
				{
					int row = sy * n;
					for ( int sx = x0; sx <= x1; sx++ )
					{
						ushort h = heightMap[row + sx];
						if ( h < minH )
							minH = h;
					}
				}

				float minZ = terrainOrigin.z + minH * heightScale;
				raw[gy * TerrainCullSize + gx] = minZ > cullZ ? (byte)255 : (byte)0;
			}
		}

		// Erode dry land by 1 texel so shoreline triangles never get culled.
		var eroded = new byte[TerrainCullSize * TerrainCullSize];
		for ( int gy = 0; gy < TerrainCullSize; gy++ )
		{
			for ( int gx = 0; gx < TerrainCullSize; gx++ )
			{
				// Keep map-edge border wet so the infinite outer ocean connects seamlessly.
				if ( gx == 0 || gy == 0 || gx == TerrainCullSize - 1 || gy == TerrainCullSize - 1 )
					continue;

				byte v = 255;
				for ( int dy = -1; dy <= 1 && v != 0; dy++ )
					for ( int dx = -1; dx <= 1; dx++ )
						if ( raw[(gy + dy) * TerrainCullSize + (gx + dx)] == 0 )
						{
							v = 0;
							break;
						}

				eroded[gy * TerrainCullSize + gx] = v;
			}
		}

		// Build a full conservative min-mip chain (256..1) so coarse clipmap rings sample a matching footprint.
		var mips = new byte[TerrainCullMips][];
		mips[0] = eroded;
		int totalBytes = eroded.Length;
		for ( int mip = 1; mip < TerrainCullMips; mip++ )
		{
			int prevSize = TerrainCullSize >> (mip - 1);
			int size = prevSize >> 1;
			var prev = mips[mip - 1];
			var level = new byte[size * size];
			for ( int y = 0; y < size; y++ )
			{
				int py = y * 2;
				for ( int x = 0; x < size; x++ )
				{
					int px = x * 2;
					byte a = prev[py * prevSize + px];
					byte b = prev[py * prevSize + px + 1];
					byte c = prev[(py + 1) * prevSize + px];
					byte d = prev[(py + 1) * prevSize + px + 1];
					level[y * size + x] = (a & b & c & d) == 255 ? (byte)255 : (byte)0;
				}
			}

			mips[mip] = level;
			totalBytes += level.Length;
		}

		// The engine expects the smallest mip first.
		var rgbaMipData = new byte[totalBytes * 4];
		int o = 0;
		for ( int mip = TerrainCullMips - 1; mip >= 0; mip-- )
		{
			foreach ( byte v in mips[mip] )
			{
				rgbaMipData[o++] = v;
				rgbaMipData[o++] = v;
				rgbaMipData[o++] = v;
				rgbaMipData[o++] = 255;
			}
		}

		terrainCullTexture?.Dispose();
		terrainCullTexture = Texture.Create( TerrainCullSize, TerrainCullSize, ImageFormat.RGBA8888 )
			.WithMips( TerrainCullMips )
			.WithData( rgbaMipData )
			.WithStaticUsage()
			.Finish();
		terrainDryMask = eroded;
		builtTerrainCullZ = cullZ;
		terrainCullBuilt = true;
	}

	bool IsCompletelyUnderTerrain( Vector3 eye, float reach )
	{
		if ( !terrainCullBuilt || terrainDryMask is null || terrainSize <= 0f )
			return false;

		float minX = eye.x - reach;
		float maxX = eye.x + reach;
		float minY = eye.y - reach;
		float maxY = eye.y + reach;

		// If the view sphere reaches past the terrain boundary, the infinite outer ocean is visible.
		if ( minX <= terrainOrigin.x || maxX >= terrainOrigin.x + terrainSize
			|| minY <= terrainOrigin.y || maxY >= terrainOrigin.y + terrainSize )
			return false;

		float invSize = TerrainCullSize / terrainSize;
		int gx0 = Math.Clamp( (int)MathF.Floor( (minX - terrainOrigin.x) * invSize ), 0, TerrainCullSize - 1 );
		int gx1 = Math.Clamp( (int)MathF.Floor( (maxX - terrainOrigin.x) * invSize ), 0, TerrainCullSize - 1 );
		int gy0 = Math.Clamp( (int)MathF.Floor( (minY - terrainOrigin.y) * invSize ), 0, TerrainCullSize - 1 );
		int gy1 = Math.Clamp( (int)MathF.Floor( (maxY - terrainOrigin.y) * invSize ), 0, TerrainCullSize - 1 );

		for ( int gy = gy0; gy <= gy1; gy++ )
		{
			int row = gy * TerrainCullSize;
			for ( int gx = gx0; gx <= gx1; gx++ )
			{
				if ( terrainDryMask[row + gx] == 0 )
					return false;
			}
		}

		return true;
	}

	void UpdateUnderwater( CameraComponent viewer )
	{
		if ( !viewer.IsValid() )
			return;

		var pos = viewer.WorldPosition;
		bool isUnderwater = pos.z < SampleHeight( pos.x, pos.y );
		if ( renderer.IsValid() )
			renderer.Attributes.Set( "CameraUnderwater", isUnderwater );

		if ( !isUnderwater )
		{
			if ( underwaterObject.IsValid() )
				underwaterObject.Enabled = false;
			return;
		}

		if ( !underwaterObject.IsValid() )
		{
			underwaterObject = new GameObject( GameObject, false, "Sea underwater volume" );
			underwaterObject.Flags = GameObjectFlags.NotSaved | GameObjectFlags.Hidden | GameObjectFlags.NotNetworked;

			var post = underwaterObject.Components.Create<PostProcessVolume>();
			post.Priority = 10;
			post.SceneVolume = new SceneVolume { Type = SceneVolume.VolumeTypes.Infinite };
			post.BlendDistance = 0;
			post.EditorPreview = true;

			underwaterFog = underwaterObject.Components.Create<Fog>();
			underwaterFog.Mode = FogMode.Exponential;
			underwaterFog.SunLightingEnabled = false;
			// Air seen through the surface travels through water only as far as that surface.
			underwaterFog.SkyAffect = 0f;
			underwaterFog.StartDistance = 0;
			underwaterFog.MaximumOpacity = 1;
		}

		float depth = MathF.Max( 0f, WorldPosition.z - pos.z );
		float deep = DeepWaterDepth > 0f ? Math.Clamp( depth / DeepWaterDepth, 0f, 1f ) : 0f;
		var color = Color.Lerp( UnderwaterFogColor, DeepWaterColor, deep ).WithAlpha( 1 );
		underwaterFog.StartDistance = UnderwaterFogStart;
		underwaterFog.Color = color;
		underwaterFog.AttenuationDistance = MathF.Max( 32f, UnderwaterFogDistance );
		underwaterObject.Enabled = true;
	}

	static float ViewReach( CameraComponent viewer )
	{
		float radius = 4096f;
		if ( !viewer.IsValid() )
			return radius;

		radius = MathF.Max( radius, viewer.ZFar );
		var frustum = viewer.GetFrustum();
		for ( int i = 0; i < 8; i++ )
		{
			if ( frustum.GetCorner( i ) is { } corner )
				radius = MathF.Max( radius, (corner - viewer.WorldPosition).Length );
		}
		return radius;
	}

	static ClipmapLayout SelectClipmap( float nearest, float reach, ClipmapLayout previous )
	{
		float octave = MathF.Log2( MathF.Max( nearest, 1f ) / (MaxClipmapCells / 2 * BaseDetailCell) );
		int shift = Math.Clamp( (int)MathF.Ceiling( octave ), 0, 30 );
		if ( previous.Levels > 0 && octave > previous.Shift - 1 - ClipmapShiftHysteresis && octave <= previous.Shift + ClipmapShiftHysteresis )
			shift = previous.Shift;

		float baseCell = BaseDetailCell * MathF.Pow( 2, shift );
		int cells = MaxClipmapCells;
		float span = (cells / 2 + 3) * baseCell;
		int levels = 1 + Math.Max( 0, (int)MathF.Ceiling( MathF.Log2( MathF.Max( reach, 1f ) / span ) ) );
		levels = Math.Min( levels, MaxClipmapLevels );

		if ( previous.Levels > 0 && shift == previous.Shift && previous.Levels == levels + 1 )
			levels = previous.Levels;

		return new ClipmapLayout( cells, baseCell, levels, shift );
	}

	void RebuildMesh( ClipmapLayout layout, Vector2 half, float rise, float horizontal, Material material )
	{
		int extent = layout.Extent;
		int side = extent * 2 + 1;
		int hole = layout.Hole;
		int holeCells = hole * 2;
		int cellsPerLevel = extent * 2 * extent * 2;

		var vertices = new Vertex[side * side * layout.Levels];
		var indices = new int[(cellsPerLevel * layout.Levels - holeCells * holeCells * (layout.Levels - 1)) * 6];
		int idx = 0;

		for ( int level = 0; level < layout.Levels; level++ )
		{
			int first = level * side * side;
			float cell = layout.BaseCell * MathF.Pow( 2, level );
			for ( int y = 0; y < side; y++ )
			{
				for ( int x = 0; x < side; x++ )
				{
					var grid = new Vector2( x - extent, y - extent );
					var pos = Vector2.Min( Vector2.Max( grid * cell, -half ), half );
					vertices[first + y * side + x] = new Vertex( new Vector3( pos.x, pos.y, 0 ), Vector3.Up, Vector3.Forward,
						new Vector4( grid.x, grid.y, 0, 0 ) )
					{ TexCoord1 = new Vector4( level, 0, 0, 0 ) };
				}
			}

			for ( int y = 0; y < side - 1; y++ )
			{
				for ( int x = 0; x < side - 1; x++ )
				{
					if ( level > 0 && x - extent >= -hole && x - extent < hole && y - extent >= -hole && y - extent < hole )
						continue;

					int a = first + y * side + x;
					int b = a + side;
					indices[idx++] = a;
					indices[idx++] = a + 1;
					indices[idx++] = b;
					indices[idx++] = a + 1;
					indices[idx++] = b + 1;
					indices[idx++] = b;
				}
			}
		}

		var bounds = new BBox(
			new Vector3( -half.x - horizontal, -half.y - horizontal, -rise ),
			new Vector3( half.x + horizontal, half.y + horizontal, rise ) );

		var mesh = new Mesh( material );
		mesh.CreateVertexBuffer<Vertex>( vertices.Length, vertices );
		mesh.CreateIndexBuffer( indices.Length, indices );
		mesh.Bounds = bounds;

		renderer.Model = Model.Builder.AddMesh( mesh ).Create();
		builtLayout = layout;
		builtHalfSize = half;
		builtRise = rise;
		builtHorizontal = horizontal;
		builtMaterial = material;
	}

	void UpdateWaves()
	{
		var settings = (WaveDirection, WaveLength, WaveWidth);
		if ( builtWaveSettings == settings )
			return;

		builtWaveSettings = settings;
		float baseLength = MathF.Max( 16f, WaveLength );
		float baseWidth = MathF.Max( 16f, WaveWidth );
		float aspect = Math.Clamp( baseLength / baseWidth, 0.25f, 4f );

		for ( int i = 0; i < 4; i++ )
		{
			float spread = MathX.DegreeToRadian( WaveAngles[i] ) * aspect;
			float angle = MathX.DegreeToRadian( WaveDirection ) + spread;
			float dx = MathF.Cos( angle );
			float dy = MathF.Sin( angle );
			float wavelength = MathF.Max( 16f, baseLength * WaveRatios[i] );
			float k = MathF.Tau / wavelength;
			float omega = MathF.Sqrt( GravityInches * k );
			waves[i] = new Vector4( dx, dy, k, omega );
		}
	}

	/// <summary>
	/// World-space Z height of the animated sea surface at (worldX, worldY).
	/// </summary>
	public float SampleHeight( float worldX, float worldY ) =>
		SampleSurface( new Vector2( worldX, worldY ), out _ );

	/// <summary>
	/// World-space Z height and surface normal of the animated sea at a world XY position.
	/// </summary>
	public float SampleSurface( Vector2 worldXY, out Vector3 normal )
	{
		if ( WaveHeight <= 0 )
		{
			normal = Vector3.Up;
			return WorldPosition.z;
		}

		UpdateWaves();
		float time = (float)Time.NowDouble;
		float steepness = Math.Clamp( WaveSteepness, 0f, 1f );

		// Invert horizontal Gerstner displacement with a few damped Newton steps.
		var rest = worldXY;
		EvaluateWaves( rest, time, steepness, out var offset, out var slope );
		for ( int iter = 0; iter < 4; iter++ )
		{
			var err = rest + new Vector2( offset.x, offset.y ) - worldXY;
			if ( err.LengthSquared < 0.01f )
				break;

			rest -= err;
			EvaluateWaves( rest, time, steepness, out offset, out slope );
		}

		normal = new Vector3( -slope.x, -slope.y, 1f ).Normal;
		return WorldPosition.z + offset.z;
	}

	void EvaluateWaves( Vector2 rest, float time, float steepness, out Vector3 offset, out Vector2 slope )
	{
		offset = Vector3.Zero;
		slope = Vector2.Zero;
		float txx = 1f, txy = 0f, tyx = 0f, tyy = 1f;

		for ( int i = 0; i < 4; i++ )
		{
			var w = waves[i];
			float amp = WaveHeight * WaveWeights[i];
			float horiz = steepness * 0.99f * WaveWeights[i] / MathF.Max( w.z, 0.0001f );
			float phase = w.z * (w.x * rest.x + w.y * rest.y) - w.w * time + i * 1.7f;
			float s = MathF.Sin( phase );
			float c = MathF.Cos( phase );
			offset.x += w.x * horiz * c;
			offset.y += w.y * horiz * c;
			offset.z += amp * s;
			slope.x += w.x * w.z * amp * c;
			slope.y += w.y * w.z * amp * c;
			float comp = w.z * horiz * s;
			txx -= w.x * comp * w.x;
			txy -= w.y * comp * w.x;
			tyx -= w.x * comp * w.y;
			tyy -= w.y * comp * w.y;
		}

		float det = MathF.Max( txx * tyy - tyx * txy, 0.000001f );
		slope = new Vector2(
			(tyy * slope.x - txy * slope.y) / det,
			(txx * slope.y - tyx * slope.x) / det );
	}
}
