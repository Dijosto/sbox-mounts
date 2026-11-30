using System.Collections;

namespace RealVirtuality;

/// <summary>
/// Builds a spawnable Sandbox vehicle <see cref="PrefabFile"/> for a DayZ car, wiring Sandbox's native
/// <c>FourWheelVehicle</c> (including driver hand/foot IK), <c>VehicleCamera</c>, <c>VehicleLights</c>
/// (with beam cookies and DayZ switch sounds), <c>VehicleSounds</c> (full DayZ 5-band RPM, offload,
/// horn, suspension thumps, skid, and light/med/heavy crash sounds), and <see cref="BaseChair"/> seats.
/// </summary>
internal sealed class VehiclePrefabLoader( DrivableVehicle vehicle, VehicleModelLoader modelLoader, string vehicleModelPath ) : ResourceLoader<RvGameMount>
{
	PrefabFile prefab;

	protected override object Load()
	{
		// Ensure the rigged vehicle model is loaded first so we have exact wheel radii, seats, steering wheel, and headlights.
		var model = Model.Load( vehicleModelPath );
		var layout = modelLoader.Layout ?? new VehicleLayout();

		var builder = new PrefabBuilder().WithName( Path )
			.WithMetadata( "Title", vehicle.Title )
			.WithMetadata( "Group", Host.Title )
			.WithMetadata( "PreviewModel", vehicleModelPath );

		using ( builder.Scope() )
		{
			Game.ActiveScene.Enabled = false;

			var root = new GameObject( true, vehicle.Title );
			root.NetworkMode = NetworkMode.Object;

			var prop = root.AddComponent<Prop>();
			prop.Model = model;
			prop.IsStatic = false;

			var renderer = root.AddComponent<SkinnedModelRenderer>();
			renderer.Model = model;
			renderer.CreateBoneObjects = true;
			renderer.UseAnimGraph = false;

			var collider = root.AddComponent<ModelCollider>();
			collider.Model = model;

			var body = root.AddComponent<Rigidbody>();
			body.MassOverride = layout.MassKg;
			body.LinearDamping = 0.05f;
			body.AngularDamping = 0.05f;

			// Driver seat (BaseChair is in Sandbox.Engine)
			var driverSeat = CreateSeat( root, "Driver Seat", layout.DriverSeat, layout.Bounds, vehicle.FlightConfig is null ? "Drive" : "Pilot", vehicle.FlightConfig is null ? "directions_car" : "flight", isDriver: true, helicopterPilot: vehicle.FlightConfig is not null );

			if ( layout.PilotEye is { } eye ) driverSeat.EyePosition.LocalPosition = eye;
			if ( driverSeat is RvHelicopterPilotSeat pilotSeat )
			{
				var flightView = vehicle.FlightConfig;
				pilotSeat.ChasePivot = layout.MassCenter;
				pilotSeat.ChaseOffset = flightView.ArrayValue( "extCameraPosition" ) is [var right, var up, var forward]
					? new Vector3( RvConfig.ToNumber( forward ), -RvConfig.ToNumber( right ), RvConfig.ToNumber( up ) ) * RvUtility.Inches
					: new Vector3( -layout.Bounds.Size.Length, 0, layout.Bounds.Size.z * 0.5f );
				if ( flightView.Classes.GetValueOrDefault( "ViewPilot" ) is { } view )
				{
					pilotSeat.PilotFov = view.Number( "initFov", 0.75f );
					pilotSeat.PitchRange = new( -view.Number( "maxAngleX", 85 ), -view.Number( "minAngleX", -65 ) );
					pilotSeat.YawRange = new( -view.Number( "maxAngleY", 150 ), -view.Number( "minAngleY", -150 ) );
				}
			}

			// Passenger seats
			for ( int i = 0; i < layout.PassengerSeats.Count; i++ )
			{
				var seatObj = new GameObject( root, true, $"Passenger Seat {i + 1}" );
				CreateSeat( seatObj, $"Passenger {i + 1}", layout.PassengerSeats[i], layout.Bounds, "Sit", "airline_seat_recline_normal", isDriver: false );
			}

			// Sandbox's FourWheelVehicle, VehicleCamera, VehicleLights, and VehicleSounds live in the sandbox addon
			// assembly and are discovered via TypeLibrary when running in Sandbox.
			if ( vehicle.FlightConfig is { } flight )
			{
				var heli = root.AddComponent<RvHelicopter>();
				body.LinearDamping = 0;
				body.OverrideMassCenter = true;
				body.MassCenterOverride = layout.MassCenter;
				heli.PilotSeat = driverSeat;
				if ( layout.PitchAcceleration.y > 0 && layout.RollAcceleration.x > 0 )
				{
					heli.SlipYawResponse = layout.SlipYawResponse;
					if ( layout.PedalAcceleration.z > 0 ) heli.PedalAcceleration = layout.PedalAcceleration;
					heli.PitchAcceleration = layout.PitchAcceleration;
					heli.RollAcceleration = layout.RollAcceleration;
				}
				heli.EngineStartSound = vehicle.EngineStartSound;
				heli.EngineStopSound = vehicle.EngineStopSound;
				heli.SlowRotorMask = layout.SlowRotorMask;
				heli.CockpitMask = layout.CockpitMask;
				heli.ExteriorMask = layout.ExteriorMask;
				heli.FastRotorMask = layout.FastRotorMask;
				prop.BodyGroups = layout.SlowRotorMask;
				renderer.BodyGroups = layout.SlowRotorMask;
				if ( layout.ShadowRotorMask != 0 && layout.FastRotorMask != layout.SlowRotorMask )
				{
					var blades = new GameObject( root, true, "Rotor shadows" ).AddComponent<SkinnedModelRenderer>();
					blades.Model = model;
					blades.BoneMergeTarget = renderer;
					blades.BodyGroups = layout.ShadowRotorMask;
					blades.RenderType = ModelRenderer.ShadowRenderType.ShadowsOnly;
					blades.Enabled = false;
					heli.RotorShadows = blades;
				}
				heli.RotorAxes = layout.RotorAxes;
				heli.GearContacts = layout.GearContacts;
				heli.GearCompressed = layout.GearCompressed;
				heli.GearExtended = layout.GearExtended;
				heli.RotorDegrees = layout.RotorDegrees;
				heli.TailRotors = layout.TailRotors;
				heli.MainRotorSpeed = flight.Number( "mainRotorSpeed", 1 );
				heli.TailRotorSpeed = flight.Number( "backRotorSpeed", 1.5f );
				heli.StartDuration = flight.Number( "startDuration", 20 );
				heli.FullForceAltitude = flight.Number( "altFullForce", 1000 );
				heli.NoForceAltitude = flight.Number( "altNoForce", 3000 );
				heli.GroundEffectRadius = layout.GroundEffectRadius;
				heli.ModelOriginHeight = layout.ModelOriginHeight;
				heli.Lift = flight.Number( "liftForceCoef", 1 );
				heli.LiftEnvelope = flight.ArrayValue( "envelope" ).Select( value => RvConfig.ToNumber( value ) ).ToArray();
				heli.Cyclic = new( flight.Number( "cyclicForwardForceCoef", 1 ), flight.Number( "cyclicAsideForceCoef", 1 ) );
				heli.Pedal = flight.Number( "backRotorForceCoef", 1 );
				heli.TiltingRotor = flight.Number( "maxMainRotorDive", 0 ) * MathF.PI / 180f > 0.01f;
				heli.Drag = flight.Number( "bodyFrictionCoef", 1 );
				heli.SpeedKmh = flight.Number( "maxSpeed", 245 );
				heli.EngineSound = vehicle.EngineSound;
				heli.RotorSound = vehicle.RotorSound;
			}
			else
			{
				var vehicleComp = CreateFourWheelVehicle( root, driverSeat, layout );
				CreateVehicleCamera( root );
				if ( vehicleComp is not null )
				{
					CreateVehicleLights( root, vehicleComp, layout );
					CreateVehicleSounds( root, vehicleComp, layout );

					var fx = root.AddComponent<RvVehicleEffects>();
					fx.LeftTaillightPos = layout.LeftTaillightPos;
					fx.RightTaillightPos = layout.RightTaillightPos;
					fx.LeftHeadlightPos = layout.LeftHeadlightPos;
					fx.RightHeadlightPos = layout.RightHeadlightPos;
					if ( layout.WheelPositions.Length >= 4 )
					{
						fx.RearLeftWheelPos = layout.WheelPositions[2];
						fx.RearRightWheelPos = layout.WheelPositions[3];
					}
				}
			}
		}

		return prefab = builder.Create();
	}


