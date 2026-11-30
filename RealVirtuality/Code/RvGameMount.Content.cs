using System.Collections.Concurrent;
using Vec3 = System.Numerics.Vector3;

namespace RealVirtuality;

/// <summary>
/// Shared lookups the loaders build on: textures, materials, impact surfaces and character data.
/// </summary>
public abstract partial class RvGameMount
{
	// Models can load on several threads at once. A race builds an entry twice, and the first one stored is kept.
	readonly ConcurrentDictionary<string, Material> surfaces = new( StringComparer.OrdinalIgnoreCase );
	readonly ConcurrentDictionary<string, ObjectSurface.Image> images = new( StringComparer.OrdinalIgnoreCase );
	readonly ConcurrentDictionary<string, RvExpression> expressions = new( StringComparer.OrdinalIgnoreCase );
	readonly ConcurrentDictionary<string, Vec3> modelCenters = new( StringComparer.OrdinalIgnoreCase );
	Dictionary<string, Vec3> characterPivots;
	ConcurrentDictionary<string, string> impactSurfaces = new( StringComparer.OrdinalIgnoreCase );

	void ResetContent()
	{
		// Workers still decoding for the previous content must not add to the next.
		lifetime.Cancel();
		lifetime = new();

		assets.Clear();
		Definitions = new();
		surfaces.Clear();
		images.Clear();
		decoding.Clear();
		warming.Clear();
		expressions.Clear();
		modelCenters.Clear();
		characterPivots = null;
		impactSurfaces = new( StringComparer.OrdinalIgnoreCase );
	}

	/// <summary>
	/// Procedural textures are described by their path rather than stored in an archive.
	/// </summary>
	internal bool HasTexture( string path ) => path.StartsWith( '#' ) || Find( path ) is not null;

	internal Texture TextureFor( string path ) => ImageFor( path ).Texture;

	internal ObjectSurface.Image ImageFor( string path )
	{
		if ( images.TryGetValue( path, out var image ) )
			return image;

		image = ObjectSurface.ReadTexture( this, path, TakeDecoded( path ) );
		var stored = images.GetOrAdd( path, image );

		// Another thread uploaded the same texture first. Ours is unused, unless it is a shared default.
		if ( stored != image && image.Texture != stored.Texture && image.Texture != Texture.White )
			image.Texture?.Dispose();

		return stored;
	}

	/// <summary>
	/// The material for a model section: a plain textured surface, or one built from its RVMAT.
	/// </summary>
	internal Material Surface( string path, OdolModel.ModelMaterial source = null, bool nightLampFixture = false, bool buildingModel = false )
	{
		if ( source is null )
		{
			if ( !surfaces.TryGetValue( path, out var plain ) )
				plain = surfaces.GetOrAdd( path, ObjectSurface.Load( this, path ) );

			return plain;
		}

		string key = source.Kind == OdolModel.MaterialKind.Layered ? source.Name : $"{source.Kind}/{source.Name}/{path}";

		// Street lamps and taxiway edge lamps glow at dusk/night without lighting up daytime.
		if ( nightLampFixture && source.Kind is OdolModel.MaterialKind.Basic or OdolModel.MaterialKind.Super or OdolModel.MaterialKind.Glass )
		{
			string texFile = Path.GetFileNameWithoutExtension( path );
			string matFile = Path.GetFileNameWithoutExtension( source.Name );
			bool isBulb = source.Emissive != Vec3.Zero
				|| source.Kind == OdolModel.MaterialKind.Glass
				|| texFile.Contains( "glass", StringComparison.OrdinalIgnoreCase )
				|| texFile.Contains( "bulb", StringComparison.OrdinalIgnoreCase )
				|| texFile.Contains( "zarovka", StringComparison.OrdinalIgnoreCase )
				|| texFile.Contains( "svetlo", StringComparison.OrdinalIgnoreCase )
				|| texFile.Contains( "lens", StringComparison.OrdinalIgnoreCase )
				|| matFile.Contains( "glass", StringComparison.OrdinalIgnoreCase )
				|| matFile.Contains( "bulb", StringComparison.OrdinalIgnoreCase )
				|| matFile.Contains( "zarovka", StringComparison.OrdinalIgnoreCase )
				|| matFile.Contains( "svetlo", StringComparison.OrdinalIgnoreCase )
				|| matFile.Contains( "lens", StringComparison.OrdinalIgnoreCase );

			if ( isBulb )
			{
				string lampKey = $"lamp/{key}";
				if ( !surfaces.TryGetValue( lampKey, out var lamp ) )
				{
					lamp = Surface( path, source ).CreateCopy();
					lamp.Set( "g_flAirfieldLamp", 1f );
					if ( source.Emissive == Vec3.Zero )
						lamp.Set( "g_vEmissive", new Vector3( 2.4f, 1.65f, 0.75f ) );
					lamp = surfaces.GetOrAdd( lampKey, lamp );
				}

				return lamp;
			}
		}

		if ( buildingModel && source.Kind is OdolModel.MaterialKind.Glass or OdolModel.MaterialKind.Basic or OdolModel.MaterialKind.Super )
		{
			string texFile = Path.GetFileNameWithoutExtension( path );
			string matFile = Path.GetFileNameWithoutExtension( source.Name );
			bool isWindow = source.Kind == OdolModel.MaterialKind.Glass
				|| texFile.Contains( "window", StringComparison.OrdinalIgnoreCase )
				|| texFile.Contains( "okno", StringComparison.OrdinalIgnoreCase )
				|| texFile.Contains( "sklo", StringComparison.OrdinalIgnoreCase )
				|| texFile.Contains( "glass", StringComparison.OrdinalIgnoreCase )
				|| matFile.Contains( "window", StringComparison.OrdinalIgnoreCase )
				|| matFile.Contains( "okno", StringComparison.OrdinalIgnoreCase )
				|| matFile.Contains( "sklo", StringComparison.OrdinalIgnoreCase )
				|| matFile.Contains( "glass", StringComparison.OrdinalIgnoreCase );

			if ( isWindow )
			{
				string winKey = $"window/{key}";
				if ( !surfaces.TryGetValue( winKey, out var win ) )
				{
					win = Surface( path, source ).CreateCopy();
					win.Set( "g_flNightWindowGlow", 1f );
					win = surfaces.GetOrAdd( winKey, win );
				}

				return win;
			}
		}

		if ( !surfaces.TryGetValue( key, out var material ) )
			material = surfaces.GetOrAdd( key, ObjectSurface.Create( this, path, source ) );

		return material;
	}

