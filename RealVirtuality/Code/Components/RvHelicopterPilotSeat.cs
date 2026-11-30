namespace RealVirtuality;

public sealed class RvHelicopterPilotSeat : BaseChair, ICameraModifier
{
	[Property] public Vector3 ChasePivot { get; set; }
	[Property] public Vector3 ChaseOffset { get; set; }
	[Property] public float PilotFov { get; set; } = 0.75f;
	Angles headAngles;
	Connection latchedPilot;
	PlayerController occupant;
	double tapStarted = double.NegativeInfinity;
	bool firstTapReleased;

	internal bool FreeLooking( Connection pilot ) => pilot is not null && (pilot == latchedPilot
		|| pilot.KeyDown( "ALT" ) || pilot.KeyDown( "RALT" ));

	protected override void OnUpdate()
	{
		var seated = SeatPosition?.GetComponentInChildren<PlayerController>();
		if ( seated != occupant )
		{
			occupant = seated;
			latchedPilot = null;
			tapStarted = double.NegativeInfinity;
			firstTapReleased = false;
			headAngles = default;
		}
		if ( seated is not { IsProxy: false } ) return;

		// Arma uses the double-click interval for the two presses and caps the first hold at 200 ms.
		double now = RealTime.NowDouble;
		if ( Input.Keyboard.Pressed( "ALT" ) )
		{
			if ( firstTapReleased && now - tapStarted < 0.5 )
			{
				bool latch = latchedPilot is null;
				latchedPilot = latch ? Connection.Local : null;
				if ( !Networking.IsHost ) SetFreeLookLatch( latch );
				tapStarted = double.NegativeInfinity;
			}
			else tapStarted = now;
			firstTapReleased = false;
		}
		if ( Input.Keyboard.Released( "ALT" ) )
			firstTapReleased = now - tapStarted < 0.2;

		if ( !FreeLooking( Connection.Local ) )
		{
			headAngles = default;
			return;
		}
		float dt = Time.Delta;
		if ( dt <= 0 ) return;
		var delta = Input.MouseDelta;
		float gain = RvHelicopter.MouseGain * (seated.ThirdPerson ? 0.75f : PilotFov) / 0.7f;
		float yaw = Math.Clamp( delta.x * gain, -6f * dt, 6f * dt );
		float pitch = Math.Clamp( delta.y * gain, -4f * dt, 4f * dt );
		const float degrees = 180f / MathF.PI;
		headAngles.yaw = Math.Clamp( headAngles.yaw - yaw * degrees, YawRange.x, YawRange.y );
		headAngles.pitch = Math.Clamp( headAngles.pitch + pitch * degrees, PitchRange.x, PitchRange.y );
	}

	[Rpc.Host]
	void SetFreeLookLatch( bool latch )
	{
		var seated = SeatPosition?.GetComponentInChildren<PlayerController>();
		if ( seated is null || seated.Network.Owner != Rpc.Caller ) return;
		occupant = seated;
		latchedPilot = latch ? Rpc.Caller : null;
	}

	public override Transform CalculateEyeTransform( PlayerController controller )
	{
		if ( !controller.IsProxy )
			controller.EyeAngles = headAngles;
		return base.CalculateEyeTransform( controller );
	}

	int ICameraModifier.CameraOrder => 110;

	void ICameraModifier.ModifyCamera( CameraComponent camera, ref CameraView view )
	{
		if ( Scene.Camera != camera || SeatPosition?.GetComponentInChildren<PlayerController>() is not { IsProxy: false } pilot ) return;
		var eye = CalculateEyeTransform( pilot );
		view.Rotation = eye.Rotation;
		// Default Arma profile, measured by projecting a pair of points in the internal and external views.
		const float verticalFov = 58.72f;
		view.FieldOfView = camera.FovAxis == CameraComponent.Axis.Vertical ? verticalFov
			: Screen.CreateVerticalFieldOfView( verticalFov, Screen.Aspect );
		if ( !pilot.ThirdPerson )
		{
			view.Position = eye.Position;
			view.ZNear = MathF.Min( view.ZNear, 1f );
			return;
		}
		var heading = Rotation.FromYaw( WorldRotation.Yaw() );
		view.Rotation = heading * pilot.EyeAngles.ToRotation();
		var focus = WorldTransform.PointToWorld( ChasePivot );
		var target = focus + view.Rotation * (ChaseOffset * WorldScale);
		var trace = Scene.Trace.Ray( focus, target ).Radius( 8 ).IgnoreGameObjectHierarchy( GameObject ).Run();
		view.Position = trace.EndPosition;
	}
}
