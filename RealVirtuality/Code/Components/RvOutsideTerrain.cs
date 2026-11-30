namespace RealVirtuality;

/// <summary>
/// Real Virtuality <c>OutsideTerrain</c>: seamless procedural border terrain extending infinitely
/// past all four edges of a WRP heightfield, matching exact boundary elevations with rolling
/// TerrainSynth hills on dry land edges and submerged seabed on coastal/island edges.
/// </summary>
public sealed class RvOutsideTerrain : Component, Component.ExecuteInEditor
{
	const float Metre = RvUtility.Inches;
	const float OuterExtentMetres = 14000f;

	[Property] public bool EnableTerrainSynth { get; set; }
	[Property] public string SatellitePath { get; set; }
	[Property] public string DetailPath { get; set; }
	[Property] public string DetailNormalPath { get; set; }
	[Property] public bool DetailNormalInvertedRed { get; set; }
	[Property] public string MidDetailPath { get; set; }
	[Property] public Color FallbackColor { get; set; } = new( 0.24f, 0.28f, 0.20f );
	[Property] public Vector2 DetailRange { get; set; } = new( 40f, 160f );

	GameObject skirtObject;
	Material skirtMaterial;
	Model skirtModel;

	protected override void OnEnabled()
	{
		BuildSkirt();
	}

	protected override void OnDisabled()
	{
		DestroySkirt();
	}

	void DestroySkirt()
	{
		if ( skirtObject.IsValid() )
		{
			skirtObject.Enabled = false;
			skirtObject.Destroy();
		}
		skirtObject = null;
		skirtMaterial = null;
		skirtModel = null;
	}