	static BaseChair CreateSeat( GameObject owner, string label, Transform seatTx, BBox bounds, string tooltip, string icon, bool isDriver, bool helicopterPilot = false )
	{
		var seatPos = new GameObject( owner, true, $"{label} Position" );
		seatPos.LocalPosition = seatTx.Position;
		seatPos.LocalRotation = seatTx.Rotation;

		// Where the game's seated crew dummy has its eyes, above the hip the seat sits under.
		var eyePos = new GameObject( owner, true, $"{label} Eye" );
		eyePos.LocalPosition = seatTx.Position + Vector3.Up * VehicleModelLoader.CrewHipHeight + VehicleModelLoader.CrewEyeFromHip;

		var exits = new List<GameObject>();
		float sideOffset = bounds.Size.y * 0.5f + 24f;
		bool leftSide = seatTx.Position.y >= 0f;

		var primaryExit = new GameObject( owner, true, $"{label} Exit Primary" );
		primaryExit.LocalPosition = new Vector3( seatTx.Position.x, leftSide ? sideOffset : -sideOffset, bounds.Mins.z + 18f );
		exits.Add( primaryExit );

		var altExit = new GameObject( owner, true, $"{label} Exit Alt" );
		altExit.LocalPosition = new Vector3( seatTx.Position.x, leftSide ? -sideOffset : sideOffset, bounds.Mins.z + 18f );
		exits.Add( altExit );

		var topExit = new GameObject( owner, true, $"{label} Exit Top" );
		topExit.LocalPosition = new Vector3( seatTx.Position.x, seatTx.Position.y, bounds.Maxs.z + 24f );
		exits.Add( topExit );

		BaseChair chair = helicopterPilot ? owner.AddComponent<RvHelicopterPilotSeat>() : owner.AddComponent<BaseChair>();
		chair.SeatPosition = seatPos;
		chair.EyePosition = eyePos;
		chair.ExitPoints = exits.ToArray();
		chair.SitHeight = VehicleModelLoader.CrewSitHeight;
		chair.TooltipTitle = tooltip;
		chair.TooltipIcon = icon;
		chair.PitchRange = new Vector2( -60f, 60f );
		chair.YawRange = isDriver ? new Vector2( -120f, 120f ) : new Vector2( -110f, 110f );
		if ( helicopterPilot )
		{
			chair.PitchRange = new( -89, 89 );
			chair.YawRange = new( -180, 180 );
		}
		return chair;
	}

