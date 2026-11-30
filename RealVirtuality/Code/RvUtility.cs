using Vec3 = System.Numerics.Vector3;

namespace RealVirtuality;

/// <summary>
/// Small helpers shared across the mount that don't belong to any one format or loader.
/// </summary>
internal static class RvUtility
{
	/// <summary>
	/// Inches in a metre. RV space is in metres with X east, Y up and Z north.
	/// Engine space is in inches with X north, Y west and Z up.
	/// </summary>
	public const float Inches = 1 / 0.0254f;

	/// <summary>
	/// An RV direction in engine axes.
	/// </summary>
	public static Vector3 EngineDirection( Vec3 v ) => new( v.Z, -v.X, v.Y );

	/// <summary>
	/// An RV position in engine axes and units.
	/// </summary>
	public static Vector3 EnginePoint( Vec3 v ) => EngineDirection( v ) * Inches;

	/// <summary>
	/// The RV-to-engine basis changes handedness. Apply the same winding to rendering and physics.
	/// </summary>
	public static void ReverseTriangles( IList<int> indices )
	{
		for ( int i = 0; i < indices.Count; i += 3 )
			(indices[i + 1], indices[i + 2]) = (indices[i + 2], indices[i + 1]);
	}

	/// <summary>
	/// How many faces the engine's cube maps have.
	/// </summary>
	public const int CubeFaces = 6;

	/// <summary>
	/// The (unnormalized) direction through the centre of a cube map texel, in the engine's face layout.
	/// </summary>
	public static Vector3 CubeDirection( int face, int x, int y, int size )
	{
		float u = (2 * x + 1f) / size - 1;
		float v = (2 * y + 1f) / size - 1;

		return face switch
		{
			0 => new( 1, -v, -u ),
			1 => new( -1, -v, u ),
			2 => new( u, 1, v ),
			3 => new( u, -1, -v ),
			4 => new( u, -v, 1 ),
			_ => new( -u, -v, -1 )
		};
	}

	/// <summary>
	/// Config keyframes spread evenly over a particle's lifetime.
	/// </summary>
	public static ParticleFloat ParticleCurve( float[] values )
	{
		var frames = new Curve.Frame[values.Length];
		for ( int i = 0; i < values.Length; i++ )
			frames[i] = new Curve.Frame( values.Length > 1 ? (float)i / (values.Length - 1) : 0, values[i] );

		return new ParticleFloat { Type = ParticleFloat.ValueType.Curve, CurveA = new Curve( frames ) };
	}

	/// <summary>
	/// A path with forward slashes only. Archive lookups ignore case, but some paths also name
	/// materials and cache entries, so each caller picks the form it needs.
	/// </summary>
	public static string ForwardSlashes( string path ) => path.Replace( '\\', '/' );

	/// <summary>
	/// A path with forward slashes and no leading slash.
	/// </summary>
	public static string RelativePath( string path ) => ForwardSlashes( path ).TrimStart( '/' );

	/// <summary>
	/// The form archive entries are indexed by: forward slashes, no leading slash, lower case.
	/// </summary>
	public static string NormalizePath( string path ) => RelativePath( path ).ToLowerInvariant();

	/// <summary>
	/// A normalized model path. Configs usually leave the extension off.
	/// </summary>
	public static string ModelPath( string path )
	{
		path = NormalizePath( path );
		return path.EndsWith( ".p3d", StringComparison.Ordinal ) ? path : path + ".p3d";
	}

	/// <summary>
	/// The folder a file is in, including the trailing slash.
	/// </summary>
	public static string PathFolder( string path ) => path[..(path.LastIndexOf( '/' ) + 1)];

	/// <summary>
	/// The world height of the terrain under a point, sampled the way its collider does. False outside the terrain.
	/// </summary>
	public static bool TryGroundHeight( Terrain terrain, Vector3 position, out float surface ) =>
		TryGroundSurface( terrain, position, out surface, out _ );

	/// <summary>
	/// The world height and normal of the terrain under a point. False outside the terrain.
	/// Samples lie at cell centres, and each quad is split into two triangles across the same diagonal as the collider's.
	/// </summary>
	public static bool TryGroundSurface( Terrain terrain, Vector3 position, out float surface, out Vector3 normal )
	{
		var storage = terrain.Storage;
		int n = storage.Resolution;
		var cell = (position - terrain.WorldPosition) * (n / storage.TerrainSize);
		if ( cell.x < 0 || cell.y < 0 || cell.x >= n || cell.y >= n )
		{
			surface = 0;
			normal = Vector3.Up;
			return false;
		}

		float x = Math.Clamp( cell.x - 0.5f, 0, n - 1 );
		float y = Math.Clamp( cell.y - 0.5f, 0, n - 1 );
		int ix = Math.Min( (int)x, n - 2 ), iy = Math.Min( (int)y, n - 2 );
		int i = iy * n + ix;
		var h = storage.HeightMap;

		float sample = TriangleHeight( h[i], h[i + 1], h[i + n + 1], h[i + n], x - ix, y - iy );
		bool lower = x - ix + y - iy <= 1;
		float heightScale = storage.TerrainHeight / ushort.MaxValue;
		float slope = heightScale * (n / storage.TerrainSize);

		normal = new Vector3(
			-(lower ? h[i + 1] - h[i] : h[i + n + 1] - h[i + n]) * slope,
			-(lower ? h[i + n] - h[i] : h[i + n + 1] - h[i + 1]) * slope,
			1 ).Normal;

		surface = terrain.WorldPosition.z + sample * heightScale;
		return true;
	}

	/// <summary>
	/// Interpolates within a quad whose corners a, b, c, d run around it and whose diagonal joins b and d.
	/// </summary>
	public static float TriangleHeight( float a, float b, float c, float d, float u, float v ) =>
		u + v <= 1 ? a + (b - a) * u + (d - a) * v : c + (d - c) * (1 - u) + (b - c) * (1 - v);
}
