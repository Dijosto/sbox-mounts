using Diesel;

static class DecalVerification
{
	public static void Run( BundleDatabase db )
	{
		var catalog = new DecalCatalog( db.Find( "decals", "settings/decals" ) );
		if ( catalog.Entries.Count != 19 || catalog.Entries.Values.Sum( e => e.Rects.Length ) != 76 || catalog.Responses.Count != 66 )
			throw new Exception( "Original decal inventory changed." );
		foreach ( var path in catalog.Entries.Values.SelectMany( e => new[] { e.Color, e.Normal } ).Distinct() )
		{
			var data = db.Find( "texture", path );
			if ( data is null || data.Length < 128 || BitConverter.ToUInt32( data, 0 ) != 0x20534444 )
				throw new Exception( $"Missing decal DDS dependency: {path}" );
		}
		var wood = catalog.Entries["bullet_hit_wood"];
		if ( MathF.Abs( wood.MinSize.x - 8 * Coordinates.Scale ) > .0001f || wood.Sustain != 20 || wood.Release != 2 )
			throw new Exception( "Authored decal size/lifetime lost." );
		if ( catalog.Responses.Single( r => r.Material == "wood" && r.Event == "bullet_hit" ).Decal != wood.Name
			|| catalog.Responses.Single( r => r.Material == "flesh" && r.Event == "bullet_hit" ).Decal != "blank"
			|| !catalog.SourceXml.Contains( "</decal_type\n" ) && !catalog.SourceXml.Contains( "</decal_type\r" ) )
			throw new Exception( "Response mapping, blank response or original malformed source retention failed." );
		Console.WriteLine( "PASS: 19 decal types, 76 atlas variants, 66 responses, original textures, sizes, lifetimes and source retention." );
	}
}
