namespace Cyberpunk2077;

/// <summary>
/// REDengine is Z-up in meters with +X right and +Y forward. s&amp;box is Z-up in inches with +X forward and +Y left.
/// The two bases differ by a -90 degree yaw, so handedness and triangle winding carry over unchanged.
/// Every position, direction and transform taken from game data goes through here.
/// </summary>
internal static class RedSpace
{
	public const float MetersToInches = 39.3701f;

	public static Vector3 Position( float x, float y, float z ) => new Vector3( y, -x, z ) * MetersToInches;

	public static Vector3 Position( Vector3 red ) => Position( red.x, red.y, red.z );

	/// <summary>
	/// A normal, tangent or other unitless direction.
	/// </summary>
	public static Vector3 Direction( float x, float y, float z ) => new( y, -x, z );

	public static Vector3 Direction( Vector3 red ) => Direction( red.x, red.y, red.z );

	/// <summary>
	/// Per-axis scale. Conjugating by the yaw swaps the X and Y axes, without changing sign.
	/// </summary>
	public static Vector3 Scale( float x, float y, float z ) => new( y, x, z );

	/// <summary>
	/// A rotation quaternion (i, j, k, r). The rotation axis is a direction, the angle is unchanged.
	/// </summary>
	public static Rotation Rotation( float i, float j, float k, float r ) => new( j, -i, k, r );

	/// <summary>
	/// A rigid transform held in game space, such as a bone's (<see cref="AnimRig"/>).
	/// </summary>
	public static Transform ToEngine( Transform red ) => new( Position( red.Position ), Rotation( red.Rotation.x, red.Rotation.y, red.Rotation.z, red.Rotation.w ) );

	/// <summary>
	/// The inverse of <see cref="Position(float, float, float)"/>: an s&amp;box position back in game meters.
	/// </summary>
	public static Vector3 ToGame( Vector3 position ) => new Vector3( -position.y, position.x, position.z ) / MetersToInches;
}
