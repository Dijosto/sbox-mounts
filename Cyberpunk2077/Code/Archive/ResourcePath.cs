namespace Cyberpunk2077;

/// <summary>
/// Depot paths as the game names resources: lowercase, backslash separated, identified in archives by FNV-1a 64.
/// </summary>
internal static class ResourcePath
{
	const ulong FnvOffset = 0xCBF29CE484222325;
	const ulong FnvPrime = 0x100000001B3;

	/// <summary>
	/// The canonical depot form of a path: lowercase, backslashes, no surrounding separators.
	/// </summary>
	public static string Normalize( string path ) => path.Trim().Replace( '/', '\\' ).Trim( '\\' ).ToLowerInvariant();

	/// <summary>
	/// The archive hash of a depot path, after normalizing it.
	/// </summary>
	public static ulong Hash( string path )
	{
		var hash = FnvOffset;
		foreach ( var b in System.Text.Encoding.UTF8.GetBytes( Normalize( path ) ) )
			hash = (hash ^ b) * FnvPrime;

		return hash;
	}

	/// <summary>
	/// The path a depot resource is registered at in the mount: forward slashes, lowercase.
	/// </summary>
	public static string ToMountPath( string path ) => Normalize( path ).Replace( '\\', '/' );
}
