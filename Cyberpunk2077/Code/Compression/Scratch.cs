using System.Buffers;

namespace Cyberpunk2077;

/// <summary>
/// Arrays for data that's only needed while something is decoded from it: compressed blocks as read from an archive,
/// and buffers decompressed to be repacked into something else. Streaming one sector goes through hundreds of megabytes
/// of them, all garbage to collect otherwise, and every collection stalls the frame.
/// </summary>
internal static class Scratch
{
	/// <summary>
	/// Larger arrays aren't kept: they're rare, and would pin down a lot of memory between uses.
	/// </summary>
	const int LargestKept = 32 * 1024 * 1024;

	/// <summary>
	/// Arrays kept per size. More are in use at once when many threads decode, and those are simply allocated.
	/// </summary>
	const int KeptPerSize = 8;

	static readonly ArrayPool<byte> Pool = ArrayPool<byte>.Create( LargestKept, KeptPerSize );

	/// <summary>
	/// An array of at least <paramref name="size"/> bytes with whatever its last user left in it. Hand it back with
	/// <see cref="Return"/> once nothing reads it any more.
	/// </summary>
	public static byte[] Rent( int size ) => Pool.Rent( size );

	public static void Return( byte[] array ) => Pool.Return( array );
}
