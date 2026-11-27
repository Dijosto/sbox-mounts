using Diesel;
using System.Text;

static class SurfaceVerification
{
	public static void Run( BundleDatabase db )
	{
		var names = Encoding.Latin1.GetString( db.Find( "idstring_lookup", "idstring_lookup" ) ).Split( '\0' ).Distinct();
		int authored = 0;
		var categories = new HashSet<string>();
		foreach ( var name in names.Where( n => db.Entries.ContainsKey( (IdString.Hash( "material_config" ), IdString.Hash( n )) ) ) )
		{
			Dictionary<ulong, MaterialDefinition> definitions;
			try { definitions = MaterialConfig.Read( db.Find( "material_config", name ) ); }
			catch ( InvalidDataException ) { continue; } // The shipped malformed config is covered by the main regression.
			foreach ( var material in definitions.Values.Where( m => !string.IsNullOrEmpty( m.DecalMaterial ) ) )
			{
				authored++;
				categories.Add( SurfaceMapping.Resolve( material.DecalMaterial ) );
			}
		}
		if ( authored < 900 || !new[] { "glass", "metal.sheet", "wood", "fabric", "plastic" }.All( categories.Contains ) )
			throw new Exception( "Authored hit-response material inventory is incomplete." );
		var config = MaterialConfig.Read( Encoding.UTF8.GetBytes( "<materials><material name='pane' decal_material='glass_breakable'/></materials>" ) );
		if ( config[IdString.Hash( "pane" )].DecalMaterial != "glass_breakable"
			|| SurfaceMapping.Resolve( "unknown" ) != "default" || SurfaceMapping.Resolve( null ) != "default" )
			throw new Exception( "Original surface identity/fallback was lost." );
		Console.WriteLine( $"PASS: {authored} authored hit-response materials, {categories.Count} native surface categories; identity and unknown fallback." );
	}
}
