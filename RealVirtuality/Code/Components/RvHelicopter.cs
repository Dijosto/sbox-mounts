namespace RealVirtuality;

/// <summary>Collective, cyclic and pedal controls for mounted Arma helicopters.</summary>
public sealed class RvHelicopter : Component
{
	[Property] public BaseChair PilotSeat { get; set; }
	[Property] public float StartDuration { get; set; } = 20;
	[Property] public float FullForceAltitude { get; set; } = 1000;
	[Property] public float NoForceAltitude { get; set; } = 3000;
	[Property] public float Lift { get; set; } = 1;
	[Property] public float GroundEffectRadius { get; set; }
	[Property] public float ModelOriginHeight { get; set; }
	[Property] public float[] LiftEnvelope { get; set; }
	[Property] public Vector2 Cyclic { get; set; } = Vector2.One;
	[Property] public float SlipYawResponse { get; set; }
	[Property] public Vector3 PedalAcceleration { get; set; } = Vector3.Up * 3;
	[Property] public Vector3 PitchAcceleration { get; set; } = Vector3.Left * (0.83f * 4.3f);
	[Property] public Vector3 RollAcceleration { get; set; } = Vector3.Forward * (0.97f * 5);
	[Property] public float Pedal { get; set; } = 1;
	[Property] public bool TiltingRotor { get; set; }
	[Property] public float Drag { get; set; } = 1;
	[Property] public float SpeedKmh { get; set; } = 245;
	[Property] public Vector3[] RotorAxes { get; set; }
	[Property] public Vector3[] GearContacts { get; set; }
	[Property] public Vector3[] GearCompressed { get; set; }
	[Property] public Vector3[] GearExtended { get; set; }
	[Property] public SkinnedModelRenderer RotorShadows { get; set; }
	[Property] public ulong SlowRotorMask { get; set; }
	[Property] public ulong CockpitMask { get; set; }
	[Property] public ulong ExteriorMask { get; set; }
	[Property] public ulong FastRotorMask { get; set; }
	[Property] public float[] RotorDegrees { get; set; }
	[Property] public bool[] TailRotors { get; set; }
	[Property] public float MainRotorSpeed { get; set; } = 1;
	[Property] public float TailRotorSpeed { get; set; } = 1.5f;
	[Property] public string EngineStartSound { get; set; }
	[Property] public string EngineStopSound { get; set; }
	[Property] public string EngineSound { get; set; }
	[Property] public string RotorSound { get; set; }
	[Sync] public float Spool { get; private set; }
	[Sync] public bool EngineOn { get; private set; }
	[Sync] public bool AutoHover { get; private set; }

	Rigidbody body;
	SkinnedModelRenderer renderer;
	const float FullRotorRpmPhase = 9.88f;
	float mainPhase, tailPhase;
	float forwardCyclic, lateralCyclic, pedals;
	float bladeCollective, verticalAcceleration;
	readonly MouseAxis horizontalMouse = new();
	readonly MouseAxis verticalMouse = new();
	Connection mousePilot;

	// The stock mouse filter averages up to 200 ms per axis, ending the window at a
	// previous sample larger than five counts. Fast sweeps therefore respond immediately.
	sealed class MouseAxis
	{
		readonly (float Delta, float Time)[] history = new (float, float)[100];
		int next, count;
		public void Reset() => count = 0;
		public float Sample( float delta, float dt )
		{
			float total = delta, duration = dt;
			int used = 0;
			while ( used < count && duration < 0.2f )
			{
				var previous = history[(next + history.Length - used - 1) % history.Length];
				if ( MathF.Abs( previous.Delta ) > 5 ) break;
				total += previous.Delta;
				duration += previous.Time;
				used++;
			}
			history[next] = (delta, dt);
			next = (next + 1) % history.Length;
			count = Math.Min( used + 1, history.Length - 1 );
			return total / duration * MouseGain;
		}
	}
	// Raw mouse axis gain, device multiplier, and helicopter action gain in Standard.
	internal const float MouseGain = 0.0015f * 1.5f * 3f;
	SoundEvent engine, blades, start, stop;
	bool lastEngineOn;
	bool? blurred;
	SoundHandle engineLoop, bladeLoop;

