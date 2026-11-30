using Vec4 = System.Numerics.Vector4;

namespace RealVirtuality;

/// <summary>
/// Reads tile bindings and world-coordinate projection from binarized TerrainX materials.
/// </summary>
internal sealed record TerrainPalette( string Satellite, string Mask, TerrainPalette.Layer[] Ground, float ScaleU, float ScaleV, float OffsetU, float OffsetV, string SatelliteNormal = null )
{
	internal sealed record Layer( string Color, Vec4 ColorUV, string Normal, Vec4 NormalUV );

	static bool IsSatelliteNormal( string path ) =>
		path.EndsWith( "_no.paa", StringComparison.OrdinalIgnoreCase )
		|| path.EndsWith( "_nohq.paa", StringComparison.OrdinalIgnoreCase )
		|| path.EndsWith( "_nopx.paa", StringComparison.OrdinalIgnoreCase );

	/// <summary>
	/// Derives candidate satellite normal paths (e.g. <c>n_000_000_no.paa</c>) from a satellite colour tile path
	/// such as <c>s_000_000_lco.paa</c>.
	/// </summary>
	public static IEnumerable<string> DeriveSatelliteNormalPaths( string satellitePath )
	{
		if ( string.IsNullOrEmpty( satellitePath ) )
			yield break;

		int slash = satellitePath.LastIndexOf( '/' );
		var dir = slash >= 0 ? satellitePath[..(slash + 1)] : string.Empty;
		var file = slash >= 0 ? satellitePath[(slash + 1)..] : satellitePath;
		if ( !file.StartsWith( "s_", StringComparison.OrdinalIgnoreCase ) )
			yield break;

		var stem = file[2..];
		if ( stem.EndsWith( "_lco.paa", StringComparison.OrdinalIgnoreCase ) )
		{
			var prefix = dir + "n_" + stem[..^8];
			yield return prefix + "_no.paa";
			yield return prefix + "_nohq.paa";
			yield return prefix + "_lco.paa";
		}
		else if ( stem.EndsWith( "_co.paa", StringComparison.OrdinalIgnoreCase ) )
		{
			var prefix = dir + "n_" + stem[..^7];
			yield return prefix + "_no.paa";
			yield return prefix + "_nohq.paa";
		}
	}

	public static TerrainPalette Read( byte[] data )
	{
		var root = RvConfig.Read( data );
		var stages = new SortedDictionary<int, RvConfig>();
		foreach ( var (name, node) in root.Classes )
			if ( name.StartsWith( "Stage", StringComparison.OrdinalIgnoreCase ) && int.TryParse( name.AsSpan( 5 ), out int stage ) )
				stages[stage] = node;
		var ground = new Layer[6];
		Vec4 Transform( RvConfig binding )
		{
			var generator = root.Classes["TexGen" + (int)binding.Number( "texGen", 0 )];
			var t = generator.Classes["uvTransform"];
			return new( RvConfig.ToNumber( t.ArrayValue( "aside" )[0] ), RvConfig.ToNumber( t.ArrayValue( "up" )[1] ),
				RvConfig.ToNumber( t.ArrayValue( "pos" )[0] ), RvConfig.ToNumber( t.ArrayValue( "pos" )[1] ) );
		}
		// DayZ's ground textures carry alpha, so they are named _ca.
		static bool IsGroundColor( string path ) =>
			path.EndsWith( "_co.paa", StringComparison.OrdinalIgnoreCase ) || path.EndsWith( "_ca.paa", StringComparison.OrdinalIgnoreCase );

		static string Texture( RvConfig binding ) => binding?.Text( "texture" ) is { } texture ? RvUtility.ForwardSlashes( texture ) : null;

		string satellite = null, mask = null, satelliteNormal = null;
		foreach ( var (stage, binding) in stages )
		{
			var path = Texture( binding );
			if ( path is null )
				continue;
			if ( stage == 0 )
				satellite = path;
			else if ( stage == 1 )
			{
				if ( IsSatelliteNormal( path ) )
					satelliteNormal = path;
				else
					mask = path;
			}
			else if ( stage == 2 )
			{
				if ( IsSatelliteNormal( path ) )
					satelliteNormal = path;
				else if ( mask is null )
					mask = path;
			}
			// Mask channels select fixed normal/colour pairs (3/4, 5/6, ...).
			// A tile can omit any pair while retaining later slots.
			else if ( stage is >= 4 and <= 14 && stage % 2 == 0 && IsGroundColor( path ) )
			{
				stages.TryGetValue( stage - 1, out var previous );
				var normal = Texture( previous );
				if ( normal?.EndsWith( "_nopx.paa", StringComparison.OrdinalIgnoreCase ) != true )
					normal = null;
				ground[(stage - 4) / 2] = new( path, Transform( binding ), normal, normal is null ? default : Transform( previous ) );
			}
		}
		if ( !Array.Exists( ground, layer => layer is not null ) || satellite is null || mask is null )
			throw new InvalidDataException( "Incomplete TerrainX palette." );
		var texGen = root.Classes["TexGen3"];
		if ( texGen.Text( "uvSource" ) != "worldPos" )
			throw new InvalidDataException( "Unsupported terrain projection." );
		var uv = texGen.Classes["uvTransform"];
		float Axis( string name, int axis ) => RvConfig.ToNumber( uv.ArrayValue( name )[axis] );
		return new( satellite, mask, ground, Axis( "aside", 0 ), Axis( "dir", 1 ), Axis( "pos", 0 ), Axis( "pos", 1 ), satelliteNormal );
	}
}
