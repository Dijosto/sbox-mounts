using Sandbox;
using System;

namespace CounterStrike2;

/// <summary>Ground height under the player footprint used by the third-person pose.</summary>
sealed class AgentGroundTopology
{
	const int Width = 5;
	const int Cell = 8;
	const int HalfWidth = 16;
	const float Step = 18;
	static readonly BBox CellHull = new( new Vector3( -3.99f, -3.99f, 0 ), new Vector3( 3.99f, 3.99f, 0 ) );
	static readonly string[] ExcludedTags = ["csgo_grenadeclip", "sky", "trigger"];
	readonly float[] heights = new float[Width * Width];
	readonly float[] areas = new float[Width * Width];
	readonly float[] connectivity = new float[Width * Width];
	readonly int[] queue = new int[Width * Width];
	Vector3? lastOrigin;
	float lastDrop;

	public float Sample( CounterStrikeAgent actor, Vector3 origin )
	{
		origin = new Vector3( MathF.Floor( origin.x * 100 ), MathF.Floor( origin.y * 100 ), MathF.Floor( origin.z * 100 ) ) / 100;
		if ( lastOrigin == origin ) return lastDrop;
		lastOrigin = origin;
		lastDrop = SampleFootprint( actor, origin );
		return lastDrop;
	}

	float SampleFootprint( CounterStrikeAgent actor, Vector3 origin )
	{
		var startX = GridStart( origin.x );
		var startY = GridStart( origin.y );
		float high = float.NegativeInfinity, low = float.PositiveInfinity, nearest = float.PositiveInfinity;
		int seed = -1;
		for ( int i = 0; i < heights.Length; ++i )
		{
			float x = startX + i / Width * Cell, y = startY + i % Width * Cell;
			float area = Overlap( x, origin.x ) * Overlap( y, origin.y );
			areas[i] = 0;
			connectivity[i] = 0;
			if ( area <= 0 ) continue;
			var center = new Vector3( x, y, origin.z );
			var hit = actor.Scene.Trace.Box( CellHull, center.WithZ( MathF.Floor( center.z + 2 * Step ) ), center.WithZ( MathF.Floor( center.z - 2 * Step ) ) )
				.IgnoreGameObjectHierarchy( actor.GameObject ).WithoutTags( ExcludedTags ).Run();
			if ( !hit.Hit || hit.StartedSolid || hit.Normal.z <= 0.7f ) continue;
			float z = MathF.Floor( hit.EndPosition.z * 10 ) / 10;
			heights[i] = z;
			areas[i] = area;
			high = MathF.Max( high, z );
			low = MathF.Min( low, z );
			float distance = (center.WithZ( z ) - origin).LengthSquared;
			if ( distance < nearest )
			{
				nearest = distance;
				seed = i;
			}
		}

		if ( seed < 0 || origin.z - high >= Step ) return 0;
		bool hasLedge = high - low >= Step;
		if ( hasLedge ) FindConnectedSurface( seed );

		float total = 0, weightedHeight = 0;
		for ( int i = 0; i < heights.Length; ++i )
		{
			if ( areas[i] <= 0 ) continue;
			float falloff = Math.Clamp( 2 - MathF.Abs( heights[i] - origin.z ) / Step, 0, 1 );
			float weight = areas[i] * falloff * falloff;
			if ( hasLedge ) weight *= connectivity[i];
			weightedHeight += heights[i] * weight;
			total += weight;
		}
		return total > 0 ? Math.Clamp( origin.z - weightedHeight / total, 0, 24 ) : 0;
	}

	static float GridStart( float point ) => point - point % Cell - HalfWidth - Cell / 2 + (point > 0 ? Cell : 0);
	static float Overlap( float center, float origin ) => MathF.Max( 0, MathF.Min( center + Cell / 2, origin + HalfWidth )
		- MathF.Max( center - Cell / 2, origin - HalfWidth ) );

	void FindConnectedSurface( int seed )
	{
		connectivity[seed] = MathF.Max( 0.01f, areas[seed] / (Cell * Cell) );
		queue[0] = seed;
		int count = 1;
		for ( int next = 0; next < count; ++next )
		{
			int i = queue[next];
			if ( i % Width > 0 ) Visit( i, i - 1, ref count );
			if ( i >= Width ) Visit( i, i - Width, ref count );
			if ( i % Width + 1 < Width ) Visit( i, i + 1, ref count );
			if ( i + Width < heights.Length ) Visit( i, i + Width, ref count );
		}
	}

	void Visit( int from, int to, ref int count )
	{
		if ( areas[to] <= 0 || connectivity[to] > 0 || MathF.Abs( heights[from] - heights[to] ) >= Step ) return;
		float coverage = MathF.Min( areas[from], areas[to] ) / (Cell * Cell);
		connectivity[to] = MathF.Min( connectivity[from], MathF.Max( 0.01f, coverage ) );
		queue[count++] = to;
	}
}