	protected override void OnStart()
	{
		body = GetComponent<Rigidbody>();
		renderer = GetComponent<SkinnedModelRenderer>();
		static SoundEvent Load( string path ) => string.IsNullOrEmpty( path ) ? null : GameResource.Load<SoundEvent>( path );
		engine = Load( EngineSound );
		blades = Load( RotorSound );
		start = Load( EngineStartSound );
		stop = Load( EngineStopSound );
		float sceneGravity = Scene.PhysicsWorld.Gravity.Length;
		if ( sceneGravity > 0 ) body.GravityScale = 9.80665f * RvUtility.Inches / sceneGravity;
	}

	protected override void OnFixedUpdate()
	{
		UpdateLandingGear();
		if ( !Networking.IsHost || !body.IsValid() ) return;
		var pilot = PilotSeat?.SeatPosition?.GetComponentInChildren<PlayerController>()?.Network.Owner;
		int Axis( string positive, string negative ) => (pilot?.Down( positive ) == true ? 1 : 0) - (pilot?.Down( negative ) == true ? 1 : 0);
		if ( pilot is null ) { AutoHover = false; EngineOn = false; }
		else if ( pilot.KeyPressed( "R" ) ) EngineOn = !EngineOn;
		else if ( pilot.Down( "Run" ) ) EngineOn = true;
		if ( pilot?.KeyPressed( "H" ) == true ) AutoHover = !AutoHover;
		float collective = (pilot?.Down( "Run" ) == true ? 1 : 0) - (pilot?.KeyDown( "Z" ) == true || pilot?.Down( "Duck" ) == true ? 1 : 0);
		var mouse = Vector2.Zero;
		bool freeLook = PilotSeat is RvHelicopterPilotSeat seat && seat.FreeLooking( pilot );
		if ( mousePilot != pilot || freeLook )
		{
			horizontalMouse.Reset();
			verticalMouse.Reset();
			mousePilot = pilot;
		}
		if ( pilot is not null && !freeLook )
		{
			var delta = pilot == Connection.Local ? Input.MouseDelta : pilot.MouseDelta;
			float dt = MathF.Max( Time.Delta, 0.001f );
			mouse = new( horizontalMouse.Sample( delta.x, dt ), verticalMouse.Sample( delta.y, dt ) );
		}
		float pitch = Math.Clamp( Axis( "Forward", "Backward" ) + mouse.y, -1, 1 );
		// Standard's HeliLeft/HeliRight action feeds pedals in a hover and cyclic at speed.
		// An opposite turn can level an existing bank even below the speed transition.
		float turn = mouse.x;
		float speed = MathF.Abs( body.Velocity.Dot( WorldRotation.Forward ) ) / RvUtility.Inches;
		float bankShare = Math.Clamp( (speed - 4) * 0.04f, 0, 1 );
		float rightWingHeight = WorldRotation.Right.z;
		if ( turn * rightWingHeight > 0 )
			bankShare = MathF.Max( bankShare, MathF.Min( 1, MathF.Abs( rightWingHeight ) * 6 ) );
		float roll = Math.Clamp( Axis( "Right", "Left" ) + turn * bankShare, -1, 1 );
		float yaw = Math.Clamp( -turn * (1 - bankShare), -1, 1 );
		Fly( EngineOn, pitch, roll, yaw, collective );
	}

