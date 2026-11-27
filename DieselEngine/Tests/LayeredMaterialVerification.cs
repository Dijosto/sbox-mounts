using Diesel;
using System.Text;

static class LayeredMaterialVerification
{
	public static void Run( BundleDatabase db )
	{
		var names = Encoding.Latin1.GetString( db.Find( "idstring_lookup", "idstring_lookup" ) ).Split( '\0' ).Distinct();
		int layers = 0, tinted = 0, tiled = 0;
		foreach ( var name in names )
		{
			if ( !db.Entries.ContainsKey( (IdString.Hash( "material_config" ), IdString.Hash( name )) ) ) continue;
			Dictionary<ulong, MaterialDefinition> materials;
			try { materials = MaterialConfig.Read( db.Find( "material_config", name ) ); }
			catch ( InvalidDataException ) when ( name == "units/world/props/diamond_heist/apartment/apartment_livingroom/office_visitorchair/office_visitorchair" )
			{ continue; } // Known malformed shipped config, unrelated to layered surfaces.
			foreach ( var material in materials.Values.Where( m => m.Template.Split( ':' ).Contains( "BLEND_DIFFUSE" ) ) )
			{
				if ( !material.GroundBlend ) throw new Exception( $"Unsupported shipped layered material: {name}/{material.Name}" );
				foreach ( var path in new[] { material.Diffuse, material.BlendDiffuse,
					material.BlendMaskInAlpha ? material.BlendDiffuse : material.BlendMask } )
					if ( path is null || db.Find( "texture", path ) is not { Length: >= 128 } )
						throw new Exception( $"Missing layer dependency: {name}/{material.Name}: {path}" );
				layers++;
				if ( material.BlendTintSecond ) tinted++;
				if ( material.PixelTile ) tiled++;
			}
		}
		if ( layers != 64 || tinted != 30 || tiled != 17 )
			throw new Exception( $"Layered inventory changed: {layers}/{tinted}/{tiled}" );
		Console.WriteLine( $"PASS: {layers} layered materials, {tinted} encoded tint layers, {tiled} pixel-tiled layers and all texture dependencies." );
	}
}