	/// <summary>
	/// Where a model's vertices are measured from, relative to its origin.
	/// </summary>
	internal Vec3 ModelCenter( string path )
	{
		if ( !modelCenters.TryGetValue( path, out var center ) )
			center = modelCenters.GetOrAdd( path, new OdolModel( Read( path ) ).ModelCenter );

		return center;
	}

	internal CharacterFaces.Face FaceFor( string path ) => Definitions.Faces.For( path, Profile.DefaultFaceType );

	internal RvExpression ExpressionFor( string path )
	{
		if ( path is null || Find( path ) is not { } asset )
			return null;

		if ( !expressions.TryGetValue( path, out var pose ) )
			pose = expressions.GetOrAdd( path, new RvExpression( asset.Read() ) );

		return pose;
	}

	/// <summary>
	/// Bone pivots of the human skeleton every soldier shares, from the game's pivot model.
	/// </summary>
	internal IReadOnlyDictionary<string, Vec3> CharacterPivots()
	{
		if ( characterPivots is not null )
			return characterPivots;

		var points = new Dictionary<string, Vec3>( StringComparer.OrdinalIgnoreCase );

		if ( Profile.CharacterPivots is { } path && Find( path ) is { } asset )
		{
			var model = new OdolModel( asset.Read() );
			foreach ( var (name, point) in model.ReadMemoryPoints() )
				points[name] = point;
		}

		return characterPivots = points;
	}

	/// <summary>
	/// The engine surface for a BISURF physical material, or null when it has no counterpart.
	/// </summary>
	internal string ImpactSurface( string path )
	{
		if ( string.IsNullOrEmpty( path ) )
			return null;

		var cache = impactSurfaces;
		if ( cache.TryGetValue( path, out var surface ) )
			return surface;

		// PBO I/O on a collision worker must not hold a lock needed by visual model loading.
		return cache.GetOrAdd( path, ReadImpactSurface( path ) );
	}

	string ReadImpactSurface( string path )
	{
		if ( Find( path ) is not { } asset )
			return null;

		try
		{
			var config = RvConfig.Read( asset.Read() );
			return SurfaceName( config.Text( "impact" ), config.Text( "soundHit" ) );
		}
		catch ( Exception e ) when ( e is InvalidDataException or IOException )
		{
			return null;
		}
	}

	static string SurfaceName( string impact, string soundHit ) => impact?.ToLowerInvariant() switch
	{
		"hit_metal" => "metal",
		"hit_glass" or "hit_glass_thin" => "glass",
		"hit_rubber" when string.Equals( soundHit, "body", StringComparison.OrdinalIgnoreCase ) => "flesh",
		"hit_rubber" => "rubber",
		"hit_wood" => "wood",
		"hit_plastic" => "plastic",
		"hit_ground" => "dirt",
		"hit_foliage" or "hit_foliage_green" => "grass",
		"hit_concrete" or "hit_plaster" => "default",
		"default_mat" => soundHit?.ToLowerInvariant() switch
		{
			"plastic" => "plastic",
			"soft_ground" => "dirt",
			"concrete" or "hard_ground" => "default",
			_ => null
		},
		_ => null
	};

	/// <summary>
	/// The impact surface covering the most area of a Fire Geometry mesh, optionally limited
	/// to the triangles whose vertices are all in <paramref name="members"/>.
	/// </summary>
	internal string DominantImpactSurface( OdolModel.MeshData fire, HashSet<int> members = null )
	{
		var areas = new Dictionary<string, float>();

		foreach ( var section in fire.Sections )
		{
			var surface = ImpactSurface( section.PhysicalSurface );
			if ( surface is null )
				continue;

			for ( int i = section.First; i < section.End; i += 3 )
			{
				int ia = fire.Indices[i], ib = fire.Indices[i + 1], ic = fire.Indices[i + 2];
				if ( members is not null && !(members.Contains( ia ) && members.Contains( ib ) && members.Contains( ic )) )
					continue;

				var a = fire.Positions[ia];
				var b = fire.Positions[ib];
				var c = fire.Positions[ic];
				areas[surface] = areas.GetValueOrDefault( surface ) + Vec3.Cross( b - a, c - a ).Length();
			}
		}

		return areas.Count > 0 ? areas.MaxBy( entry => entry.Value ).Key : null;
	}
}
