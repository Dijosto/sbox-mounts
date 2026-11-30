namespace RealVirtuality;

/// <summary>Applies the mounted parking brake at each grounded tyre with a configured brake.</summary>
public sealed class RvVehicleHandbrake : Component
{
	[Property] public BaseChair Seat { get; set; }
	[Property, InputAction] public string Action { get; set; } = "Jump";
	[Property] public Vector3[] Hubs { get; set; }
	[Property] public Vector2 Radii { get; set; }
	[Property] public Vector2 Droop { get; set; }
	[Property] public Vector2 Torque { get; set; }

	Rigidbody body;

	protected override void OnStart() => body = GetComponent<Rigidbody>();

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost || !Seat.IsValid() || Seat.GetOccupant()?.Network.Owner?.Down( Action ) != true )
			return;
		if ( !body.IsValid() || body.PhysicsBody is not { } physics || Hubs is not { Length: 4 } )
			return;

		float scale = MathF.Max( MathF.Abs( WorldScale.z ), 0.01f );
		var up = WorldRotation.Up;
		var gravity = Scene.PhysicsWorld.Gravity * body.GravityScale;
		float wheelbase = Hubs[0].x - Hubs[2].x;
		float frontLoad = MathF.Abs( wheelbase ) > 1 ? Math.Clamp( (physics.LocalMassCenter.x / WorldScale.x - Hubs[2].x) / wheelbase, 0, 1 ) : 0.5f;
		for ( int i = 0; i < 4; i++ )
		{
			bool front = i < 2;
			float torque = front ? Torque.x : Torque.y;
			// Legacy Arma vehicles have no per-wheel handbrake data. Use a rear parking brake.
			if ( torque == 0 || (torque < 0 && front) ) continue;

			float radius = (front ? Radii.x : Radii.y) * scale;
			if ( radius <= 0 ) continue;
			var hub = WorldTransform.PointToWorld( Hubs[i] );
			float reach = radius + (front ? Droop.x : Droop.y) * scale;
			var hit = Scene.Trace.Ray( hub + up * radius, hub - up * reach ).IgnoreGameObjectHierarchy( GameObject.Root ).WithoutTags( "player" ).Run();
			if ( !hit.Hit || hit.StartedSolid || hit.Normal.Dot( up ) < 0.5f ) continue;

			var forward = WorldRotation.Forward;
			forward = (forward - hit.Normal * forward.Dot( hit.Normal )).Normal;
			float wheelMass = physics.Mass * 0.5f * (front ? frontLoad : 1f - frontLoad);
			float grip = MathF.Max( 0, -gravity.Dot( hit.Normal ) ) * wheelMass * (hit.Surface?.Friction ?? 1f) * 0.85f;
			float force = torque < 0 ? grip : MathF.Min( grip, torque * RvUtility.Inches * RvUtility.Inches * scale * scale * scale * scale / radius );
			var relative = body.GetVelocityAtPoint( hit.HitPosition ) - (hit.Body?.GetVelocityAtPoint( hit.HitPosition ) ?? Vector3.Zero);
			float stop = -(relative + gravity * Time.Delta).Dot( forward ) * wheelMass;
			float impulse = Math.Clamp( stop, -force * Time.Delta, force * Time.Delta );
			physics.ApplyImpulseAt( hit.HitPosition, forward * impulse );
		}
	}
}
