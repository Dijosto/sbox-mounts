namespace Cyberpunk2077;

/// <summary>
/// A free-flying camera for exploring Night City: move with the movement keys, look with the mouse, jump and duck to
/// rise and sink, run to go faster. The city has no collision, so it flies through everything. It steps aside while
/// another main camera, such as a game's player camera, is in the scene.
/// </summary>
[Title( "Fly Camera" ), Category( "Cyberpunk 2077" ), Icon( "flight" )]
public sealed class NightCityFlyCamera : Component
{
	/// <summary>
	/// Inches per second; 600 is about 15 m/s.
	/// </summary>
	[Property]
	public float Speed { get; set; } = 600;

	[Property]
	public float RunMultiplier { get; set; } = 10;

	Angles _look;

	protected override void OnEnabled() => _look = WorldRotation.Angles();

	protected override void OnUpdate()
	{
		if ( IsProxy || GetComponent<CameraComponent>( true ) is not { } camera ) return;

		var otherCamera = Scene.GetAllComponents<CameraComponent>().Any( c => c != camera && c.Enabled && c.IsMainCamera );
		camera.Enabled = !otherCamera;
		if ( otherCamera ) return;

		_look += Input.AnalogLook;
		_look.pitch = Math.Clamp( _look.pitch, -89, 89 );
		_look.roll = 0;
		WorldRotation = _look.ToRotation();

		var direction = WorldRotation * Input.AnalogMove;
		if ( Input.Down( "jump" ) ) direction += Vector3.Up;
		if ( Input.Down( "duck" ) ) direction -= Vector3.Up;
		if ( direction.IsNearlyZero() ) return;

		var speed = Speed * (Input.Down( "run" ) ? RunMultiplier : 1);
		WorldPosition += direction.Normal * speed * Time.Delta;
	}
}
