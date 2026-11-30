namespace Diesel;

/// <summary>
/// Builds the scene navmesh once an imported heist has finished loading, so the PAYDAY NPCs
/// (and any other navmesh agents) can move on the real maps without a hand-baked navmesh.
/// Moving door leaves are excluded via <see cref="PaydayDoor.NavigationTag"/> so doorways connect.
/// </summary>
[Hide]
public sealed class PaydayNavigation : Component
{
	[Property] public BBox? NavigationBounds { get; set; }
	Task<bool> generation;

	protected override void OnStart()
	{
		Scene.NavMesh.ExcludedBodies.Add( PaydayDoor.NavigationTag );
		ConfigureBounds();
	}

	bool ConfigureBounds()
	{
		var bounds = Scene.GetAllComponents<PaydayNavigation>()
			.Where( n => n.Active && n.NavigationBounds.HasValue )
			.Select( n => n.NavigationBounds.Value.Transform( n.WorldTransform ) ).ToArray();
		if ( bounds.Length == 0 ) return Scene.NavMesh.CustomBounds;
		var area = BBox.FromPoints( bounds.SelectMany( b => new[] { b.Mins, b.Maxs } ) );
		// Include agent clearance above the source floor heights and a boundary
		// margin for rasterization. Never expand to off-map physics staging areas.
		Scene.NavMesh.Bounds = area.Grow( 128 );
		Scene.NavMesh.CustomBounds = true;
		return true;
	}

	protected override void OnFixedUpdate()
	{
		if ( generation is not null || !Networking.IsHost || Scene.NavMesh.IsGenerating ) return;
		// Inside the sandbox map flow the heist is loaded through a MapInstance; wait for its
		// collision to exist. Opened directly as a scene, there's nothing to wait for.
		if ( GetComponentInParent<MapInstance>() is { IsLoaded: false } ) return;
		if ( !ConfigureBounds() )
		{
			Log.Warning( "PAYDAY: no authored navigation bounds; automatic navmesh generation skipped." );
			generation = Task.FromResult( false );
			return;
		}
		Scene.NavMesh.ExcludedBodies.Add( PaydayDoor.NavigationTag );
		generation = Generate();
	}

	async Task<bool> Generate()
	{
		var started = RealTime.Now;
		bool ok = await Scene.NavMesh.Generate( Scene.PhysicsWorld );
		if ( ok ) Log.Info( $"PAYDAY: generated heist navmesh in {RealTime.Now - started:0.0}s." );
		else Log.Warning( "PAYDAY: heist navmesh generation failed; NPCs will not be able to path on this map." );
		return ok;
	}
}
