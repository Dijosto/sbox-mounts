using Sandbox;
using Sandbox.Mounting;
using System;
using System.Collections.Generic;
using Unity.Base;
using Unity.Formats;

namespace Unity.BloonsTD6;

/// <summary>
/// Bloons TD 6
/// </summary>
public sealed partial class BloonsTD6Mount : UnityGameMount
{
	internal const string MountIdent = "btd6";

	/// <summary>
	/// A monkey stands about seventeen units tall.
	/// </summary>
	internal const float Scale = 4f;

	public override string Ident => MountIdent;
	public override string Title => "Bloons TD 6";
	public override long? SteamAppId => 960090;

	// The game also ships a half-resolution copy of every bundle, in a folder beside this one.
	protected override string BundleFolder => "BloonsTD6_Data/StreamingAssets/aa/StandaloneWindows64/Full";

	protected override float UnitsToInches => Scale;

	internal static string EntityPath( string folder, string name ) => $"mount://{MountIdent}/entities/{folder}/{name}.prefab";

	/// <summary>
	/// The game's own numbers for its bloons, monkeys and rounds, once the game is mounted.
	/// </summary>
	internal static GameModel Game { get; private set; } = new();

	// The model the game simulates, and the rounds a standard game sends.
	const string ModelPath = "Assets/Data/sim_model.bytes", RoundsPath = "Assets/Data/RoundSets/DefaultRoundSet.asset";
	UnityAsset model, rounds, words;

	// What the game says in English: its names, descriptions and the words of its menus, each by a key.
	const string WordsPath = "Assets/Data/Localization/Locs/English/English.xml";
	static readonly Dictionary<string, string> said = new( StringComparer.Ordinal );

	/// <summary>
	/// What the game says in English for a key, or null if it says nothing for it.
	/// </summary>
	internal static string Says( string key ) => key is not null && said.TryGetValue( key, out var words ) ? words : null;

	// Each line of the table is <T id="key">words</T>, the words escaped as XML.
	static readonly System.Text.RegularExpressions.Regex Entry = new( "<T id=\"([^\"]*)\">(.*?)</T>", System.Text.RegularExpressions.RegexOptions.Singleline );

	static void ReadWords( byte[] table )
	{
		said.Clear();
		if ( table is null ) return;
		foreach ( System.Text.RegularExpressions.Match line in Entry.Matches( System.Text.Encoding.UTF8.GetString( table ) ) )
		{
			said.TryAdd( Unescaped( line.Groups[1].Value ), Unescaped( line.Groups[2].Value ).Replace( "\\n", "\n" ) );
		}
	}

	static string Unescaped( string text ) => text.Contains( '&' )
		? text.Replace( "&lt;", "<" ).Replace( "&gt;", ">" ).Replace( "&quot;", "\"" ).Replace( "&apos;", "'" ).Replace( "&amp;", "&" )
		: text;

	private protected override void Listed( string path, UnityAsset asset )
	{
		if ( path == ModelPath ) model = asset;
		if ( path == RoundsPath ) rounds = asset;
		if ( path == WordsPath ) words = asset;
		if ( asset.ClassId == ClassId.Sprite && path.StartsWith( Pictures ) ) pictures[path] = asset;
		if ( asset.ClassId == ClassId.GameObject && path.StartsWith( Interface ) ) interfaces[path[Interface.Length..]] = asset;
	}

	// The game's pictures of its towers and upgrades are sprites of their own, listed by path; its
	// interface is prefabs.
	const string Pictures = "Assets/ResizedImages/", Portraits = "Assets/ResizedImages/MonkeyPortraits/", Interface = "Assets/UI - New/InGameUi/Prefabs/";
	static readonly Dictionary<string, UnityAsset> pictures = new( StringComparer.OrdinalIgnoreCase );
	static readonly Dictionary<string, UnityAsset> interfaces = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>
	/// The sprite the game's data names by a GUID. None if the game has no such picture.
	/// </summary>
	internal static UnityAsset PictureOf( string guid ) => AssetOf( guid ) is { } path && pictures.TryGetValue( path, out var sprite ) ? sprite : default;

	/// <summary>
	/// A prefab of the game's interface, by its path among them: TowerSelectionMenu.prefab.
	/// </summary>
	internal static UnityAsset InterfaceOf( string path ) => interfaces.TryGetValue( path, out var prefab ) ? prefab : default;

