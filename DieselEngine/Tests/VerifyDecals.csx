var readyDeadline = DateTime.UtcNow.AddSeconds( 90 );
while ( Surface.FindByName( "default" ) is null )
{
	if ( DateTime.UtcNow >= readyDeadline ) throw new Exception( "Core game resources are not ready." );
	await Task.Delay( 100, cancellationToken );
}
var mount = await Sandbox.Mounting.Directory.Mount( "payday" );
await mount.RefreshInternal();
var resources = mount.GetAll( Sandbox.Mounting.ResourceType.GameResource ).Where( r => r.Path.Contains( "/decals/" ) && r.Path.EndsWith( ".decal" ) ).ToArray();
int impacts = resources.Count( r => !r.Path.Contains( "/decals/environment/" ) );
if ( impacts != 76 ) throw new Exception( $"Wrong impact decal inventory: {impacts}" );
foreach ( var resource in resources )
{
	var def = await ResourceLibrary.LoadAsync<DecalDefinition>( resource.Path );
	if ( def?.ColorTexture is null || def.ColorTexture.IsError || (!resource.Path.Contains("/environment/") && def.NormalTexture is null) || def.Width <= 0 || def.Height <= 0 )
		throw new Exception( $"Invalid decal resource: {resource.Path}" );
}
var prefabs = mount.GetAll( Sandbox.Mounting.ResourceType.PrefabFile ).Where( p => p.Path.Contains( "/entities/decals/" ) ).ToArray();
if ( prefabs.Length != 95 ) throw new Exception( $"Wrong decal prefab inventory: {prefabs.Length}" );
foreach ( var prefab in prefabs )
	if ( await ResourceLibrary.LoadAsync<PrefabFile>( prefab.Path ) is null ) throw new Exception( $"Missing {prefab.Path}" );
var scene = new Scene();
try
{
	using var scope = scene.Push();
	scene.Enabled = true;
	var floor = new GameObject( true, "Receiver" );
	var renderer = floor.AddComponent<ModelRenderer>(); renderer.Model = Model.Cube;
	floor.WorldScale = new Vector3( 4, 4, .1f );
	floor.WorldPosition = new Vector3( 0, 0, -3.2f );
	var camera = new GameObject( true, "Camera" ).AddComponent<CameraComponent>();
	camera.WorldPosition = new Vector3( 80, -100, 140 );
	camera.WorldRotation = Rotation.LookAt( -camera.WorldPosition );
	camera.BackgroundColor = new Color( .1f, .1f, .1f );
	new GameObject( true, "Light" ).AddComponent<DirectionalLight>().WorldRotation = Rotation.From( 50, 20, 0 );
	int count = 0;
	foreach ( var name in new[] { "bullet_hit_concrete", "bullet_hit_wood", "bullet_hit_metal", "blood_spatter_decal", "wet_blood_spatter_decal" } )
	{
		var go = GameObject.GetPrefab( $"mount://payday/entities/decals/{name}.prefab" ).Clone();
		go.WorldPosition = new Vector3( (count - 2) * 30, 0, .2f );
		go.WorldRotation = Rotation.LookAt( Vector3.Down );
		count++;
	}
	for ( int i = 0; i < 30; i++ ) { scene.GameTick( .02 ); await Task.Delay( 10 ); }
	if ( scene.GetAllComponents<Decal>().Count() != count ) throw new Exception( "Playback did not create native projectors." );
	var components = scene.GetAllObjects( true ).SelectMany( g => g.Components.GetAll() ).Where( c=>c.GetType().Name=="PaydayDecal" ).ToArray();
	components[0].Enabled = false;
	if ( scene.GetAllComponents<Decal>().Count() != count - 1 ) throw new Exception( "Disable failed to remove owned projector." );
	components[0].Enabled = true;
	for ( int i = 0; i < 10; i++ ) { scene.GameTick( .02 ); await Task.Delay( 10 ); }
	if ( scene.GetAllComponents<Decal>().Count() != count ) throw new Exception( "Restart failed." );
	using ( var bitmap = new Bitmap( 900, 700 ) )
	{
		camera.RenderToBitmap( bitmap );
		System.IO.File.WriteAllBytes( System.IO.Path.Combine( System.IO.Path.GetTempPath(), "opencode", "payday-decals.png" ), bitmap.ToPng() );
	}
	for ( int i = 0; i < 700; i++ ) scene.GameTick( .05 );
	if ( scene.GetAllComponents<Decal>().Any() || scene.GetAllObjects( true ).SelectMany( g=>g.Components.GetAll() ).Any( c=>c.GetType().Name=="PaydayDecal" ) )
		throw new Exception( "Decal lifetime cleanup failed." );
	var environment = prefabs.First( p => p.Path.Contains( "/environment/" ) );
	var persistent = GameObject.GetPrefab( environment.Path ).Clone();
	for ( int i = 0; i < 10; i++ ) { scene.GameTick( .02 ); await Task.Delay( 10 ); }
	for ( int i = 0; i < 700; i++ ) scene.GameTick( .05 );
	if ( !persistent.IsValid() || persistent.Components.Get<Decal>() is null ) throw new Exception( "Environmental projector expired." );
	persistent.Destroy();
	for ( int i = 0; i < 205; i++ )
		GameObject.GetPrefab( "mount://payday/entities/decals/bullet_hit_wood.prefab" ).Clone();
	for ( int i = 0; i < 20; i++ ) { scene.GameTick( .02 ); await Task.Delay( 10 ); }
	int budgetCount = scene.GetAllComponents<Decal>().Count();
	if ( budgetCount == 0 || budgetCount > 200 ) throw new Exception( $"Decal scene budget failed: {budgetCount}" );
	return new { Definitions = resources.Length, Prefabs = prefabs.Length, Spawned = count, BudgetCount = budgetCount,
		Result = "PASS: textures, projectors, restart, lifetime cleanup, persistent environment and budget" };
}
finally { scene.Destroy(); }
