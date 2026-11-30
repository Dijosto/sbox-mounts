using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Vec2 = System.Numerics.Vector2;

namespace RealVirtuality;

/// <summary>
/// Terrain Builder road polylines, joined to their DBF attributes by record number.
/// </summary>
internal static class ShapeRoads
{
	internal sealed record Strip( Vec2[] Points, string Texture, float Width, int Order );
	readonly record struct RoadRow( int Type, int Order );
	sealed record RoadType( string Texture, float Width );

	public static List<Strip> Read( byte[] shape, byte[] attributes, byte[] library )
	{
		var types = ReadLibrary( library );
		var rows = ReadAttributes( attributes );

		using var r = new BinaryReader( new MemoryStream( shape ) );
		int BigEndian() => System.Buffers.Binary.BinaryPrimitives.ReverseEndianness( r.ReadInt32() );
		if ( BigEndian() != 9994 )
			throw new InvalidDataException( "Invalid road shapefile." );
		r.Skip( 96 );
		var strips = new List<Strip>();
		while ( r.BaseStream.Position < shape.Length )
		{
			int row = BigEndian() - 1;
			int words = BigEndian();
			long end = r.BaseStream.Position + 2L * words;
			if ( (uint)row >= rows.Length || end > shape.Length || end < r.BaseStream.Position + 4 )
				throw new InvalidDataException( "Invalid road shape record." );
			int kind = r.ReadInt32();
			if ( kind == 3 && rows[row] is { } road && types.TryGetValue( road.Type, out var type ) )
			{
				if ( end - r.BaseStream.Position < 40 )
					throw new InvalidDataException( "Incomplete road polyline." );
				r.Skip( 32 ); // Bounding box
				int parts = r.Count(), points = r.Count();
				if ( r.BaseStream.Position + parts * 4L + points * 16L > end )
					throw new InvalidDataException( "Incomplete road polyline." );
				var starts = new int[parts + 1];
				for ( int i = 0; i < parts; i++ )
					starts[i] = r.Count( points );
				starts[parts] = points;
				var xy = new Vec2[points];
				for ( int i = 0; i < points; i++ )
					xy[i] = new( (float)(r.ReadDouble() - 200000), (float)r.ReadDouble() ); // Terrain Builder map frame origin
				for ( int i = 0; i < parts; i++ )
					if ( starts[i + 1] - starts[i] >= 2 )
						strips.Add( new( xy[starts[i]..starts[i + 1]], type.Texture, type.Width, road.Order ) );
			}
			r.BaseStream.Position = end;
		}
		return strips.OrderBy( strip => strip.Order ).ToList();
	}

	static Dictionary<int, RoadType> ReadLibrary( byte[] library )
	{
		var types = new Dictionary<int, RoadType>();
		string config = Regex.Replace( Encoding.UTF8.GetString( library ), @"//[^\r\n]*|/\*[\s\S]*?\*/", "" );
		// Tanoa's road classes include color[] = { ... } alongside width and mainStrTex.
		foreach ( Match block in Regex.Matches( config, @"(?i)\bclass\s+Road(\d+)\s*\{((?:[^{}]|\{[^{}]*\})*)\}" ) )
		{
			string fields = block.Groups[2].Value;
			var width = Regex.Match( fields, @"(?i)\bwidth\s*=\s*([\d.]+)" );
			var texture = Regex.Match( fields, "(?i)\\bmainStrTex\\s*=\\s*\"([^\"]+)\"" );
			if ( texture.Success && float.TryParse( width.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out float metres )
				&& float.IsFinite( metres ) && metres > 0 && int.TryParse( block.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int id ) )
				types[id] = new( RvUtility.ForwardSlashes( texture.Groups[1].Value ), metres );
		}
		return types;
	}

	static RoadRow?[] ReadAttributes( byte[] attributes )
	{
		using var db = new BinaryReader( new MemoryStream( attributes ) );
		db.Skip( 4 );
		int records = db.Count();
		int header = db.ReadUInt16(), stride = db.ReadUInt16();
		db.Skip( 20 );
		var columns = new Dictionary<string, (int Offset, int Size)>( StringComparer.OrdinalIgnoreCase );
		int offset = 1;
		// The descriptors end at a 0x0D byte, which can be followed by more header.
		while ( db.BaseStream.Position + 32 <= Math.Min( header, attributes.Length ) && attributes[db.BaseStream.Position] != 0x0D )
		{
			string name = Encoding.ASCII.GetString( db.ReadBytes( 11 ) ).TrimEnd( (char)0 );
			db.Skip( 5 );
			int size = db.ReadByte();
			db.Skip( 15 );
			columns[name] = (offset, size);
			offset += size;
		}
		if ( offset > stride || header + (long)records * stride > attributes.Length || !columns.ContainsKey( "ID" ) )
			throw new InvalidDataException( "Invalid road attribute table." );
		int Attribute( int row, string name )
		{
			if ( !columns.TryGetValue( name, out var col ) )
				return 0;
			var text = Encoding.ASCII.GetString( attributes, header + row * stride + col.Offset, col.Size );
			return int.TryParse( text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int value ) ? value : 0;
		}

		var rows = new RoadRow?[records];
		for ( int row = 0; row < records; row++ )
			if ( attributes[header + row * stride] != '*' )
				rows[row] = new( Attribute( row, "ID" ), Attribute( row, "ORDER" ) );
		return rows;
	}
}
