// Fresh clients can accept scripts before the game's core resource registration finishes.
var deadline = DateTime.UtcNow.AddSeconds( 90 );
while ( Surface.FindByName( "default" ) is null )
{
	if ( DateTime.UtcNow >= deadline ) throw new Exception( "Core game surfaces never became available." );
	await Task.Delay( 100, cancellationToken );
}
var mount = await Sandbox.Mounting.Directory.Mount( "payday" );
await mount.RefreshInternal();
var results = new System.Collections.Generic.List<object>();
foreach ( var unit in new[] {
	"units/world/props/office/desk_accessories/desk_phone_02",
	"units/world/architecture/bank/bank_window/bank_window_vault",
	"units/world/architecture/secret_stash/props/planks_debris",
	"units/world/props/apartment/kitchen_counter/food_can_01" } )
{
	var loader = Sandbox.Mounting.MountUtility.FindLoader( $"mount://payday/{unit}.unit.vmdl" );
	Model model;
	try { model = (Model)loader.GetType().GetMethod( "Load", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic ).Invoke( loader, null ); }
	catch ( System.Reflection.TargetInvocationException e ) { throw new Exception( $"Model load failed: {unit}: {e.InnerException}", e ); }
	if ( model is null || model.IsError ) throw new Exception( $"Missing model: {unit}" );
	var world = new PhysicsWorld();
	try
	{
		var group = world.SetupPhysicsFromModel( model, Transform.Zero, PhysicsMotionType.Static );
		var surfaces = Enumerable.Range( 0, group.BodyCount ).SelectMany( i => group.GetBody( i ).Shapes )
			.Select( s => s.Surface?.ResourceName ).Distinct().ToArray();
		if ( surfaces.Length == 0 || surfaces.Any( s => s is null ) ) throw new Exception( $"Missing surface on {unit}" );
		string expected = unit.EndsWith( "bank_window_vault" ) ? "glass" : unit.EndsWith( "planks_debris" ) ? "wood" : "default";
		if ( !surfaces.Contains( expected ) ) throw new Exception( $"Expected {expected} on {unit}, got {string.Join(",",surfaces)}." );
		var scene = new Scene();
		try
		{
			using var scope = scene.Push();
			var go = new GameObject( true, "Surface trace target" );
			var collider = go.AddComponent<ModelCollider>(); collider.Model = model;
			var bounds = model.PhysicsBounds;
			var hits = new[] { Vector3.Up, Vector3.Forward, Vector3.Right }.Select( axis =>
				scene.Trace.Ray( bounds.Center + axis * (bounds.Size.Length + 10),
					bounds.Center - axis * (bounds.Size.Length + 10) ).Run() ).Where( t => t.Hit ).ToArray();
			if ( hits.Length == 0 || hits.Any( t => t.Surface is null ) ) throw new Exception( $"No surface-bearing collision trace: {unit}" );
			if ( expected != "default" && !hits.Any( t => t.Surface.ResourceName == expected ) )
				throw new Exception( $"Trace did not return {expected}: {unit}" );
			var surface = Surface.FindByName( expected );
			if ( surface.SoundCollection.FootLeft is null || surface.SoundCollection.Bullet is null )
				throw new Exception( $"Native surface lacks footstep/impact responses: {expected}" );
		}
		finally { scene.Destroy(); }
		results.Add( new { Unit = unit, Surfaces = surfaces, Mass = group.Mass } );
	}
	finally { world.Delete(); }
}
return results;
