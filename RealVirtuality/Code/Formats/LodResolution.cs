namespace RealVirtuality;

/// <summary>
/// A P3D level's resolution is its view distance, or one of these values marking a special purpose.
/// </summary>
internal static class LodResolution
{
	/// <summary>
	/// Levels below this are drawn in the world.
	/// </summary>
	public const float FirstSpecial = 1000;

	public const float GunnerView = 1000;
	public const float PilotView = 1100;
	public const float CargoView = 1200;

	/// <summary>
	/// Shadow volumes start here.
	/// </summary>
	public const float FirstShadow = 10000;

	/// <summary>
	/// The simplified silhouette vegetation casts into the shadow buffer.
	/// </summary>
	public const float ShadowBuffer = 11000;

	/// <summary>
	/// Solid collision, as convex components.
	/// </summary>
	public const float Geometry = 1e13f;

	/// <summary>Arma 3 vehicle simulation hulls.</summary>
	public const float PhysXGeometry = 4e13f;

	/// <summary>
	/// Named points: sockets, pivots and axes.
	/// </summary>
	public const float Memory = 1e15f;

	/// <summary>
	/// Points that rest on the terrain.
	/// </summary>
	public const float LandContact = 2e15f;

	/// <summary>
	/// Surfaces that can be walked on.
	/// </summary>
	public const float Roadway = 3e15f;

	/// <summary>
	/// What blocks sight.
	/// </summary>
	public const float ViewGeometry = 6e15f;

	/// <summary>
	/// What stops bullets, with a physical material per face.
	/// </summary>
	public const float FireGeometry = 7e15f;

	public static bool IsVisual( float resolution ) => resolution < FirstSpecial;

	/// <summary>
	/// The two levels that make up static collision.
	/// </summary>
	public static bool IsCollision( float resolution ) => resolution is Geometry or Roadway;
}
