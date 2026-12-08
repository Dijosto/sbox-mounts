using System;
using Doom.Wad;

namespace Doom;

partial class Automap
{
	// Walk each sightline front to back through the BSP. A closed opening hides the leaves behind it.
	private void Survey( Vector2 origin, Vector2 facing, float fov )
	{
		float halfWidth = MathF.Tan( Math.Clamp( fov, 5, 160 ) * MathF.PI / 360 );
		var right = new Vector2( facing.y, -facing.x ) * halfWidth;
		float distance = (extent.Length + (origin - center).Length + 1);
		int root = map.Nodes.Count == 0 ? Node.SubsectorFlag : map.Nodes.Count - 1;
		for ( int i = 0; i <= 48; i++ )
			Visit( root, origin, origin + (facing + right * (i / 24f - 1)) * distance, 0 );
	}

	private bool Visit( int child, Vector2 from, Vector2 to, int depth )
	{
		if ( (child & Node.SubsectorFlag) != 0 )
			return VisitLeaf( child & ~Node.SubsectorFlag, from, to );
		if ( child >= map.Nodes.Count || depth >= 96 ) return false;
		var n = map.Nodes[child];
		var a = n.DX * (from.y - n.Y) - n.DY * (from.x - n.X);
		var b = n.DX * (to.y - n.Y) - n.DY * (to.x - n.X);
		int near = a < 0 ? n.RightChild : n.LeftChild;
		if ( (a < 0) == (b < 0) ) return Visit( near, from, to, depth + 1 );
		var middle = from + (to - from) * (a / (a - b));
		return Visit( near, from, middle, depth + 1 ) || Visit( a < 0 ? n.LeftChild : n.RightChild, middle, to, depth + 1 );
	}

	private bool VisitLeaf( int leaf, Vector2 from, Vector2 to )
	{
		if ( leaf >= map.Subsectors.Count ) return false;
		var sub = map.Subsectors[leaf];
		var ray = to - from;
		int end = Math.Min( map.Segs.Count, sub.FirstSeg + sub.SegCount );
		for ( int i = sub.FirstSeg; i < end; ++i )
		{
			var seg = map.Segs[i];
			if ( seg.Linedef >= explored.Length || seg.StartVertex >= map.Vertexes.Count || seg.EndVertex >= map.Vertexes.Count ) continue;
			var p = map.Vertexes[seg.StartVertex];
			var q = map.Vertexes[seg.EndVertex];
			var edge = new Vector2( q.X - p.X, q.Y - p.Y );
			var delta = new Vector2( p.X - from.x, p.Y - from.y );
			float cross = ray.x * edge.y - ray.y * edge.x;
			if ( cross >= 0 ) continue;
			float t = (delta.x * edge.y - delta.y * edge.x) / cross;
			float u = (delta.x * ray.y - delta.y * ray.x) / cross;
			if ( t < -0.001f || t > 1.001f || u < 0 || u > 1 ) continue;
			explored[seg.Linedef] = true;
			var line = map.Linedefs[seg.Linedef];
			if ( line.LeftSidedef >= map.Sidedefs.Count || line.RightSidedef >= map.Sidedefs.Count ) return true;
			int front = map.Sidedefs[line.RightSidedef].Sector, back = map.Sidedefs[line.LeftSidedef].Sector;
			if ( front >= map.Sectors.Count || back >= map.Sectors.Count ) return true;
			if ( Math.Min( heights[front].Ceiling, heights[back].Ceiling ) <= Math.Max( heights[front].Floor, heights[back].Floor ) ) return true;
		}
		return false;
	}
}