	/// <summary>
	/// The picture of a tower as it is: a monkey's is named for the path it is furthest down and how far,
	/// 003-DartMonkey, a paragon's is the one of its family named for one, and a hero's for the level it
	/// was last redrawn at, QuincyPortraitLvl7.
	/// </summary>
	internal static UnityAsset PortraitOf( string family, bool hero, int[] tiers, int level, bool paragon )
	{
		UnityAsset best = default;
		int bestLevel = -1;
		string folder = null;
		foreach ( var (path, sprite) in pictures )
		{
			if ( !path.StartsWith( Portraits, StringComparison.OrdinalIgnoreCase ) ) continue;
			int slash = path.LastIndexOf( '/' );
			string stem = path[(slash + 1)..^4];
			if ( hero )
			{
				// Lvl or Lv, then the level; none is the first.
				if ( !stem.StartsWith( family, StringComparison.OrdinalIgnoreCase ) || path.IndexOf( '/', Portraits.Length ) != slash ) continue;
				string rest = stem[family.Length..];
				if ( rest.StartsWith( "Portrait", StringComparison.OrdinalIgnoreCase ) ) rest = rest[8..];
				int at = rest.StartsWith( "Lvl", StringComparison.OrdinalIgnoreCase ) ? 3 : rest.StartsWith( "Lv", StringComparison.OrdinalIgnoreCase ) ? 2 : 0;
				int from = rest.Length == 0 ? 1 : at > 0 && int.TryParse( rest[at..], out int parsed ) ? parsed : -1;
				if ( from < 1 || from > level || from <= bestLevel ) continue;
				(best, bestLevel) = (sprite, from);
			}
			else if ( stem.Length == family.Length + 4 && stem[3] == '-' && stem.EndsWith( family, StringComparison.OrdinalIgnoreCase ) )
			{
				folder ??= path[..slash];
				int most = 0;
				for ( int i = 1; i < tiers.Length; i++ )
				{
					if ( tiers[i] > tiers[most] ) most = i;
				}
				bool same = true;
				for ( int i = 0; i < tiers.Length; i++ ) same &= stem[i] - '0' == (i == most ? tiers[i] : 0);
				if ( same ) best = sprite;
			}
		}
		if ( paragon && folder is not null )
		{
			foreach ( var (path, sprite) in pictures )
			{
				if ( path.StartsWith( folder + "/Paragon", StringComparison.OrdinalIgnoreCase ) ) return sprite;
			}
		}
		return best;
	}

	static readonly Dictionary<string, string> displays = new( StringComparer.OrdinalIgnoreCase );
	static readonly Dictionary<string, string> assets = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>
	/// The mount, while the game is mounted.
	/// </summary>
	internal static BloonsTD6Mount Mounted { get; private set; }

	/// <summary>
	/// The asset the game's data names by a GUID, as the path the game's bundles list it by.
	/// </summary>
	internal static string AssetOf( string guid ) => guid is not null && assets.TryGetValue( guid, out var path ) ? path : null;

	/// <summary>
	/// The model the game's data names by an asset's GUID, as a path to load it by. Null if the mount has
	/// no model of it.
	/// </summary>
	/// <summary>
	/// The model a tower is shown as: the part of it that turns, when that is something to see.
	/// </summary>
	internal static string BodyOf( GameModel.Tower tower ) => tower.Body is { } body && displays.ContainsKey( body ) ? body : tower.Display;

	internal static string ModelOf( string guid ) => guid is not null && displays.TryGetValue( guid, out var path ) ? $"mount://{MountIdent}/{path}" : null;

	// The catalog lists some assets under a folder of their own, and the bundles mostly without it.
	const string Generated = "Assets/Generated/";

	void ReadDisplays()
	{
		displays.Clear();
		assets.Clear();
		// The catalog is kept beside the folders of bundles for each platform and quality.
		string catalog = $"{BundleFolder[..BundleFolder.LastIndexOf( '/', BundleFolder.LastIndexOf( '/' ) - 1 )]}/catalog.bin";
		if ( ReadGameFile( catalog ) is not { } data )
		{
			Log.Warning( "Bloons TD 6: the game's catalog is missing, so its towers can't be matched to their models." );
			return;
		}
		foreach ( var (guid, path) in AddressablesCatalog.ReadGuids( data ) )
		{
			string listed = path.StartsWith( Generated ) ? path[Generated.Length..] : path;
			if ( !IsModel( listed ) && !IsEffect( listed ) && (IsModel( path ) || IsEffect( path )) ) listed = path;
			assets[guid] = listed;
			if ( IsModel( listed ) ) displays[guid] = $"{listed}.vmdl";
		}
	}

