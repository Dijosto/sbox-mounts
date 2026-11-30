namespace RealVirtuality;

/// <summary>
/// Registers every indexed file with the mount system.
/// </summary>
public abstract partial class RvGameMount
{
	internal bool HasSky => Profile.SkyDisc is not null && Find( Profile.SkyDisc ) is not null;

	/// <summary>
	/// The sky comes with a panorama of painted mountains along its horizon.
	/// </summary>
	internal bool HasPaintedHorizon => HasSky && Find( SkyLoader.HorizonPath( Profile.SkyDisc ) ) is not null;
	internal bool HasSea => Profile.WaterNormal is not null && Find( Profile.WaterNormal ) is not null;

	void RegisterAssets( MountContext context )
	{
		if ( HasSky )
			context.Add( ResourceType.Material, "environment/sky", new SkyLoader( Profile.SkyDisc ) );

		// What distance fog takes its colour from: the same sky without the painted mountains.
		if ( HasPaintedHorizon )
			context.Add( ResourceType.Material, "environment/sky_haze", new SkyLoader( Profile.SkyDisc, mountains: false ) );

		if ( HasSea )
			context.Add( ResourceType.Material, "environment/sea", new SeaLoader( Profile.WaterNormal ) );

		foreach ( var (path, asset) in assets.OrderBy( entry => entry.Key, StringComparer.Ordinal ) )
		{
			switch ( Path.GetExtension( path ) )
			{
				case ".ogg":
					context.Add( ResourceType.Sound, path, new OggLoader( asset ) );
					break;

				case ".wss":
					context.Add( ResourceType.Sound, path, new WssLoader( asset ) );
					break;

				case ".paa":
				case ".pac":
					context.Add( ResourceType.Texture, path, new TextureLoader( path ) );
					break;

				case ".png":
					context.Add( ResourceType.Texture, path, new PngLoader( asset ) );
					break;

				case ".p3d":
					if ( !asset.IsEmpty )
						context.Add( ResourceType.Model, path, new ModelLoader( asset, path ) { Flags = asset.ModelFlags } );
					break;

			}
		}
	}

	void RegisterWorlds( MountContext context )
	{
		var names = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
		foreach ( var (path, asset) in assets.Where( entry => entry.Key.EndsWith( ".wrp", StringComparison.OrdinalIgnoreCase ) ).OrderBy( entry => entry.Key, StringComparer.Ordinal ) )
			RegisterWorld( context, path, asset, names );
	}

	void RegisterWorld( MountContext context, string path, ArchiveAsset asset, HashSet<string> names )
	{
		// An island is named after its WRP. A second one with the same file name keeps its folder.
		var name = Path.GetFileNameWithoutExtension( path );
		var profile = Profile.World( name );
		if ( !names.Add( name ) )
			name = path[..^4];

		var source = new WorldSource( asset, path, profile );
		var weatherMaps = Definitions.Worlds.Class( path, "EnvMaps" )?.Classes.Values
			.Where( row => row.Text( "texture" ) is { Length: > 0 } && row.Field( "overcast" ) is not null )
			.Select( row => (Path: RvUtility.RelativePath( row.Text( "texture" ) ), Cover: row.Number( "overcast", 0f )) )
			.Where( row => Find( row.Path ) is not null ).OrderBy( row => row.Cover )
			.DistinctBy( row => row.Cover ).ToArray() ?? [];

		string environment = RvUtility.PathFolder( path ) + "data/env_land_clearsky_ca.paa";
		if ( Find( environment ) is null && Profile.FallbackEnvironment is not null )
			environment = Profile.FallbackEnvironment;
		if ( weatherMaps.Length > 0 )
			environment = weatherMaps[0].Path;

		// An island with no panorama of its own is lit by its sky and its ground instead.
		bool hasEnvironment = Find( environment ) is not null;
		if ( hasEnvironment || HasSky )
			context.Add( ResourceType.Texture, $"environment/{name}_reflection", new ReflectionLoader( hasEnvironment ? environment : null, source ) );
		for ( int i = 1; i < weatherMaps.Length; i++ )
			context.Add( ResourceType.Texture, $"environment/{name}_reflection_{i}", new ReflectionLoader( weatherMaps[i].Path, source ) );

		string material = $"terrain/{name}";
		context.Add( ResourceType.Material, material, new WorldMaterialLoader( source ) );

		if ( HasSea )
			context.Add( ResourceType.Material, $"environment/{name}_sea", new WorldSeaLoader( source ) );

		context.Add( ResourceType.Scene, $"maps/{name}", new WorldSceneLoader( source, name, material, hasEnvironment, weatherMaps.Select( row => row.Cover ).ToArray() ) );
	}

	/// <summary>
	/// A config sound path with its extension restored. Samples are named without one
	/// and may be either of the two formats.
	/// </summary>
	internal string SoundPath( string file )
	{
		file = RvUtility.NormalizePath( file );
		// A zero-byte CorePatch stub of one format doesn't hide a real file in the other.
		if ( !Path.HasExtension( file ) )
			file += FindContent( file + ".wss" ) is not null || (Find( file + ".wss" ) is not null && Find( file + ".ogg" ) is null) ? ".wss" : ".ogg";

		return file;
	}

	/// <summary>
	/// Register a config sound sample as a sound event. Returns its resource path, or null when the sample can't be used.
	/// </summary>
	string RegisterSound( MountContext context, string key, object[] sample, bool requireContent )
	{
		if ( SoundSample.Read( this, sample, requireContent ) is not { } sound )
			return null;

		context.Add( ResourceType.GameResource, key, new SoundEventLoader( [sound.File], sound.Volume, sound.Pitch, sound.Distance ) );
		return $"mount://{Ident}/{key}";
	}
}

/// <summary>
/// A config sound sample: { file, volume, pitch, distance in metres }.
/// </summary>
internal readonly record struct SoundSample( string File, float Volume, float Pitch, float Distance )
{
	/// <param name="requireContent">Skip samples whose file exists only as an empty placeholder.</param>
	public static SoundSample? Read( RvGameMount mount, object[] sample, bool requireContent )
	{
		if ( sample is not [string file, var volume, var pitch, var distance, ..] || string.IsNullOrWhiteSpace( file ) )
			return null;

		file = mount.SoundPath( file );
		if ( (requireContent ? mount.FindContent( file ) : mount.Find( file )) is null )
			return null;

		return new( file, Level( volume ), Level( pitch ), RvConfig.ToNumber( distance ) );
	}

	/// <summary>
	/// A volume or pitch. Configs may give it in decibels, as "db-10", which the binarizer leaves as text.
	/// </summary>
	static float Level( object value )
	{
		if ( value is string text && text.TrimStart().StartsWith( "db", StringComparison.OrdinalIgnoreCase ) )
			return MathF.Pow( 10, RvArithmetic.Evaluate( text.TrimStart()[2..] ) / 20 );

		return RvConfig.ToNumber( value, 1 );
	}
}
