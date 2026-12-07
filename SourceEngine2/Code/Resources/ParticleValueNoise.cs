using System;
using System.Numerics;

namespace SourceEngine2;

internal static class ParticleValueNoise
{
	internal static readonly Vector3 SecondOffset = new( 100000.5f, 300000.25f, 9000001f );
	internal static readonly Vector3 ThirdOffset = new( 110000.25f, 310000.75f, 9100000f );

	// Unsigned value noise maps directly onto the authored velocity interval.
	internal static float Sample( Vector3 p )
	{
		var floor = new Vector3( MathF.Floor( p.x ), MathF.Floor( p.y ), MathF.Floor( p.z ) );
		var f = p - floor;
		int cell = unchecked((int)floor.x + ((int)floor.y << 10) + ((int)floor.z << 20));
		float Row( int i ) => float.Lerp( Corner( i ), Corner( unchecked(i + 1) ), f.x );
		float Plane( int i ) => float.Lerp( Row( i ), Row( unchecked(i + 1024) ), f.y );
		return float.Lerp( Plane( cell ), Plane( unchecked(cell + (1 << 20)) ), f.z );
	}

	static float Corner( int cell )
	{
		unchecked
		{
			uint k = (uint)cell * 0xcc9e2d51u & 0x7fffffffu;
			k = BitOperations.RotateLeft( k, 15 ) * 0x1b873593u & 0x7fffffffu;
			int h = (int)(BitOperations.RotateLeft( k, 13 ) * 5u + 0xe6546b64u);
			h = ((h ^ (h >> 16)) & int.MaxValue) * 0x04b2ae35;
			return ((h ^ (h >> 16)) & 65535) / 65535f;
		}
	}
}
