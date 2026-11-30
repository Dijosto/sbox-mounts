using System.Text.RegularExpressions;
using Sandbox.Resources;

namespace RealVirtuality;

/// <summary>
/// Turns an island's surface configs into what covers its terrain: the footstep surface of every
/// heightfield cell, and the grass and stones scattered over it.
/// </summary>
internal static class GroundCoverSource
{
	/// <summary>
	/// Native terrain material indices are five bits.
	/// </summary>
	const int MaxTerrainMaterials = 32;

	/// <summary>
	/// The clutter rule and terrain material slot for one ground texture.
	/// </summary>
	readonly record struct SurfaceRule( byte Cover, byte Ground );

	public static void Attach( GameObject ground, RvGameMount host, RvWorld field, WorldSource source, WorldRoads roads )
	{
		if ( source.FindConfig( host ) is not { } file )
			return;

		var root = RvConfig.Read( file.Read() );
		var worlds = host.Definitions.Worlds;
		AmbientLife.Attach( ground, host, worlds.Class( source.WorldPath, "AmbientA3" ), worlds.Class( source.WorldPath, "Ambient" ) );

		var shared = host.Profile.TerrainSurfaceConfigs.Select( host.Find ).Where( asset => asset is not null )
			.Select( asset => RvConfig.Read( asset.Read() ) ).ToArray();

		var surfaces = Definitions( root, shared, "CfgSurfaces" );
		if ( surfaces.Count == 0 )
			return;

		var clutter = worlds.Entries( source.WorldPath, "Clutter" );
		var characters = Definitions( root, shared, "CfgSurfaceCharacters" );
		var rules = ReadRules( host, clutter, characters, out var ruleIds );

		var storage = ground.GetComponent<Terrain>( true ).Storage;
		var cells = AssignSurfaces( host, field, storage, surfaces, ruleIds );

		// The first rule is the empty one.
		if ( rules.Count == 1 )
			return;

		var cover = ground.AddComponent<RvGroundCover>();
		cover.RoadTriangles = roads.GroundCoverTriangles();
		cover.FloorTriangles = FloorTriangles( source.Placements( host, field ), field );
		cover.Surfaces = cells;
		cover.Rules = rules.ToArray();
		cover.GroundHue = source.Profile.GroundCoverHue;
		cover.GroundTintStrength = source.Profile.GroundCoverTintStrength;
		cover.GridMetres = worlds.Number( source.WorldPath, "clutterGrid", 1 );
		float reach = worlds.Number( source.WorldPath, "clutterDist", 100 );
		cover.DistanceMetres = RvWorldStreaming.GrassDistance > 0 ? Math.Min( reach, RvWorldStreaming.GrassDistance ) : reach;
	}

	/// <summary>
	/// The classes of a config section, with the island's own taking precedence over the shared ones.
	/// </summary>
	static Dictionary<string, RvConfig> Definitions( RvConfig root, RvConfig[] shared, string section )
	{
		var definitions = new Dictionary<string, RvConfig>( StringComparer.OrdinalIgnoreCase );

		foreach ( var config in shared.Prepend( root ) )
		{
			if ( !config.Classes.TryGetValue( section, out var classes ) )
				continue;

			foreach ( var entry in classes.Classes )
				definitions.TryAdd( entry.Key, entry.Value );
		}

		return definitions;
	}