	void UpdateLandingGear()
	{
		if ( GearContacts is not { Length: > 0 } || GearCompressed?.Length != GearContacts.Length
			|| GearExtended?.Length != GearContacts.Length || !body.IsValid() ) return;
		var pose = WorldTransform;
		if ( Networking.IsHost && body.PhysicsBody is { } chassis )
		{
			pose.Position = chassis.Transform.Position;
			pose.Rotation = chassis.Transform.Rotation;
		}
		var up = pose.Rotation.Up;
		float dt = Time.Delta;
		for ( int i = 0; i < GearContacts.Length; i++ )
		{
			var top = pose.PointToWorld( GearContacts[i] + GearCompressed[i] );
			var bottom = pose.PointToWorld( GearContacts[i] + GearExtended[i] );
			float travel = (top - bottom).Dot( up );
			if ( travel < 0.01f ) continue;
			var hit = Scene.Trace.Ray( top + up * travel, bottom ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "player" ).Run();
			float fraction = 0;
			if ( hit.Hit && !hit.StartedSolid && hit.Normal.Dot( up ) > 0.35f )
			{
				fraction = Math.Clamp( (hit.HitPosition - bottom).Dot( up ) / travel, 0, 1 );
				if ( Networking.IsHost && body.PhysicsBody is { } physics && body.MotionEnabled )
				{
					float normalSpeed = (body.GetVelocityAtPoint( hit.HitPosition ) - (hit.Body?.GetVelocityAtPoint( hit.HitPosition ) ?? Vector3.Zero)).Dot( hit.Normal );
					float stiffness = Scene.PhysicsWorld.Gravity.Length * body.GravityScale / (0.65f * travel);
					float damping = 1.5f * MathF.Sqrt( stiffness );
					float acceleration = (stiffness * travel * fraction - damping * normalSpeed) / (1 + dt * damping + dt * dt * stiffness);
					// Accumulate all wheel loads before integration so each damper samples the same chassis velocity.
					physics.ApplyForceAt( hit.HitPosition, hit.Normal * (MathF.Max( 0, acceleration ) * physics.Mass / GearContacts.Length) );
				}
			}
			var bone = renderer.IsValid() ? renderer.GetBoneObject( 1 + RotorAxes.Length + i ) : null;
			if ( !bone.IsValid() ) continue;
			bone.Flags |= GameObjectFlags.ProceduralBone;
			bone.LocalPosition = Vector3.Lerp( GearExtended[i], GearCompressed[i], fraction );
		}
	}