	// The game's overlays by name ("Fire", "GlueBasic"): the layer each is drawn in, and for each class of bloon the
	// GUID of the prefab laid over one.
	static readonly Dictionary<string, (int Layer, Dictionary<int, string> ByClass)> overlays = new( StringComparer.Ordinal );

	/// <summary>
	/// The prefab the game lays over a bloon of an overlay class while an overlay of a name is on it, by GUID, and
	/// the layer it is drawn in: one in a higher layer is drawn over one in a lower. None if the game draws nothing
	/// of it over such a bloon.
	/// </summary>
	internal static (string Guid, int Layer)? OverlayOf( string name, int overlayClass ) =>
		name is not null && overlays.TryGetValue( name, out var overlay ) && overlay.ByClass.TryGetValue( overlayClass, out var guid ) ? (guid, overlay.Layer) : null;

	// The game's table of overlays is a script object of its own, which names one for each overlay.
	void ReadOverlays()
	{
		overlays.Clear();
		foreach ( var (file, table) in ScriptsWith( "overlayTypes" ) )
		{
			var listed = table.Struct( "overlayTypes" );
			if ( listed is null ) continue;
			var names = listed.Array( "keys" );
			var each = listed.Array( "values" );
			for ( int i = 0; i < Math.Min( names.Length, each.Length ); i++ )
			{
				if ( names[i] is not string name || each[i] is not UnityStruct pointer ) continue;
				var overlay = file.Resolve( pointer.AsPointer() );
				if ( !overlay.IsValid || overlay.Read().Struct( "assets" ) is not { } assets ) continue;
				var classes = assets.Array<int>( "keys" );
				var prefabs = assets.Array( "values" );
				var byClass = new Dictionary<int, string>();
				for ( int j = 0; j < Math.Min( classes.Length, prefabs.Length ); j++ )
				{
					if ( prefabs[j] is UnityStruct reference && reference.String( "guidRef" ) is { Length: > 0 } guid ) byClass[classes[j]] = guid;
				}
				overlays[name] = (overlay.Read().Int( "displayLayer" ), byClass);
			}
		}
		if ( overlays.Count == 0 ) Log.Warning( "Bloons TD 6: the game's table of bloon overlays is missing, so what burns or glues a bloon isn't drawn on it." );
	}

	protected override void Shutdown()
	{
		Mounted = null;
		overlays.Clear();
		assets.Clear();
		displays.Clear();
		pictures.Clear();
		interfaces.Clear();
		said.Clear();
		MonkeyKind.All.Clear();
		BloonArt.Clear();
		Game = new();
		base.Shutdown();
	}

	// A monkey's eyelids are a mesh over its eyes, which a script shows when it blinks.
	private protected override string[] ShownBriefly => ["eyeMeshRenderer"];

	// The game plays every particle system of the towers, bloons and projectiles it shows: a glaive's glow and a
	// missile's smoke don't play on awake, and are started with the rest.
	private protected override bool PlaysAllShown => true;

	private protected override void MountEntities( MountContext context )
	{
		Mounted = this;
		var problems = new List<string>();
		Game = GameModel.Read( model.IsValid ? model.ReadText() : null, rounds.IsValid ? rounds.Read() : null, problems );
		foreach ( var problem in problems ) Log.Warning( $"Bloons TD 6: the game's model isn't as this mount expects ({problem}). What depends on it is left out." );
		ReadDisplays();
		ReadOverlays();
		ReadWords( words.IsValid ? words.ReadText() : null );
		MonkeyKind.List( Game );

		foreach ( var kind in BloonKind.All ) Add( context, "npcs", kind.Name, new BloonPrefab( kind ), "npc" );
		// A tower that flies something is pictured by what it flies: its pad says little of what it is.
		foreach ( var kind in MonkeyKind.All )
		{
			var tower = Game.Towers[kind.Id];
			Add( context, "npcs", kind.Name, new MonkeyPrefab( kind, displays[BodyOf( tower )], ModelOf( tower.Aircraft ) ), "npc" );
		}
		foreach ( var item in ItemPrefab.All ) Add( context, "items", item.Name, new ItemPrefab( item ), "item" );
	}

	static void Add( MountContext context, string folder, string name, ResourceLoader loader, string tag )
	{
		loader.Tags.Add( tag );
		context.Add( ResourceType.PrefabFile, $"entities/{folder}/{name}.prefab", loader );
	}