	/// <summary>
	/// One rule per surface character: the clutter models that grow on it and how likely each is.
	/// Rule zero is empty, for ground with no cover.
	/// </summary>
	static List<RvGroundCover.Rule> ReadRules( RvGameMount host, Dictionary<string, RvConfig> clutter, Dictionary<string, RvConfig> characters, out Dictionary<string, byte> ruleIds )
	{
		var rules = new List<RvGroundCover.Rule> { new() };
		ruleIds = new Dictionary<string, byte>( StringComparer.OrdinalIgnoreCase );
		if ( clutter.Count == 0 )
			return rules;

		var centers = new Dictionary<string, Vector3>( StringComparer.OrdinalIgnoreCase );

		foreach ( var (name, character) in characters )
		{
			// Cells store their rule in a byte.
			if ( rules.Count > byte.MaxValue )
			{
				Log.Warning( $"Ground cover: more than {byte.MaxValue} surface characters, the rest grow nothing." );
				break;
			}

			var plants = new List<RvGroundCover.Plant>();
			var names = character.ArrayValue( "names" );
			var weights = character.ArrayValue( "probability" );
			float total = 0;

			for ( int i = 0; i < Math.Min( names.Length, weights.Length ); i++ )
			{
				if ( names[i] is not string plant || !clutter.TryGetValue( plant, out var definition ) )
					continue;

				if ( definition.Text( "model" ) is not { } modelName )
					continue;

				string model = RvUtility.ModelPath( modelName );
				if ( host.Find( model ) is not { } asset )
					continue;

				if ( !centers.TryGetValue( model, out var center ) )
					centers[model] = center = RvUtility.EnginePoint( new OdolModel( asset.OpenRead ).ModelCenter );

				total += RvConfig.ToNumber( weights[i] );
				plants.Add( new()
				{
					ModelPath = $"mount://{host.Ident}/{model}.vmdl/placed.vmdl",
					AffectedByWind = definition.Number( "affectedByWind", 0 ),
					ModelCenter = center,
					Cumulative = total,
					Min = definition.Number( "scaleMin", 1 ),
					Max = definition.Number( "scaleMax", 1 )
				} );
			}

			if ( plants.Count == 0 )
				continue;

			ruleIds.Add( name, checked((byte)rules.Count) );
			rules.Add( new() { Plants = plants.ToArray() } );
		}

		return rules;
	}

	/// <summary>
	/// Writes each heightfield cell's footstep surface into the terrain's control map.
	/// Returns the clutter rule of every cell, zero where nothing grows.
	/// </summary>
	static byte[] AssignSurfaces( RvGameMount host, RvWorld field, TerrainStorage storage, Dictionary<string, RvConfig> surfaces, Dictionary<string, byte> ruleIds )
	{
		var groundSlots = new Dictionary<string, byte>();
		var textureRules = new Dictionary<string, SurfaceRule>( StringComparer.OrdinalIgnoreCase );

		// Built once. The shared regex cache is smaller than a game's surface list.
		var patterns = surfaces.Values.Where( surface => surface.Text( "files" ) is not null )
			.Select( surface => (Files: new Regex( WildcardPattern( surface.Text( "files" ) ), RegexOptions.IgnoreCase ), Surface: surface) ).ToArray();

		// A terrain material per sound environment, so the native terrain reports the right footsteps.
		byte GroundSlot( string environment )
		{
			if ( string.IsNullOrEmpty( environment ) )
				return 0;
			if ( groundSlots.TryGetValue( environment, out byte slot ) )
				return slot;

			var path = $"mount://{host.Ident}/surfaces/footsteps/rv_{environment}.surface";
			var surface = host.GetByPath( path ) is FootstepSurfaceLoader ? GameResource.Load<Surface>( path ) : null;
			surface ??= Surface.FindByName( FootstepSurfaceLoader.BaseName( environment ) );

			int existing = storage.Materials.FindIndex( material => material.Surface == surface );
			if ( existing >= 0 )
				return groundSlots[environment] = (byte)existing;

			if ( storage.Materials.Count >= MaxTerrainMaterials )
				return 0;

			slot = (byte)storage.Materials.Count;
			storage.Materials.Add( new TerrainMaterial
			{
				EmbeddedResource = new EmbeddedResource { ResourceCompiler = "embed" },
				Surface = surface
			} );

			return groundSlots[environment] = slot;
		}

		// CfgSurfaces entries claim ground textures by file name pattern.
		SurfaceRule RuleFor( string texture )
		{
			if ( textureRules.TryGetValue( texture, out var cached ) )
				return cached;

			SurfaceRule rule = default;
			var name = Path.GetFileNameWithoutExtension( texture );
			foreach ( var (files, surface) in patterns )
			{
				if ( !files.IsMatch( name ) )
					continue;

				byte groundSlot = GroundSlot( surface.Text( "soundEnviron" )?.ToLowerInvariant() );
				rule = new( ruleIds.GetValueOrDefault( surface.Text( "character" ) ?? "" ), groundSlot );
				break;
			}

			return textureRules[texture] = rule;
		}

		// Each terrain material palette lists up to six ground textures. The WRP picks one per cell.
		var palettes = field.Materials.Select( material => string.IsNullOrEmpty( material )
			? []
			: TerrainPalette.Read( host.Read( material ) ).Ground.Select( layer => layer is null ? default : RuleFor( layer.Color ) ).ToArray() ).ToArray();

		int n = field.Resolution;
		var cells = new byte[n * n];

		for ( int y = 0; y < n; y++ )
			for ( int x = 0; x < n; x++ )
			{
				int i = y * n + x;
				int material = field.MaterialGrid[(y * field.Layers / n) * field.Layers + x * field.Layers / n];
				if ( material >= palettes.Length )
					continue;

				var palette = palettes[material];
				int layer = field.SurfaceLayer[i];
				if ( layer >= palette.Length )
					continue;

				var rule = palette[layer];
				storage.ControlMap[(n - 1 - x) * n + y] = new CompactTerrainMaterial( rule.Ground ).Packed;

				// Nothing grows under water or where the WRP's clutter grid is empty.
				if ( field.ClutterDensity[i] != 0 && field.Heights[i] > 0 )
					cells[i] = rule.Cover;
			}

		return cells;
	}