	void Fly( bool powered, float pitch, float roll, float yaw, float collective )
	{
		float dt = Time.Delta;
		// Stock MH-9 takes 20 seconds to spin up and 28 seconds to coast down from full speed.
		Spool = Math.Clamp( Spool + dt * (powered ? 1f / Math.Max( StartDuration, dt ) : -1f / 28.2f), 0, 1 );
		if ( body.PhysicsBody is not { } physics ) return;
		float gravity = Scene.PhysicsWorld.Gravity.Length * body.GravityScale;
		var forward = WorldRotation.Forward;
		var left = WorldRotation.Left;
		var velocity = body.Velocity;

		if ( AutoHover )
		{
			pitch = Math.Clamp( -velocity.Dot( forward ) / 500, -0.65f, 0.65f ) + forward.z * 2.2f;
			roll = Math.Clamp( velocity.Dot( left ) / 500, -0.65f, 0.65f ) - left.z * 2.2f;
		}
		// Standard advances the cyclic and pedal positions before computing rotor moments.
		forwardCyclic = MoveControl( forwardCyclic, pitch, 10 * dt );
		lateralCyclic = MoveControl( lateralCyclic, roll, 4 * dt );
		pedals = MoveControl( pedals, yaw, 10 * dt );
		var angular = body.AngularVelocity;
		var up = WorldRotation.Up;
		// The Standard model scales rotor lift and both cyclic moments by altitude above sea level.
		float altitude = WorldPosition.z / RvUtility.Inches;
		float rotorAuthority = altitude <= FullForceAltitude ? 1f : altitude >= NoForceAltitude ? 0f
			: (NoForceAltitude - altitude) / (NoForceAltitude - FullForceAltitude);
		var cyclicAcceleration = PitchAcceleration * (forwardCyclic * Cyclic.x) + RollAcceleration * (lateralCyclic * Cyclic.y);
		var localSpeed = WorldRotation.Inverse * velocity / RvUtility.Inches;
		float longitudinal = MathF.Abs( localSpeed.x );
		float sideFlow = localSpeed.y * (1 + 0.02f * MathF.Abs( localSpeed.y ));
		// Effective yaw response measured from the Standard Huron during a 40 m/s sideslip test.
		float slipResponse = 0.04f + 0.0083f * MathF.Min( MathF.Abs( localSpeed.y ), 40 );
		float slipAcceleration = slipResponse * SlipYawResponse * sideFlow * longitudinal * (0.014f + 0.00024f * longitudinal);
		// A healthy tail rotor produces a moment; its pedal authority fades with longitudinal airspeed.
		float pedalLoad = pedals * Pedal * Spool * Spool * Math.Clamp( 1 - longitudinal / 80, 0, 1 );
		var pedalAcceleration = WorldRotation * PedalAcceleration * pedalLoad;
		// Standard damps angular momentum on all three axes. The rotor contribution grows
		// with longitudinal airspeed; a stopped rotor still leaves some airframe damping.
		float rotorDamping = (2.5f + longitudinal * (0.014f + 0.00024f * longitudinal)) * (Spool + 0.2f);
		// The residual rate is measured from neutral-control hover and engine-off impulses.
		float retained = MathF.Max( 0, 1 - (rotorDamping + 0.4f) * dt );
		body.AngularVelocity = angular * retained + (up * slipAcceleration + pedalAcceleration) * dt
			+ WorldRotation * cyclicAcceleration * (rotorAuthority * Spool * Spool * dt);
		// The Standard collective requests a vertical speed in m/s and anticipates half a second of acceleration.
		float speedError = collective * 10 - velocity.z / RvUtility.Inches - 0.5f * verticalAcceleration;
		float upright = Math.Clamp( 1 + up.z * 10, -1, 1 );
		float requested = Math.Clamp( (bladeCollective + 0.1f * speedError) * upright, -1, 1 );
		bladeCollective = MathF.Max( -0.4f, MoveControl( bladeCollective, MathF.Min( requested, Spool ), dt * 0.25f ) );

		float groundEffect = 0;
		if ( Spool > 0 && GroundEffectRadius > 0 )
		{
			var origin = WorldTransform.PointToWorld( Vector3.Up * ModelOriginHeight );
			float heightScale = 1.5f * GroundEffectRadius;
			var hit = Scene.Trace.Ray( origin, origin + Vector3.Down * (1.2f * heightScale) )
				.IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "player" ).Run();
			if ( hit.Hit )
			{
				float proximity = Math.Clamp( 1.2f - hit.Distance / heightScale, 0, 1 );
				groundEffect = 0.25f * proximity * proximity;
			}
		}
		float inflow = MathF.Max( -5, localSpeed.z + 3 - 18 * Spool * bladeCollective * (1 + groundEffect) );
		float thrust = MathF.Max( -5000, 4000 * SampleLiftEnvelope( localSpeed ) - (6000 + 400 * MathF.Abs( inflow )) * inflow );
		var acceleration = up * (thrust * Lift * Spool * Spool * rotorAuthority * RvUtility.Inches / 3000);
		var resistance = WorldRotation * BodyResistance( localSpeed ) * (Drag * RvUtility.Inches);
		var force = acceleration * physics.Mass - resistance;
		body.ApplyForce( force );
		verticalAcceleration = (force.z / physics.Mass - gravity) / RvUtility.Inches;
	}

	float SampleLiftEnvelope( Vector3 localSpeed )
	{
		if ( LiftEnvelope is not { Length: >= 2 } || SpeedKmh <= 0 ) return 0;
		float speed = MathF.Sqrt( localSpeed.x * localSpeed.x + localSpeed.y * localSpeed.y );
		int last = LiftEnvelope.Length - 1;
		float sample = speed * (3.6f / 1.4f) * last / SpeedKmh;
		int index = (int)MathF.Round( sample - 0.5f );
		// The Standard rotor routine holds the penultimate sample past the end of the curve.
		if ( index >= last ) return LiftEnvelope[last - 1];
		return LiftEnvelope[index] + (LiftEnvelope[index + 1] - LiftEnvelope[index]) * (sample - index);
	}

	// The Standard model evaluates body friction separately on each local axis, in metres per second.
	Vector3 BodyResistance( Vector3 speed )
	{
		float rotorFactor = 0.4f + 0.6f * Spool * Spool;
		float longitudinal = TiltingRotor
			? speed.x * (100 + MathF.Abs( speed.x ) + 0.05f * speed.x * speed.x) + 6 * MathF.Sign( speed.x )
			: speed.x * (50 + 2.05f * MathF.Abs( speed.x )) + 2 * MathF.Sign( speed.x );
		float lateral = speed.y * (50 + 3 * MathF.Abs( speed.y )) + 2 * MathF.Sign( speed.y );
		float vertical = speed.z * (500 + (TiltingRotor ? 4 : 3) * MathF.Abs( speed.z )) + (TiltingRotor ? 15 : 2) * MathF.Sign( speed.z );
		return new( longitudinal, lateral * rotorFactor, vertical * rotorFactor );
	}

	static float MoveControl( float position, float target, float step )
	{
		return Math.Clamp( position + Math.Clamp( target - position, -step, step ), -1f, 1f );
	}

	protected override void OnUpdate()
	{
		if ( EngineOn != lastEngineOn )
		{
			var change = EngineOn ? start : stop;
			if ( change is not null ) Sound.Play( change, WorldPosition );
			lastEngineOn = EngineOn;
		}
		// Stock MH-9 captures bracket the change at 5.76â€“5.79 rpm units on startup
		// and 5.63â€“5.69 on shutdown.
		bool atSpeed = Spool * FullRotorRpmPhase >= (blurred == true ? 5.66f : 5.77f);
		if ( renderer.IsValid() )
		{
			ulong mask = atSpeed ? FastRotorMask : SlowRotorMask;
			if ( CockpitMask != 0 && PilotSeat?.SeatPosition?.GetComponentInChildren<PlayerController>() is { IsProxy: false, ThirdPerson: false } )
				mask = (mask & ~ExteriorMask) | CockpitMask;
			if ( renderer.BodyGroups != mask ) renderer.BodyGroups = mask;
			if ( blurred != atSpeed && RotorShadows.IsValid() ) RotorShadows.Enabled = atSpeed;
			blurred = atSpeed;
		}
		// The stock rotorH animation source cycles about 3.23 times per second at flight RPM.
		float cycles = Time.Delta * Spool * 3.23f;
		mainPhase = (mainPhase + cycles * MainRotorSpeed) % 1;
		tailPhase = (tailPhase + cycles * TailRotorSpeed) % 1;
		for ( int i = 0; renderer.IsValid() && i < (RotorAxes?.Length ?? 0); i++ )
		{
			// Bone objects can be rebuilt with the renderer. Mark the current object as
			// procedural so the animation update takes its pose instead of overwriting it.
			var bone = renderer.GetBoneObject( i + 1 );
			if ( !bone.IsValid() ) continue;
			bone.Flags |= GameObjectFlags.ProceduralBone;
			bone.LocalRotation = Rotation.FromAxis( RotorAxes[i], RotorDegrees[i] * (TailRotors[i] ? tailPhase : mainPhase) );
		}
		UpdateLoop( ref engineLoop, engine );
		UpdateLoop( ref bladeLoop, blades );
	}

	void UpdateLoop( ref SoundHandle handle, SoundEvent sample )
	{
		if ( sample is null ) return;
		if ( Spool <= 0.01f ) { handle?.Stop(); handle = null; return; }
		if ( !handle.IsValid() || !handle.IsPlaying ) handle = Sound.Play( sample, WorldPosition );
		if ( !handle.IsValid() ) return;
		handle.Position = WorldPosition;
		handle.Volume = Spool;
		handle.Pitch = 0.45f + Spool * 0.55f;
	}

	protected override void OnDisabled()
	{
		engineLoop?.Stop();
		bladeLoop?.Stop();
	}
}