	// The scripts that lay a line through their object's children, and how each joins them up.
	const string StraightLine = "PolyLineNodes", BezierLine = "BezierLineNodes", CurvedLine = "CurvedLineNodes";

	/// <summary>
	/// Lays the map's tracks. Each of its paths is a line through the path object's children, the spawner
	/// names the paths bloons enter on, and a path's exit names the paths that follow it.
	/// </summary>
	private protected override void FurnishScene( UnityHierarchy hierarchy )
	{
		var nodes = hierarchy.Nodes;
		var children = new List<int>[nodes.Count];
		foreach ( var node in nodes )
		{
			if ( node.Parent >= 0 ) (children[node.Parent] ??= []).Add( node.Index );
		}

		var tracks = new Dictionary<UnityAsset, BloonTrack>();
		var exits = new Dictionary<BloonTrack, UnityAsset>();
		var spawners = new List<UnityAsset>();
		foreach ( var node in nodes )
		{
			foreach ( var component in node.Components )
			{
				var script = ScriptName( component );
				if ( script == "PathSpawner" ) spawners.Add( component );
				if ( script != "Path" ) continue;

				var points = Line( hierarchy, children, node.Index );
				if ( points.Count < 2 ) continue;
				var track = new GameObject( true, $"Track {node.Name}" ) { WorldPosition = points[0] }.AddComponent<BloonTrack>();
				track.Points = points;
				tracks[component] = track;
				var path = component.Read();
				if ( path.Bool( "isActive" ) ) exits[track] = component.Resolve( path.Pointer( "exitSplitter" ) );
			}
		}

		var followed = new HashSet<BloonTrack>();
		foreach ( var (track, exit) in exits )
		{
			track.Next = Follows( exit, tracks );
			followed.UnionWith( track.Next );
		}
		bool starts = false;
		foreach ( var spawner in spawners )
		{
			foreach ( var track in Follows( spawner.Resolve( spawner.Read().Pointer( "forwardSplitter" ) ), tracks ) )
			{
				if ( !exits.ContainsKey( track ) ) continue;
				track.Starts = starts = true;
			}
		}
		// A map with nothing to share bloons out starts them on every path no other leads to, but for the
		// ones it names as kept for bosses and blimps.
		if ( !starts )
		{
			foreach ( var track in exits.Keys )
			{
				bool kept = track.GameObject.Name.Contains( "Boss", StringComparison.OrdinalIgnoreCase ) || track.GameObject.Name.Contains( "Moab", StringComparison.OrdinalIgnoreCase );
				track.Starts = !kept && !followed.Contains( track );
			}
		}

		// Bloons come on where a path they start on first enters the play area, and leave where a path with
		// nothing after it last goes out of it, as the game's spawn and leak distances put them.
		foreach ( var track in tracks.Values )
		{
			Clip( track, track.Starts && !followed.Contains( track ), track.Next.Count == 0 );
		}
	}

	// The play area of every map, in the game's units either side of its middle: bloons spawn and leak on
	// its edges (in the game a path's spawn falls at x -150 and its leak at y 116).
	const float PlayHalfWidth = 150, PlayHalfHeight = 116;

	/// <summary>
	/// Whether a point of a map, as the mount places it, lies in the play area. The game's x runs down the
	/// engine's y and its y down the engine's x, both turned about.
	/// </summary>
	static bool InPlay( Vector3 point ) => MathF.Abs( point.y ) < PlayHalfWidth * Scale && MathF.Abs( point.x ) < PlayHalfHeight * Scale;

	/// <summary>
	/// Cuts a track to the play area: the part before it first comes in and the part after it last goes
	/// out, where those ends are ones bloons come on or leave by.
	/// </summary>
	static void Clip( BloonTrack track, bool front, bool back )
	{
		var points = track.Points;
		if ( points.Count < 2 || (!front && !back) ) return;
		int first = front ? points.FindIndex( InPlay ) : 0, last = back ? points.FindLastIndex( InPlay ) : points.Count - 1;
		if ( first < 0 || last < first ) return;
		var clipped = points.GetRange( first, last - first + 1 );
		if ( first > 0 ) clipped.Insert( 0, Edge( points[first - 1], points[first] ) );
		if ( last < points.Count - 1 ) clipped.Add( Edge( points[last + 1], points[last] ) );
		if ( clipped.Count < 2 ) return;
		track.Points = clipped;
		track.WorldPosition = clipped[0];
		track.Remeasure();
	}