	Component CreateFourWheelVehicle( GameObject root, BaseChair driverSeat, VehicleLayout layout )
	{
		var type = TypeLibrary.GetType( "FourWheelVehicle" );
		if ( type is null )
			return null;

		var comp = root.Components.Create( type );
		SetProp( comp, "Seat", driverSeat );
		SetProp( comp, "WheelObstacleCollisions", true );
		SetProp( comp, "Gravity", 9.80665f * RvUtility.Inches );
		// The game's steering wheel animation turns half a turn either way over the whole steering input,
		// which is how far this one turns at full lock.
		SetProp( comp, "SteeringWheelAxis", layout.SteeringWheelAxis );
		SetProp( comp, "SteeringWheelAngle", 180f );
		SetProp( comp, "DriverTilt", 10f );
		SetProp( comp, "MaxSway", 8f );

		// Driver IK targets (hands on steering wheel, horn hub, and feet on pedals).
		var wheelCenter = layout.SteeringWheelPos;
		var leftHand = new GameObject( root, true, "IK Left Hand" );
		leftHand.LocalPosition = wheelCenter + new Vector3( -2f, 6.5f, 1.5f );
		leftHand.LocalRotation = Rotation.From( 0f, -15f, -75f );

		var rightHand = new GameObject( root, true, "IK Right Hand" );
		rightHand.LocalPosition = wheelCenter + new Vector3( -2f, -6.5f, 1.5f );
		rightHand.LocalRotation = Rotation.From( 0f, 15f, 75f );

		var hornHand = new GameObject( root, true, "IK Horn Hand" );
		hornHand.LocalPosition = wheelCenter + new Vector3( -3f, 0f, 0f );
		hornHand.LocalRotation = Rotation.From( 0f, 0f, 90f );

		var footBase = new Vector3( layout.DriverSeat.Position.x + 22f, layout.DriverSeat.Position.y, layout.Bounds.Mins.z + 10f );
		var leftFoot = new GameObject( root, true, "IK Clutch Foot" );
		leftFoot.LocalPosition = footBase + new Vector3( 0f, 5.5f, 0f );

		var rightFoot = new GameObject( root, true, "IK Gas Foot" );
		rightFoot.LocalPosition = footBase + new Vector3( 0f, -5.5f, 0f );

		var brakeFoot = new GameObject( root, true, "IK Brake Foot" );
		brakeFoot.LocalPosition = footBase + new Vector3( 0f, -1.5f, 1f );

		SetProp( comp, "LeftHand", leftHand );
		SetProp( comp, "RightHand", rightHand );
		SetProp( comp, "HornHand", hornHand );
		SetProp( comp, "LeftFoot", leftFoot );
		SetProp( comp, "RightFoot", rightFoot );
		SetProp( comp, "BrakeFoot", brakeFoot );

		var massCenter = layout.MassCenter;

		if ( GetProp( comp, "Body" ) is { } body )
		{
			SetProp( body, "MassOverride", layout.MassKg );
			// The wheel solver applies all lateral force at the road surface. Limit its roll lever arm
			// on narrow, tall bodies using the smaller of the front and rear track widths.
			var center = massCenter;
			if ( layout.WheelPositions is { Length: 4 } hubs )
			{
				float track = MathF.Min( MathF.Abs( hubs[0].y - hubs[1].y ), MathF.Abs( hubs[2].y - hubs[3].y ) );
				if ( track > 1f )
					center = center.WithZ( MathF.Min( center.z, track * 0.34f ) );
			}
			SetProp( body, "MassCenterOverride", center );
			SetProp( body, "AddGravity", 0f );
			SetProp( body, "MaxAngularVelocity", 720f );

		}

		// Convert the source drivetrain to the controller units.
		if ( GetProp( comp, "Engine" ) is { } engine )
		{
			// Older configs often supply gearing and top speed but no power rating. Size their
			// starting tractive force to the loaded chassis through its own first gear.
			float wheelMetres = MathF.Max( layout.FrontWheelRadius, layout.RearWheelRadius ) / RvUtility.Inches;
			float firstGear = MathF.Max( 1f, vehicle.GearRatios[0] * vehicle.AxleRatio );
			float launchAcceleration = layout.MassKg >= 10000 ? 1.8f : 3.2f;
			float fallbackPower = layout.MassKg * launchAcceleration * wheelMetres * vehicle.MaxRpm * MathF.Tau / (60f * 745f * firstGear);
			SetProp( engine, "Horsepower", vehicle.Horsepower > 0 ? vehicle.Horsepower : MathF.Max( 135f, fallbackPower ) );
			SetProp( engine, "MaxRpm", vehicle.MaxRpm );
			float circumference = vehicle.WheelCircumference > 0 ? vehicle.WheelCircumference
				: MathF.Tau * MathF.Max( layout.FrontWheelRadius, layout.RearWheelRadius ) / RvUtility.Inches;
			float speedAtRedline = vehicle.MaxRpm * circumference * 60 / (1609.344f * vehicle.AxleRatio);
			float maxSpeed = vehicle.MaxSpeedMph > 0 ? vehicle.MaxSpeedMph : speedAtRedline / vehicle.GearRatios[^1];
			SetProp( engine, "MaxSpeed", maxSpeed );
			SetProp( engine, "MaxReverseSpeed", vehicle.ReverseRatio > 0 ? speedAtRedline / vehicle.ReverseRatio : 16f );
			SetProp( engine, "AxleRatio", vehicle.AxleRatio );
			SetProp( engine, "GearRatios", new List<float>( vehicle.GearRatios ) );
			SetProp( engine, "ShiftUpRpm", vehicle.ShiftUpRpm );
			SetProp( engine, "ShiftDownRpm", vehicle.ShiftDownRpm );
			SetProp( engine, "BoostForce", 0.5f );
			SetProp( engine, "BoostMaxSpeed", maxSpeed );
			SetProp( engine, "BoostLowSpeedFactor", 1f );
		}

		// Retain full parking lock and narrow the steering range at road speed.
		if ( GetProp( comp, "Steering" ) is { } steering )
		{
			SetProp( steering, "DegreesSlow", vehicle.MaxSteeringDegrees );
			SetProp( steering, "DegreesFast", MathF.Min( vehicle.MaxSteeringDegrees, 17f ) );
			SetProp( steering, "DegreesBoost", MathF.Min( vehicle.MaxSteeringDegrees, 16f ) );
			SetProp( steering, "SpeedSlow", 4f );
			SetProp( steering, "SpeedFast", 22f );
			SetProp( steering, "SteeringRateSlow", 2.4f );
			SetProp( steering, "SteeringRateFast", 2.4f );
			SetProp( steering, "SteeringExponent", 1.3f );
			SetProp( steering, "TurnThrottleReduceFast", 0.15f );
			SetProp( steering, "SteeringRestRateSlow", 4f );
			SetProp( steering, "SteeringRestRateFast", 2f );
			SetProp( steering, "PowerSlideAccel", 0f );
		}

		void ConfigureAxle( string name, DrivableVehicle.Axle axle, float radius, float width, float drive, float brakeShare )
		{
			if ( GetProp( comp, name ) is not { } target )
				return;

			SetProp( target, "WheelRadius", radius );
			SetProp( target, "TyreWidth", width );
			SetProp( target, "Friction", name == "FrontAxle" ? 1.14f : 1.25f );
			SetProp( target, "WheelMass", axle.WheelMass > 0 ? axle.WheelMass : 25f );
			SetProp( target, "TorqueFactor", drive );
			SetProp( target, "SpringAdditionalLength", axle.TravelDown * RvUtility.Inches );
			SetProp( target, "MaximumCompression", axle.TravelUp * RvUtility.Inches );
			// The raycast spring has no preload. It must carry the static axle load before it runs out of droop.
			float frontX = layout.WheelPositions.Length >= 4 ? layout.WheelPositions[0].x : 0f;
			float rearX = layout.WheelPositions.Length >= 4 ? layout.WheelPositions[2].x : 0f;
			float frontLoad = MathF.Abs( frontX - rearX ) > 1f ? Math.Clamp( (massCenter.x - rearX) / (frontX - rearX), 0.05f, 0.95f ) : 0.5f;
			float wheelLoad = 0.5f * (name == "FrontAxle" ? frontLoad : 1f - frontLoad);
			float sag = MathF.Max( axle.TravelDown, 0.025f );
			float spring = MathF.Max( axle.Stiffness / layout.MassKg, wheelLoad * 9.80665f / sag );
			SetProp( target, "SpringConstant", spring );
			SetProp( target, "StabilizerConstant", 30f );
			if ( axle.Compression > 0 ) SetProp( target, "SpringDampingCompression", axle.Compression / layout.MassKg );
			if ( axle.Damping > 0 ) SetProp( target, "SpringDamping", axle.Damping / layout.MassKg );

			// Sandbox converts each axle's brake factor into per-wheel torque using half the vehicle weight.
			float wheelMass = 2 * ((vehicle.Front.WheelMass > 0 ? vehicle.Front.WheelMass : 25f) + (vehicle.Rear.WheelMass > 0 ? vehicle.Rear.WheelMass : 25f));
			float referenceTorque = 0.5f * 9.80665f * (layout.MassKg + wheelMass) * radius / RvUtility.Inches;
			SetProp( target, "BrakeFactor", axle.BrakeTorque > 0 && referenceTorque > 0 ? axle.BrakeTorque / referenceTorque : brakeShare );
		}

		ConfigureAxle( "FrontAxle", vehicle.Front, layout.FrontWheelRadius, layout.FrontTyreWidth, vehicle.FrontTorqueFactor, vehicle.FrontBrakeFactor );
		ConfigureAxle( "RearAxle", vehicle.Rear, layout.RearWheelRadius, layout.RearTyreWidth, 1 - vehicle.FrontTorqueFactor, 1 - vehicle.FrontBrakeFactor );
		if ( layout.WheelPositions.Length == 4 && GetProp( comp, "Handbrake" ) is { } binding )
		{
			var brake = root.AddComponent<RvVehicleHandbrake>();
			brake.Seat = driverSeat;
			brake.Action = GetProp( binding, "Action" ) as string ?? "Jump";
			brake.Hubs = layout.WheelPositions;
			brake.Radii = new( layout.FrontWheelRadius, layout.RearWheelRadius );
			brake.Droop = new Vector2( vehicle.Front.TravelDown, vehicle.Rear.TravelDown ) * RvUtility.Inches;
			brake.Torque = new( vehicle.Front.HandbrakeTorque, vehicle.Rear.HandbrakeTorque );
			SetProp( binding, "Action", null );
			SetProp( comp, "Handbrake", binding );
		}
		if ( vehicle.TorqueCurve.Length >= 2 )
		{
			var torque = root.AddComponent<RvEngineTorque>();
			torque.Vehicle = comp;
			torque.Samples = vehicle.TorqueCurve;
			torque.Redline = vehicle.MaxRpm;
			torque.LaunchRpm = vehicle.LaunchRpm;
		}

		return comp;
	}