	void BuildSkirt()
	{
		DestroySkirt();

		if ( Application.IsDedicatedServer )
			return;

		var terrain = GetComponent<Terrain>();
		if ( terrain?.Storage is not { } storage || storage.HeightMap is null || storage.Resolution < 2 )
			return;

		int n = storage.Resolution;
		float terrainSize = storage.TerrainSize;
		float terrainSizeMetres = terrainSize / Metre;
		float pitch = terrainSize / n;
		float zScale = storage.TerrainHeight / ushort.MaxValue;
		float baseZ = terrain.WorldPosition.z;
		var heightMap = storage.HeightMap;

		// Sample exact clamped border elevation in metres at local (lx, ly) inches relative to terrain origin.
		float SampleClampedMetres( float lx, float ly )
		{
			float sx = Math.Clamp( lx / pitch - 0.5f, 0f, n - 1.001f );
			float sy = Math.Clamp( ly / pitch - 0.5f, 0f, n - 1.001f );
			int ix = Math.Clamp( (int)sx, 0, n - 2 );
			int iy = Math.Clamp( (int)sy, 0, n - 2 );
			float u = sx - ix;
			float v = sy - iy;
			int row = iy * n + ix;
			float a = heightMap[row];
			float b = heightMap[row + 1];
			float c = heightMap[row + n + 1];
			float d = heightMap[row + n];
			float zInches = baseZ + RvUtility.TriangleHeight( a, b, c, d, u, v ) * zScale;
			return zInches / Metre;
		}

		// Procedural height in metres outside [0, terrainSize]. Identical to border height at dist = 0.
		float SampleOutsideMetres( float lx, float ly )
		{
			float clampedX = Math.Clamp( lx, 0f, terrainSize );
			float clampedY = Math.Clamp( ly, 0f, terrainSize );
			float edgeH = SampleClampedMetres( clampedX, clampedY );

			float dx = (lx - clampedX) / Metre;
			float dy = (ly - clampedY) / Metre;
			float dist = MathF.Sqrt( dx * dx + dy * dy );
			if ( dist <= 0.01f )
				return edgeH;

			float wx = (terrain.WorldPosition.x + lx) / Metre;
			float wy = (terrain.WorldPosition.y + ly) / Metre;

			if ( !EnableTerrainSynth )
			{
				// Island seabed: gentle underwater floor undulation, never rising above sea level.
				float floorWave = (Fbm( wx * 0.00055f, wy * 0.00055f ) - 0.5f) * 14f;
				float fade = SmoothStep( 0f, 900f, dist );
				float target = MathF.Min( edgeH, -6f ) + floorWave * fade;
				return MathX.Lerp( edgeH, target, fade );
			}

			// Dry-land mask: coastal borders that are already underwater stay submerged as seabed.
			float landMask = SmoothStep( -1f, 3.5f, edgeH );
			if ( landMask <= 0.001f )
			{
				float seaFade = SmoothStep( 0f, 800f, dist );
				return MathX.Lerp( edgeH, MathF.Min( edgeH, -8f ), seaFade * 0.5f );
			}

			// Real Virtuality TerrainSynth: smooth multi-octave rolling hills & ridges outside the border.
			float synthFade = SmoothStep( 0f, 650f, dist );
			float macro = Fbm( wx * 0.00038f, wy * 0.00038f ) - 0.45f;
			float hills = Fbm( wx * 0.00135f + 17.3f, wy * 0.00135f - 9.1f ) - 0.5f;
			float ridge = 1f - MathF.Abs( ValueNoise( wx * 0.00065f - 4.7f, wy * 0.00065f + 12.4f ) * 2f - 1f );
			ridge = ridge * ridge - 0.35f;

			float relief = Math.Clamp( 38f + edgeH * 0.25f, 38f, 115f );
			float delta = (macro * 0.85f + hills * 0.45f + ridge * 0.35f) * relief * synthFade * landMask;
			float h = edgeH + delta;

			// Keep dry-land outside hills cleanly above sea level so water doesn't puddle awkwardly inland.
			return MathF.Max( h, MathF.Min( edgeH, 2f ) );
		}

		// Build 1D adaptive axis coordinates in local terrain inches:
		// exponentially growing steps outside [0, terrainSize], uniform coarse steps inside [0, terrainSize].
		var outerSteps = BuildOuterOffsets( OuterExtentMetres );
		int innerCount = Math.Clamp( (int)MathF.Round( terrainSizeMetres / 180f ), 32, 96 );
		var axis = new float[outerSteps.Length * 2 + innerCount + 1];
		int cursor = 0;

		for ( int i = outerSteps.Length - 1; i >= 0; i-- )
			axis[cursor++] = -outerSteps[i] * Metre;
		for ( int i = 0; i <= innerCount; i++ )
			axis[cursor++] = terrainSize * i / innerCount;
		for ( int i = 0; i < outerSteps.Length; i++ )
			axis[cursor++] = terrainSize + outerSteps[i] * Metre;

		int innerStart = outerSteps.Length;
		int innerEnd = outerSteps.Length + innerCount;
		int gridCount = axis.Length;

		// Build vertices and triangle indices, skipping every quad strictly inside [innerStart..innerEnd].
		var vertMap = new int[gridCount * gridCount];
		Array.Fill( vertMap, -1 );
		var positions = new List<Vector3>( 16384 );
		var vertices = new List<Vertex>( 16384 );
		var indices = new List<int>( 98304 );

		int GetOrAddVertex( int gx, int gy )
		{
			int flat = gy * gridCount + gx;
			int existing = vertMap[flat];
			if ( existing >= 0 )
				return existing;

			float lx = axis[gx];
			float ly = axis[gy];
			float h = SampleOutsideMetres( lx, ly );

			// Central-difference normal using a step proportional to local cell spacing.
			float stepM = MathF.Max( 16f, MathF.Min( 120f, MathF.Abs( lx - Math.Clamp( lx, 0f, terrainSize ) ) / Metre * 0.08f + 16f ) );
			float stepIn = stepM * Metre;
			float hx0 = SampleOutsideMetres( lx - stepIn, ly );
			float hx1 = SampleOutsideMetres( lx + stepIn, ly );
			float hy0 = SampleOutsideMetres( lx, ly - stepIn );
			float hy1 = SampleOutsideMetres( lx, ly + stepIn );
			var normal = new Vector3( -(hx1 - hx0) / (2f * stepM), -(hy1 - hy0) / (2f * stepM), 1f ).Normal;
			var tangent = Vector3.Cross( Vector3.Left, normal ).LengthSquared > 1e-4f
				? Vector3.Cross( Vector3.Left, normal ).Normal
				: Vector3.Forward;

			// Position in skirtObject local space (skirtObject sits at terrain.WorldPosition with Z = 0).
			var pos = new Vector3( lx, ly, h * Metre );
			int idx = vertices.Count;
			vertMap[flat] = idx;
			positions.Add( pos );
			vertices.Add( new Vertex( pos, normal, tangent, new Vector4( lx / (1024f * Metre), ly / (1024f * Metre), 0, 0 ) ) );
			return idx;
		}

		for ( int gy = 0; gy < gridCount - 1; gy++ )
		{
			for ( int gx = 0; gx < gridCount - 1; gx++ )
			{
				// Skip the interior of the real WRP heightfield completely.
				if ( gx >= innerStart && gx < innerEnd && gy >= innerStart && gy < innerEnd )
					continue;

				int v00 = GetOrAddVertex( gx, gy );
				int v10 = GetOrAddVertex( gx + 1, gy );
				int v01 = GetOrAddVertex( gx, gy + 1 );
				int v11 = GetOrAddVertex( gx + 1, gy + 1 );

				indices.Add( v00 );
				indices.Add( v10 );
				indices.Add( v01 );

				indices.Add( v10 );
				indices.Add( v11 );
				indices.Add( v01 );
			}
		}

		if ( indices.Count == 0 )
			return;

		skirtMaterial = BuildMaterial();

		var mesh = new Mesh( skirtMaterial );
		mesh.CreateVertexBuffer<Vertex>( vertices.Count, vertices );
		mesh.CreateIndexBuffer( indices.Count, indices );
		mesh.Bounds = BBox.FromPoints( positions );

		var builder = Model.Builder.WithName( "rv_outside_terrain" );
		builder.AddMesh( mesh );
		skirtModel = builder.Create();

		skirtObject = new GameObject( GameObject, false, "Outside terrain" );
		skirtObject.Flags = GameObjectFlags.NotSaved | GameObjectFlags.Hidden | GameObjectFlags.NotNetworked;
		skirtObject.WorldPosition = new Vector3( terrain.WorldPosition.x, terrain.WorldPosition.y, 0f );
		skirtObject.WorldRotation = Rotation.Identity;

		var mr = skirtObject.Components.Create<ModelRenderer>();
		mr.Model = skirtModel;
		mr.RenderType = ModelRenderer.ShadowRenderType.Off;

		skirtObject.Enabled = true;
	}

