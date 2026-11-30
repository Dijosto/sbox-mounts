namespace RealVirtuality;

/// <summary>
/// Streams the WRP's static placements in horizontal 128 m cells. Visuals follow the camera out to
/// the draw distance; collision follows everything that can move, a few cells around each.
/// </summary>
public sealed partial class RvWorldStreaming : Component, Component.ExecuteInEditor
{
	public static float DrawDistance { get; set; } = 2000;

	/// <summary>
	/// Minimum camera far clip plane distance in metres, so distant terrain, ridges and ocean don't clip prematurely.
	/// </summary>
	[ConVar( "rv_view_distance", Saved = true, Min = 500, Max = 12000 )]
	public static float ViewDistanceMetres { get; set; } = 3000f;

	/// <summary>
	/// How far a repeated prop is drawn, in metres for each metre of its size. A fence post or a crate
	/// is a few pixels long before it reaches the draw distance. Zero draws everything all the way out.
	/// </summary>
	public static float PropDistance { get; set; } = 250;

	/// <summary>
	/// How far from the view placed objects cast shadows, in metres. Zero has no limit. Arma 3's video options
	/// range from 100 by default to 500 at Extreme; this is Extreme.
	/// </summary>
	public static float ShadowDistance { get; set; } = 500;

	/// <summary>
	/// How far from the view trees and bushes cast shadows, in metres. Never further than <see cref="ShadowDistance"/>.
	/// The game gives trees the same shadow visibility as everything else.
	/// </summary>
	public static float TreeShadowDistance { get; set; } = 500;

	/// <summary>
	/// Scales the distance at which trees and bushes drop to a simpler mesh. Below one they simplify sooner.
	/// Read when an island is loaded.
	/// </summary>
	public static float TreeDetail { get; set; } = 1.0f;

	/// <summary>
	/// Whether tree trunks are solid. Read when an island is loaded.
	/// </summary>
	public static bool TreeCollision { get; set; } = true;

	/// <summary>
	/// The furthest grass is grown, in metres, when the island asks for more. Zero uses the island's own reach.
	/// </summary>
	public static float GrassDistance { get; set; } = 100;

	[Property] public string ScenePath { get; set; }
	[Property] public Vector3 Spawn { get; set; }
	[Property, Hide] public float WorldWidthMetres { get; set; }

	const float LargeWorldWidthMetres = 2000;
	static readonly Dictionary<Scene, (int Count, bool WasEnabled)> navigationOverrides = [];
	bool suppressesNavigation;

	void SuppressLargeWorldNavigation( float width )
	{
		if ( width < LargeWorldWidthMetres || suppressesNavigation || Scene is PrefabScene )
			return;

		if ( !navigationOverrides.TryGetValue( Scene, out var state ) )
			state = (0, Scene.NavMesh.IsEnabled);

		navigationOverrides[Scene] = (state.Count + 1, state.WasEnabled);
		Scene.NavMesh.IsEnabled = false;
		suppressesNavigation = true;
	}

	void RestoreNavigation()
	{
		if ( !suppressesNavigation ) return;
		suppressesNavigation = false;
		var state = navigationOverrides[Scene];
		if ( state.Count > 1 )
		{
			navigationOverrides[Scene] = (state.Count - 1, state.WasEnabled);
			return;
		}

		navigationOverrides.Remove( Scene );
		if ( state.WasEnabled && Scene.IsValid() && Scene.NavMesh is { } nav )
			nav.IsEnabled = true;
	}

	const float MinDrawDistance = 128;
	const float MaxDrawDistance = 8192;
	const float CellSize = WorldPlacements.CellMetres * RvUtility.Inches;

	/// <summary>
	/// The draw distance in engine units.
	/// </summary>
	internal static float DrawRange => Math.Clamp( DrawDistance, MinDrawDistance, MaxDrawDistance ) * RvUtility.Inches;

	/// <summary>
	/// The shadow distance in engine units.
	/// </summary>
	internal static float ShadowRange => ShadowDistance <= 0 ? float.MaxValue : ShadowDistance * RvUtility.Inches;
	internal static float TreeShadowRange => Math.Min( ShadowRange, TreeShadowDistance <= 0 ? float.MaxValue : TreeShadowDistance * RvUtility.Inches );

	/// <summary>
	/// The range of a prop of this size, in engine units, within the draw distance.
	/// </summary>
	internal static float PropRange( float size ) =>
		PropDistance <= 0 ? DrawRange : Math.Min( DrawRange, Math.Max( size * PropDistance, MinPropRange * RvUtility.Inches ) );

	/// <summary>
	/// Even the smallest prop is drawn this far, in metres.
	/// </summary>
	const float MinPropRange = 150;

	WorldSceneLoader loader;
	WorldPlacements world;
	Task initialStream;

	/// <summary>
	/// The placed objects that have their own game object, by the cell they stand in.
	/// </summary>
	readonly Dictionary<Vector2Int, List<RvStreamedProp>> residents = [];

