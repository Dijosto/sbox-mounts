using Sandbox;
using System;
using System.Text.Json;

namespace CounterStrike2;

internal static class StaticParticleCable
{
	static readonly JsonSerializerOptions PathOptions = new() { AllowTrailingCommas = true };

	public static bool TryCreate( GameObject entity, MapLoader.ObjectEntry data )
	{
		if ( data.GetString( "effect_name" ) != "particles/entity/path_particle_cable_static.vpcf" ) return false;
		if ( !data.GetValue( "start_active", true ) ) return true;

		// This effect takes its pinned endpoints and radius scale from the path snapshot.
		float[][] nodes;
		float[] scales;
		bool[] pins;
		try
		{
			nodes = JsonSerializer.Deserialize<float[][]>( data.GetString( "pathNodes", "[]" ), PathOptions );
			scales = JsonSerializer.Deserialize<float[]>( data.GetString( "pathNodeRadiusScales", "[]" ), PathOptions );
			pins = JsonSerializer.Deserialize<bool[]>( data.GetString( "pathNodePinsEnabled", "[]" ), PathOptions );
		}
		catch ( JsonException ) { return false; }

		if ( nodes is not [{ Length: 9 } first, { Length: 9 } last] || pins is not [true, true] || scales is not { Length: 2 } ) return false;
		var start = new Vector3( first[0], first[1], first[2] );
		var end = new Vector3( last[0], last[1], last[2] );
		var chord = (end - start) / 3;
		if ( !new Vector3( first[6], first[7], first[8] ).AlmostEqual( chord, 0.001f )
			|| !new Vector3( last[3], last[4], last[5] ).AlmostEqual( -chord, 0.001f ) ) return false;

		var length = start.Distance( end );
		float spacing = data.GetValue( "particle_spacing", 32f );
		float radius = data.GetValue( "radius", 4f );
		float slack = data.GetValue( "slack", 0.5f );
		if ( !float.IsFinite( length ) || length <= 0 || !float.IsFinite( spacing ) || spacing <= 0
			|| !float.IsFinite( length * slack ) || slack < 0 || radius <= 0
			|| !float.IsFinite( radius * scales[0] ) || !float.IsFinite( radius * scales[1] ) || scales[0] < 0 || scales[1] < 0 ) return false;

		var material = Material.Load( "mount://cs2/materials/cable/csgo_placeholder_cable.vmat" );
		var mesh = CreateSpan( start, end, spacing, slack, radius * scales[0], radius * scales[1], material );
		var renderer = entity.AddComponent<ModelRenderer>();
		renderer.Model = Model.Builder.WithName( "Static particle cable" ).AddMesh( mesh ).Create();
		renderer.Tint = data.GetValue( "color_tint", Color.White );
		entity.NetworkMode = NetworkMode.Never;
		return true;
	}

	// A static span reaches equilibrium under gravity. Sample the catenary once at the
	// authored particle spacing. No particle update or render-time mesh rebuild is needed.
	static Mesh CreateSpan( Vector3 start, Vector3 end, float spacing, float slack, float r0, float r1, Material material )
	{
		var delta = end - start;
		var length = delta.Length;
		double horizontal = delta.WithZ( 0 ).Length;
		double freeLength = Math.Max( length, length * slack );
		double a = 0, center = 0;
		if ( freeLength > length && horizontal > 0.001 )
		{
			double ratio = Math.Sqrt( freeLength * freeLength - (double)delta.z * delta.z ) / horizontal;
			double lo = 0, hi = 1;
			while ( Math.Sinh( hi ) / hi < ratio ) hi *= 2;
			for ( int i = 0; i < 32; i++ )
			{
				double mid = (lo + hi) / 2;
				if ( Math.Sinh( mid ) / mid < ratio ) lo = mid;
				else hi = mid;
			}
			a = horizontal / (lo + hi);
			center = horizontal / 2 - a * Math.Atanh( delta.z / freeLength );
		}

		const int sides = 4;
		int segments = Math.Clamp( (int)MathF.Ceiling( length / spacing ), 1, 1024 );
		var vertices = new Vertex[(segments + 1) * (sides + 1)];
		var indices = new int[segments * sides * 6];
		var side = horizontal > 0.001 ? Vector3.Up.Cross( delta ).Normal : Vector3.Right;
		var bounds = new BBox( start, start );
		int index = 0;
		for ( int i = 0; i <= segments; i++ )
		{
			float t = (float)i / segments;
			var point = start + delta * t;
			var tangent = delta;
			if ( a > 0 )
			{
				double x = (t * horizontal - center) / a;
				if ( i > 0 && i < segments ) point.z = start.z + (float)(a * (Math.Cosh( x ) - Math.Cosh( center / a )));
				tangent.z = (float)(horizontal * Math.Sinh( x ));
			}
			tangent = tangent.Normal;
			var up = tangent.Cross( side );
			float radius = r0 + t * (r1 - r0);
			for ( int j = 0; j <= sides; j++ )
			{
				float angle = MathF.Tau * j / sides;
				var normal = side * MathF.Cos( angle ) + up * MathF.Sin( angle );
				var position = point + radius * normal;
				bounds = bounds.AddPoint( position );
				int v = i * (sides + 1) + j;
				vertices[v] = new Vertex( position, normal, tangent, new Vector4( i * 0.25f, (float)j / sides, 0, 0 ) );
				if ( i == segments || j == sides ) continue;
				int next = v + sides + 1;
				indices[index++] = v;
				indices[index++] = next;
				indices[index++] = v + 1;
				indices[index++] = v + 1;
				indices[index++] = next;
				indices[index++] = next + 1;
			}
		}
		var mesh = new Mesh( material ) { Bounds = bounds };
		mesh.CreateVertexBuffer( vertices.Length, vertices );
		mesh.CreateIndexBuffer( indices.Length, indices );
		return mesh;
	}
}