	Material BuildMaterial()
	{
		var mat = Material.Create( "rv_outside_terrain", "shaders/rv_outside_terrain.shader" );
		mat.Set( "g_vFallbackColor", new Vector3( FallbackColor.r, FallbackColor.g, FallbackColor.b ) );
		mat.Set( "g_vDetailRange", DetailRange );

		if ( LoadTexture( SatellitePath ) is { } sat )
		{
			mat.Set( "g_tSatellite", sat );
			mat.Set( "g_flHasSatellite", 1f );
		}

		if ( LoadTexture( DetailPath ) is { } det )
		{
			mat.Set( "g_tDetail", det );
			mat.Set( "g_flHasDetail", 1f );
		}

		if ( LoadTexture( DetailNormalPath ) is { } detN )
		{
			mat.Set( "g_tDetailNormal", detN );
			mat.Set( "g_flHasDetailNormal", 1f );
			mat.Set( "g_flDetailNormalInvertedRed", DetailNormalInvertedRed ? 1f : 0f );
		}

		if ( LoadTexture( MidDetailPath ) is { } mid )
		{
			mat.Set( "g_tMidDetail", mid );
			mat.Set( "g_flHasMidDetail", 1f );
		}

		return mat;
	}

	static Texture LoadTexture( string path )
	{
		if ( string.IsNullOrWhiteSpace( path ) )
			return null;
		var tex = Texture.Load( path );
		return tex.IsValid() ? tex : null;
	}

	/// <summary>
	/// Exponentially spaced distances in metres from the map edge (starting tight at 32m for a clean stitch).
	/// </summary>
	static float[] BuildOuterOffsets( float maxMetres )
	{
		var list = new List<float>( 24 );
		float d = 0f;
		float step = 32f;
		while ( d < maxMetres )
		{
			d += step;
			list.Add( MathF.Min( d, maxMetres ) );
			step = MathF.Min( step * 1.32f, 1400f );
		}
		return list.ToArray();
	}

	static float SmoothStep( float a, float b, float x )
	{
		float t = Math.Clamp( (x - a) / MathF.Max( b - a, 1e-5f ), 0f, 1f );
		return t * t * (3f - 2f * t);
	}

	static float Hash2( int ix, int iy )
	{
		uint h = unchecked((uint)ix * 1597334677u ^ (uint)iy * 3812015801u);
		h = (h ^ (h >> 16)) * 2246822519u;
		h = (h ^ (h >> 13)) * 3266489917u;
		h ^= h >> 16;
		return (h & 0xFFFFu) * (1f / 65536f);
	}

	static float ValueNoise( float x, float y )
	{
		int ix = (int)MathF.Floor( x );
		int iy = (int)MathF.Floor( y );
		float fx = x - ix;
		float fy = y - iy;
		float ux = fx * fx * (3f - 2f * fx);
		float uy = fy * fy * (3f - 2f * fy);

		float n00 = Hash2( ix, iy );
		float n10 = Hash2( ix + 1, iy );
		float n01 = Hash2( ix, iy + 1 );
		float n11 = Hash2( ix + 1, iy + 1 );

		float nx0 = n00 + (n10 - n00) * ux;
		float nx1 = n01 + (n11 - n01) * ux;
		return nx0 + (nx1 - nx0) * uy;
	}

	static float Fbm( float x, float y )
	{
		float sum = 0f;
		float amp = 0.5f;
		float norm = 0f;
		for ( int i = 0; i < 4; i++ )
		{
			sum += ValueNoise( x, y ) * amp;
			norm += amp;
			float nx = 0.80f * x - 0.60f * y;
			float ny = 0.60f * x + 0.80f * y;
			x = nx * 2.03f + 13.7f;
			y = ny * 2.03f - 29.3f;
			amp *= 0.5f;
		}
		return sum / norm;
	}
}