	void CreateVehicleCamera( GameObject root )
	{
		var type = TypeLibrary.GetType( "VehicleCamera" );
		if ( type is null )
			return;

		var cam = root.Components.Create( type );
		SetProp( cam, "Distance", vehicle.CameraDistance );
		SetProp( cam, "Height", vehicle.CameraHeight );
		SetProp( cam, "LookHeight", vehicle.CameraHeight * 0.6f );
		SetProp( cam, "LookAhead", 45f );
	}

	void CreateVehicleLights( GameObject root, Component vehicleComp, VehicleLayout layout )
	{
		var type = TypeLibrary.GetType( "VehicleLights" );
		if ( type is null )
			return;

		var lights = root.Components.Create( type );
		SetProp( lights, "Vehicle", vehicleComp );

		var lowCookie = Texture.Load( "vehicles/buggy/textures/headlight_low.png" );
		if ( lowCookie.IsValid() ) SetProp( lights, "LowBeamCookie", lowCookie );
		var highCookie = Texture.Load( "vehicles/buggy/textures/headlight_high.png" );
		if ( highCookie.IsValid() ) SetProp( lights, "HighBeamCookie", highCookie );

		if ( vehicle.Sounds is { } set )
		{
			if ( LoadSound( set.LightOn ) is { } on ) SetProp( lights, "SwitchOnSound", on );
			if ( LoadSound( set.LightOff ) is { } off ) SetProp( lights, "SwitchOffSound", off );
		}

		var lowBeams = new List<SpotLight>();
		var highBeams = new List<SpotLight>();

		SpotLight AddLamp( string name, Vector3 localPos, float pitchDown )
		{
			var obj = new GameObject( root, true, name );
			obj.LocalPosition = localPos;
			obj.LocalRotation = Rotation.From( pitchDown, 0, 0 );
			var spot = obj.AddComponent<SpotLight>();
			spot.Enabled = false;
			spot.Shadows = false;
			return spot;
		}

		lowBeams.Add( AddLamp( "Headlight Left Low", layout.LeftHeadlightPos, 7f ) );
		lowBeams.Add( AddLamp( "Headlight Right Low", layout.RightHeadlightPos, 7f ) );
		highBeams.Add( AddLamp( "Headlight Left High", layout.LeftHeadlightPos, 2f ) );
		highBeams.Add( AddLamp( "Headlight Right High", layout.RightHeadlightPos, 2f ) );

		SetProp( lights, "LowBeams", lowBeams );
		SetProp( lights, "HighBeams", highBeams );
	}

