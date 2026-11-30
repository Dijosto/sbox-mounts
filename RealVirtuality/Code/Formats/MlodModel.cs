using Vec2 = System.Numerics.Vector2;
using Vec3 = System.Numerics.Vector3;

namespace RealVirtuality;

/// <summary>
/// The editable P3D format, which a few retail models are still stored in.
/// </summary>
internal sealed class MlodModel
{
	internal sealed record Lod( float Resolution, OdolModel.MeshData Mesh, List<int[]> Hulls, Dictionary<string, int> Points );
	public Lod[] Lods { get; }
	public float Mass { get; private set; }

	public MlodModel( BinaryReader reader, IReadOnlyDictionary<string, string> textureOverrides )
	{
		if ( reader.ReadUInt32() != 257 )
			throw new InvalidDataException( "Unsupported MLOD version." );
		Lods = new Lod[reader.Count( 128 )];
		for ( int i = 0; i < Lods.Length; i++ )
			Lods[i] = ReadLod( reader, textureOverrides );
	}

	Lod ReadLod( BinaryReader r, IReadOnlyDictionary<string, string> textureOverrides )
	{
		if ( r.ReadUInt32() != 0x4d443350 || r.ReadUInt32() != 28 || r.ReadUInt32() != 256 )
			throw new InvalidDataException( "Expected MLOD P3DM level." );
		int pointCount = r.Count(), normalCount = r.Count(), faceCount = r.Count();
		r.Skip( 4 );
		var points = new List<Vec3>( pointCount );
		for ( int i = 0; i < pointCount; i++ )
		{
			points.Add( r.Triple() );
			r.Skip( 4 );
		}
		var sourceNormals = new Vec3[normalCount];
		for ( int i = 0; i < normalCount; i++ )
			sourceNormals[i] = r.Triple();

		// Keep the original point indices for memory selections and convex components.
		// Render corners carry independent normals and UVs on either side of a seam.
		var normals = new List<Vec3>( new Vec3[pointCount] );
		var uv = new List<Vec2>( new Vec2[pointCount] );
		var indices = new List<int>();
		var sections = new List<OdolModel.Section>();
		for ( int i = 0; i < faceCount; i++ )
		{
			int sides = r.Count( 4 );
			if ( sides < 3 )
				throw new InvalidDataException( "Invalid MLOD polygon." );
			int start = points.Count, first = indices.Count;
			for ( int j = 0; j < sides; j++ )
			{
				points.Add( points[r.Count( pointCount - 1 )] );
				normals.Add( sourceNormals[r.Count( normalCount - 1 )] );
				uv.Add( new( r.ReadSingle(), r.ReadSingle() ) );
			}
			r.Skip( (4 - sides) * 16 + 4 );
			string texture = RvUtility.NormalizePath( r.CString() );
			r.CString(); // External RVMAT path; these retail visual faces use the default surface.
			indices.AddRange( [start, start + 1, start + 2] );
			if ( sides == 4 )
				indices.AddRange( [start, start + 2, start + 3] );
			// Variant selection tags follow the polygons and address them by face index.
			if ( textureOverrides is null && sections.Count > 0 && sections[^1].Texture == texture )
				sections[^1] = sections[^1] with { End = indices.Count };
			else
				sections.Add( new( first, indices.Count, texture, null ) );
		}

		if ( r.ReadUInt32() != 0x47474154 )
			throw new InvalidDataException( "Missing MLOD tags." );
		var hulls = new List<int[]>();
		var selections = new Dictionary<string, int>( StringComparer.OrdinalIgnoreCase );
		var uv1 = uv;
		float mass = 0;
		while ( true )
		{
			bool active = r.ReadBoolean();
			string name = r.CString();
			int length = r.Count( (int)Math.Min( int.MaxValue, r.BaseStream.Length - r.BaseStream.Position ) );
			long start = r.BaseStream.Position;
			if ( active && name == "#EndOfFile#" && length == 0 )
				break;
			if ( active && name == "#Mass#" && length == pointCount * 4 )
				for ( int i = 0; i < pointCount; i++ )
					mass += r.ReadSingle();
			else if ( active && name == "#UVSet#" && length == 4 + (points.Count - pointCount) * 8 )
			{
				int set = r.ReadInt32();
				if ( set == 1 )
					uv1 = new( uv );
				if ( set == 0 || set == 1 )
				{
					var dest = set == 0 ? uv : uv1;
					for ( int i = pointCount; i < points.Count; i++ )
						dest[i] = new( r.ReadSingle(), r.ReadSingle() );
				}
			}
			else if ( active && !name.StartsWith( '#' ) && length == pointCount + faceCount )
			{
				bool component = name.StartsWith( "component", StringComparison.OrdinalIgnoreCase ) && uint.TryParse( name.AsSpan( 9 ), out _ );
				var members = component ? new List<int>() : null;
				int selected = 0, index = 0;
				for ( int i = 0; i < pointCount; i++ )
				{
					if ( r.ReadByte() == 0 )
						continue;
					selected++;
					index = i;
					members?.Add( i );
				}
				if ( selected == 1 )
					selections[name] = index;
				if ( component && members is { Count: >= 4 } )
					hulls.Add( members.ToArray() );
				if ( textureOverrides is not null && textureOverrides.TryGetValue( name, out var replacement ) )
					for ( int i = 0; i < faceCount; i++ )
					{
						if ( r.ReadByte() != 0 )
							sections[i] = sections[i] with { Texture = replacement };
					}
			}
			r.Skip( start + length - r.BaseStream.Position );
		}
		// Restore material runs after applying the per-face selection masks.
		if ( textureOverrides is not null && sections.Count > 1 )
		{
			int last = 0;
			for ( int i = 1; i < sections.Count; i++ )
			{
				var face = sections[i];
				if ( sections[last].Texture == face.Texture )
					sections[last] = sections[last] with { End = face.End };
				else
					sections[++last] = face;
			}
			sections.RemoveRange( last + 1, sections.Count - last - 1 );
		}
		float resolution = r.ReadSingle();
		if ( resolution == 1e13f )
			Mass = mass;
		var texcoords = uv.ToArray();
		var mesh = new OdolModel.MeshData( points.ToArray(), normals.ToArray(), texcoords, uv1 == uv ? texcoords : uv1.ToArray(),
			indices.ToArray(), sections.ToArray(), false, null )
		{ Proxies = [] };
		return new( resolution, mesh, hulls, selections );
	}
}
