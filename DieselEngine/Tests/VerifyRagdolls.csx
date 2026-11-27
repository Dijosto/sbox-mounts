var deadline = DateTime.UtcNow.AddSeconds(90);
while ( Surface.FindByName("default") is null )
{
	if(DateTime.UtcNow > deadline) throw new Exception("Core resources not ready.");
	await Task.Delay(100,cancellationToken);
}
var mount = await Sandbox.Mounting.Directory.Mount( "payday" );
await mount.RefreshInternal();
var models = mount.GetAll( Sandbox.Mounting.ResourceType.Model )
	.Where( r => r.Path.Contains( "/units/characters/" ) && r.Path.EndsWith( ".unit.vmdl" )
		&& !r.Flags.HasFlag( Sandbox.Mounting.ResourceFlags.NeverRagdoll ) ).ToArray();
if ( models.Length == 0 ) throw new Exception( "No browser ragdolls advertised." );
var results = new System.Collections.Generic.List<object>();
foreach ( var resource in models )
{
	var model = await ResourceLibrary.LoadAsync<Model>( resource.Path );
	var world = new PhysicsWorld();
	try
	{
		world.Gravity = Vector3.Down * 800;
		var floor = world.CreateBody(); floor.BodyType = PhysicsBodyType.Static;
		floor.AddBoxShape( new BBox( new Vector3(-1000,-1000,-20), new Vector3(1000,1000,0) ), Rotation.Identity );
		var group = world.SetupPhysicsFromModel( model, new Transform( Vector3.Up * 100 ), PhysicsMotionType.Dynamic );
		if ( group.BodyCount < 2 || group.Joints.Count() != group.BodyCount - 1 ) throw new Exception( $"Incomplete physics: {resource.Path}" );
		var bodies = Enumerable.Range( 0, group.BodyCount ).Select( group.GetBody ).ToArray();
		if ( bodies.Any( b => b.ShapeCount == 0 || b.Mass <= 0 || !float.IsFinite(b.Mass) ) ) throw new Exception("Empty ragdoll body.");
		var before = bodies.Select( b => b.Position ).ToArray();
		group.ApplyImpulse( new Vector3( 40, 0, 0 ), true );
		for ( int i = 0; i < 360; i++ )
		{
			world.Step( 1f/60 );
			if ( bodies.Any( b => !b.Position.IsFinite || b.Velocity.Length > 5000 ) ) throw new Exception( $"Unstable ragdoll: {resource.Path}" );
		}
		var bounds = BBox.FromPoints( bodies.Select(b=>b.Position) );
		if ( bounds.Size.Length > 180 || bounds.Mins.z < -20 || bodies.Average(b=>b.Position.z) > before.Average(p=>p.z)-20 )
			throw new Exception( $"Ragdoll failed fall/connection/floor check: {resource.Path}: {bounds}" );
		if ( resource.Path.Contains( "/swat/swat.unit" ) && MathF.Abs( group.Mass - 149 ) > .01f ) throw new Exception( "SWAT authored mass lost." );
		results.Add( new { resource.Path, Bodies = group.BodyCount, Joints = group.Joints.Count(), Mass = group.Mass } );
	}
	finally { world.Delete(); }
}
return new { Models = results.Count, Result = "PASS: bodies, joints, mass, falling, impulse, floor contact and stability", Results = results };