	/// <summary>
	/// The Roadway floors of every placed object that lie near the ground, in east/north metres, each vertex
	/// with its height above the terrain. The games grow no clutter through a floor like that.
	/// </summary>
	static Vector3[] FloorTriangles( WorldPlacements placements, RvWorld field )
	{
		var floors = new List<Vector3>();
		foreach ( var placed in field.Objects )
		{
			if ( placements.Shapes[placed.Model]?.Floor is not { } floor || placed.Up.LengthSquared() <= 0 )
				continue;

			for ( int i = 0; i + 2 < floor.Length; i += 3 )
			{
				var a = Place( floor[i] );
				var b = Place( floor[i + 1] );
				var c = Place( floor[i + 2] );
				if ( RoadFootprint.MayClear( Math.Min( a.z, Math.Min( b.z, c.z ) ), Math.Max( a.z, Math.Max( b.z, c.z ) ) ) )
				{
					floors.Add( a );
					floors.Add( b );
					floors.Add( c );
				}
			}

			Vector3 Place( System.Numerics.Vector3 v )
			{
				var p = placed.Position + v.X * placed.Right + v.Y * placed.Up + v.Z * placed.Forward;
				return new Vector3( p.X, p.Z, p.Y - TerrainMetres( field, p.X, p.Z ) );
			}
		}

		return floors.ToArray();
	}

	/// <summary>
	/// The terrain height at a point, in metres, interpolated between the heightfield samples.
	/// </summary>
	static float TerrainMetres( RvWorld field, float east, float north )
	{
		int n = field.Resolution;
		float x = Math.Clamp( east / field.CellMetres, 0, n - 1 ), y = Math.Clamp( north / field.CellMetres, 0, n - 1 );
		int x0 = Math.Min( (int)x, n - 2 ), y0 = Math.Min( (int)y, n - 2 );
		float u = x - x0, v = y - y0;
		var h = field.Heights;
		float south = h[y0 * n + x0] + (h[y0 * n + x0 + 1] - h[y0 * n + x0]) * u;
		float northRow = h[(y0 + 1) * n + x0] + (h[(y0 + 1) * n + x0 + 1] - h[(y0 + 1) * n + x0]) * u;
		return south + (northRow - south) * v;
	}

	static string WildcardPattern( string pattern ) =>
		"^" + Regex.Escape( pattern ).Replace( @"\*", ".*" ).Replace( @"\?", "." ) + "$";
}
