namespace Diesel;

public sealed partial class PaydayMount
{
	internal DecalCatalog DecalCatalog { get; private set; }
	readonly Dictionary<string, Texture> decalTextures = [];
	readonly Dictionary<string, DecalCatalog.Entry> environmentalDecals = [];
	void IndexEnvironmentalDecal( string config, ulong slot, MaterialDefinition material )
	{
		if ( !material.Template.StartsWith( "decal:" ) || string.IsNullOrEmpty( material.Diffuse ) ) return;
		string name = $"environment/{config}/{slot:x16}";
		environmentalDecals[name] = new( name, material.Diffuse, material.Normal,
			new Vector3( 16, 16, 4 ), new Vector3( 16, 16, 4 ), 0, 0, 0, 0,
			[new Vector4( 0, 0, 1, 1 )], material.Opacity );
	}
	void RegisterDecals( MountContext context )
	{
		DecalCatalog = new DecalCatalog( Database.Find( "decals", "settings/decals" ) );
		foreach ( var (name, entry) in environmentalDecals ) DecalCatalog.Entries.Add( name, entry );
		context.Add( ResourceType.GameResource, "settings/decals.pddecals", new PaydayDecalLibraryLoader() );
		foreach ( var entry in DecalCatalog.Entries.Values )
		{
			for ( int i = 0; i < entry.Rects.Length; i++ )
				context.Add( ResourceType.GameResource, $"decals/{entry.Name}/{i}.decal", new PaydayDecalLoader( entry, i ) );
			var prefab = new PaydayDecalPrefabLoader( entry ); prefab.Tags.Add( "entity" ); prefab.Tags.Add( "decal" );
			context.Add( ResourceType.PrefabFile, $"entities/decals/{entry.Name}.prefab", prefab );
		}
	}
	internal Texture DecalTexture( string path, Vector4 rect, bool normal, string opacity = null )
	{
		string key = $"{path}:{rect}:{normal}:{opacity}";
		if ( decalTextures.TryGetValue( key, out var cached ) ) return cached;
		var bytes = Database.Find( "texture", path ) ?? throw new InvalidDataException( $"Missing decal texture {path}" );
		using var source = DieselTextureLoader.LoadDds( bytes );
		var pixels = source.GetPixels();
		int x = (int)MathF.Round( rect.x * source.Width ), y = (int)MathF.Round( rect.y * source.Height );
		int width = Math.Max( 1, (int)MathF.Round( rect.z * source.Width ) ), height = Math.Max( 1, (int)MathF.Round( rect.w * source.Height ) );
		var output = new Color32[width * height];
		for ( int row = 0; row < height; row++ )
			Array.Copy( pixels, (y + row) * source.Width + x, output, row * width, width );
		if ( !normal && !string.IsNullOrEmpty( opacity ) )
		{
			using var mask = DieselTextureLoader.LoadDds( Database.Find( "texture", opacity )
				?? throw new InvalidDataException( $"Missing decal opacity {opacity}" ) );
			var alpha = mask.GetPixels();
			for ( int row = 0; row < height; row++ )
				for ( int col = 0; col < width; col++ )
				{
					int mx = Math.Clamp( (int)((rect.x + (col + .5f) / width * rect.z) * mask.Width), 0, mask.Width - 1 );
					int my = Math.Clamp( (int)((rect.y + (row + .5f) / height * rect.w) * mask.Height), 0, mask.Height - 1 );
					output[row * width + col] = ((Color)output[row * width + col]).WithAlpha( ((Color)alpha[my * mask.Width + mx]).r );
				}
		}
		if ( normal && DdsTexture.IsNormalRA( bytes ) )
			for ( int i = 0; i < output.Length; i++ )
			{
				var c = (Color)output[i];
				float nx = c.r * 2 - 1, ny = c.a * 2 - 1;
				output[i] = new Color( c.r, c.a, (MathF.Sqrt( Math.Max( 0, 1 - nx * nx - ny * ny ) ) + 1) * .5f, 1 );
			}
		return decalTextures[key] = Texture.Create( width, height ).WithData( output ).WithMips().Finish();
	}
}