	void CreateVehicleSounds( GameObject root, Component vehicleComp, VehicleLayout layout )
	{
		var type = TypeLibrary.GetType( "VehicleSounds" );
		if ( type is null )
			return;

		var sounds = root.Components.Create( type );
		SetProp( sounds, "Vehicle", vehicleComp );
		SetProp( sounds, "ShiftPops", false );

		var exhaust = new GameObject( root, true, "Exhaust" );
		exhaust.LocalPosition = layout.ExhaustPos;
		exhaust.LocalRotation = Rotation.From( 0f, 180f, 0f );
		SetProp( sounds, "Exhaust", exhaust );

		if ( vehicle.Sounds is not { } set )
			return;

		if ( LoadSound( set.Horn ) is { } horn ) SetProp( sounds, "HornSound", horn );
		if ( LoadSound( set.Skid ) is { } skid ) SetProp( sounds, "SkidSound", skid );
		if ( LoadSound( set.Suspension ) is { } susp ) SetProp( sounds, "SuspensionSound", susp );

		// Let RvEngineAudio drive continuous RPM-pitched DayZ engine loops; clear VehicleSounds' state clips
		// so they don't overlap as flat unpitched drones while keeping Horn, Skid, Suspension, and CrashSounds.
		if ( GetProp( sounds, "States" ) is IList stateList )
		{
			foreach ( var entry in stateList )
				SetProp( entry, "Sound", null );
		}

		var engineAudio = root.AddComponent<RvEngineAudio>();
		engineAudio.StartSound = set.Start;
		engineAudio.StopSound = set.Stop;
		engineAudio.IdleSound = set.Idle;
		engineAudio.Rpm1Sound = set.Rpm1;
		engineAudio.Rpm2Sound = set.Rpm2;
		engineAudio.Rpm3Sound = set.Rpm3;
		engineAudio.Rpm4Sound = set.Rpm4;
		engineAudio.Rpm5Sound = set.Rpm5;
		engineAudio.OffloadSound = set.OffloadLow ?? set.OffloadHigh;
		engineAudio.MaxRpm = vehicle.MaxRpm;

		// Map DayZ light, medium, and heavy collision clips onto VehicleSounds.CrashSounds.
		if ( GetProp( sounds, "CrashSounds" ) is IList crashList )
		{
			var light = LoadSound( set.CrashLight );
			var med = LoadSound( set.CrashMedium ) ?? light;
			var heavy = LoadSound( set.CrashHeavy ) ?? med;
			for ( int i = 0; i < crashList.Count; i++ )
			{
				var clip = i switch { 0 => light, 1 => med, _ => heavy };
				if ( clip is not null )
					SetProp( crashList[i], "Sound", clip );
			}
		}
	}

	static SoundEvent LoadSound( string path ) =>
		string.IsNullOrEmpty( path ) ? null : GameResource.Load<SoundEvent>( path );

	static object GetProp( object target, string name ) =>
		TypeLibrary.GetType( target.GetType() )?.GetProperty( name )?.GetValue( target );

	static void SetProp( object target, string name, object value )
	{
		var prop = TypeLibrary.GetType( target.GetType() )?.GetProperty( name );
		if ( prop is not null && prop.CanWrite )
			prop.SetValue( target, value );
	}

	protected override void Shutdown()
	{
		PrefabBuilder.Destroy( prefab );
		prefab = null;
		base.Shutdown();
	}
}