	/// <summary>
	/// Find the island's placements and the props that have their own game object. False when the island is gone.
	/// </summary>
	bool Prepare()
	{
		if ( world is not null )
			return true;

		loader = MountUtility.FindLoader( ScenePath ) as WorldSceneLoader;
		if ( loader is null )
			return false;

		world = loader.Placements;
		// Saved streamers from before the width was serialized still carry the WRP path.
		if ( WorldWidthMetres == 0 )
			SuppressLargeWorldNavigation( world.Field.Resolution * world.Field.CellMetres );

		foreach ( var prop in GameObject.GetComponentsInChildren<RvStreamedProp>() )
		{
			if ( !prop.IsStreamed )
				continue;

			var key = CellAt( MapPosition( prop.StreamPosition ) );
			if ( !residents.TryGetValue( key, out var list ) )
				residents[key] = list = [];

			list.Add( prop );
		}

		return true;
	}

	protected override void OnEnabled()
	{
		// MapInstance imports objects into the game's scene, whose navigation settings
		// can differ from the island SceneFile. Apply before the host starts its bake.
		SuppressLargeWorldNavigation( WorldWidthMetres );
		// An island's thumbnail is photographed in an editor scene, one frame after it loads.
		if ( Scene.IsEditor && Scene.FindAllWithTag( WorldSceneLoader.ThumbnailViewTag ).FirstOrDefault() is { } view && Prepare() )
			FillVisualsNow( view.WorldPosition );
	}

	protected override Task OnLoad( LoadingContext context )
	{
		if ( Scene.IsEditor || Scene is PrefabScene || !Active )
			return Task.CompletedTask;

		context.Title = "Streaming world around spawn";
		return initialStream ??= StreamSpawn();
	}

	async Task StreamSpawn()
	{
		// Let the scene finish deserializing the placed props before collecting them.
		await Task.Yield();
		if ( !IsValid || !Active || !Prepare() )
			return;

		var eye = WorldTransform.PointToWorld( Spawn );
		do
		{
			UpdateCollision( spawnOnly: true );
			if ( !Application.IsDedicatedServer )
				UpdateVisuals( eye );

			if ( !collisionWindow.HasPendingNeighbors && work is null && pending.Count == 0 && removals.Count == 0 )
				return;

			// Scene updates can be paused during loading. Yield to the engine between slices.
			await Task.DelayRealtime( 1 );
		}
		while ( IsValid && Active );
	}

	protected override void OnStart()
	{
		if ( initialStream is { IsCompleted: false } || !Prepare() )
			return;

		// Have the area around the spawn point ready before the first player arrives.
		UpdateCollision( spawnOnly: true );
		if ( !Application.IsDedicatedServer )
			UpdateVisuals( WorldTransform.PointToWorld( Spawn ) );
	}

	protected override void OnUpdate()
	{
		if ( initialStream is not { IsCompleted: false } && world is not null && !Application.IsDedicatedServer && Scene.Camera is { } camera )
		{
			float minZFar = MathF.Max( ViewDistanceMetres, DrawDistance ) * RvUtility.Inches * 1.15f;
			if ( camera.ZFar < minZFar )
				camera.ZFar = minZFar;

			UpdateVisuals( camera.WorldPosition );
		}
	}

	protected override void OnFixedUpdate()
	{
		if ( initialStream is not { IsCompleted: false } && world is not null )
			UpdateCollision( spawnOnly: false );
	}

	protected override void OnDisabled()
	{
		RestoreNavigation();
		ReleaseVisuals();
		ReleaseCollision();

		foreach ( var list in residents.Values )
		{
			foreach ( var prop in list )
			{
				if ( prop.IsValid() )
					prop.SetResident( false, false );
			}
		}
	}

	/// <summary>
	/// A scene position in WRP-aligned space, measured from the map's south-west corner.
	/// </summary>
	Vector3 MapPosition( Vector3 point ) => WorldTransform.PointToLocal( point ) + world.Origin;

	// East is -Y and north is +X.
	static Vector2Int CellAt( Vector3 p ) => new( (int)MathF.Floor( -p.y / CellSize ), (int)MathF.Floor( p.x / CellSize ) );

	/// <summary>
	/// The squared horizontal distance from a map position to the nearest point of a cell.
	/// </summary>
	static float DistanceSquared( Vector2Int key, Vector3 p )
	{
		float east = -p.y, north = p.x;
		float dx = east - Math.Clamp( east, key.x * CellSize, (key.x + 1) * CellSize );
		float dy = north - Math.Clamp( north, key.y * CellSize, (key.y + 1) * CellSize );
		return dx * dx + dy * dy;
	}

	/// <summary>
	/// Tell a cell's props whether they are currently drawn and solid.
	/// </summary>
	void UpdateResidents( Vector2Int key )
	{
		if ( !residents.TryGetValue( key, out var props ) )
			return;

		bool draw = visible.TryGetValue( key, out var visual ) && visual.Ready;
		bool solid = collision.ContainsKey( key );

		props.RemoveAll( prop => !prop.IsValid() );
		foreach ( var prop in props )
			prop.SetResident( draw, solid );
	}
}