	/// <summary>
	/// Where the step from a point outside the play area to one inside it crosses the edge.
	/// </summary>
	static Vector3 Edge( Vector3 outside, Vector3 inside )
	{
		float lo = 0, hi = 1;
		for ( int i = 0; i < 24; i++ )
		{
			float mid = (lo + hi) / 2;
			if ( InPlay( Vector3.Lerp( outside, inside, mid ) ) ) hi = mid; else lo = mid;
		}
		return Vector3.Lerp( outside, inside, hi );
	}

	/// <summary>
	/// The tracks of the paths a splitter sends every bloon to. It keeps others for bloons of one sort only.
	/// </summary>
	static List<BloonTrack> Follows( UnityAsset splitter, Dictionary<UnityAsset, BloonTrack> tracks )
	{
		var follows = new List<BloonTrack>();
		if ( !splitter.IsValid ) return follows;
		var data = splitter.Read();
		var paths = data.Array( "paths" );
		var only = data.Array( "tagOnlyPath" );
		for ( int i = 0; i < paths.Length; i++ )
		{
			if ( i < only.Length && only[i] is string { Length: > 0 } ) continue;
			if ( tracks.TryGetValue( splitter.Resolve( ((UnityStruct)paths[i]).AsPointer() ), out var track ) && !follows.Contains( track ) ) follows.Add( track );
		}
		return follows;
	}

	/// <summary>
	/// The line an object's script lays through its children. A child with a line script of its own stands
	/// for that line.
	/// </summary>
	List<Vector3> Line( UnityHierarchy hierarchy, List<int>[] children, int index )
	{
		string kind = null;
		foreach ( var component in hierarchy.Nodes[index].Components )
		{
			if ( ScriptName( component ) is StraightLine or BezierLine or CurvedLine ) kind = ScriptName( component );
		}
		var points = new List<Vector3>();
		foreach ( int child in children[index] ?? [] )
		{
			var node = hierarchy.Nodes[child];
			bool nested = node.Components.Exists( c => ScriptName( c ) is StraightLine or BezierLine or CurvedLine );
			foreach ( var point in nested ? Line( hierarchy, children, child ) : [ToEngine( node.World.Translation )] )
			{
				if ( points.Count == 0 || !points[^1].AlmostEqual( point, 0.01f ) ) points.Add( point );
			}
		}
		return kind switch
		{
			BezierLine => Bezier( points ),
			CurvedLine => Curve( points ),
			_ => points
		};
	}

	// A curve is drawn in straight steps about this long, in inches, and no more than so many.
	const float CurveStep = 12;
	const int MostSteps = 12;

	static int Steps( Vector3 from, Vector3 to ) => Math.Clamp( (int)MathF.Ceiling( from.Distance( to ) / CurveStep ), 1, MostSteps );

	/// <summary>
	/// Cubic curves end to end: each takes the last point of the one before, two handles and its own end.
	/// </summary>
	static List<Vector3> Bezier( List<Vector3> points )
	{
		if ( points.Count < 4 ) return points;
		var line = new List<Vector3> { points[0] };
		for ( int i = 0; i + 3 < points.Count; i += 3 )
		{
			int steps = Steps( points[i], points[i + 3] );
			for ( int step = 1; step <= steps; step++ )
			{
				float t = step / (float)steps, u = 1 - t;
				line.Add( points[i] * (u * u * u) + points[i + 1] * (3 * u * u * t) + points[i + 2] * (3 * u * t * t) + points[i + 3] * (t * t * t) );
			}
		}
		return line;
	}

	/// <summary>
	/// A smooth curve through every point.
	/// </summary>
	static List<Vector3> Curve( List<Vector3> points )
	{
		if ( points.Count < 3 ) return points;
		var line = new List<Vector3> { points[0] };
		for ( int i = 0; i + 1 < points.Count; i++ )
		{
			var before = points[Math.Max( i - 1, 0 )];
			var from = points[i];
			var to = points[i + 1];
			var after = points[Math.Min( i + 2, points.Count - 1 )];
			int steps = Steps( from, to );
			for ( int step = 1; step <= steps; step++ )
			{
				float t = step / (float)steps, t2 = t * t, t3 = t2 * t;
				line.Add( 0.5f * (from * 2 + (to - before) * t + (before * 2 - from * 5 + to * 4 - after) * t2 + (from * 3 - before - to * 3 + after) * t3) );
			}
		}
		return line;
	}
}
