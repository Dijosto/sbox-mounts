namespace RealVirtuality;

/// <summary>
/// Sound event paths registered from DayZ's sounds_vehicles.pbo for a drivable vehicle.
/// </summary>
internal sealed record VehicleSoundSet(
	string Start,
	string Stop,
	string Idle,
	string Rpm1,
	string Rpm2,
	string Rpm3,
	string Rpm4,
	string Rpm5,
	string OffloadLow,
	string OffloadHigh,
	string Horn,
	string CrashLight,
	string CrashMedium,
	string CrashHeavy,
	string Suspension,
	string Skid,
	string LightOn,
	string LightOff );

/// <summary>
/// Resolved tuning and asset metadata for a drivable four-wheel DayZ vehicle,
/// parsed from CfgVehicles SimulationModule and ready for Sandbox's FourWheelVehicle.
/// </summary>
internal sealed class DrivableVehicle
{
	public RvConfig FlightConfig { get; set; }
	public string EngineSound { get; set; }
	public string RotorSound { get; set; }
	public string EngineStartSound { get; set; }
	public string EngineStopSound { get; set; }
	public string ClassName { get; init; }
	public string Title { get; init; }
	public string ModelPath { get; init; }
	public IReadOnlyDictionary<string, string> TextureOverrides { get; init; }

	public float Horsepower { get; init; }
	public float MaxRpm { get; init; }
	public float LaunchRpm { get; init; }
	public Vector2[] TorqueCurve { get; init; }
	public float MaxSpeedMph { get; init; }
	public float ReverseRatio { get; init; }
	public float MaxSteeringDegrees { get; init; }
	public float AxleRatio { get; init; }
	public float[] GearRatios { get; init; }
	public float ShiftUpRpm { get; init; }
	public float ShiftDownRpm { get; init; }
	public float FrontTorqueFactor { get; init; }
	public float FrontBrakeFactor { get; init; }
	public Axle Front { get; init; }
	public Axle Rear { get; init; }
	public float WheelCircumference { get; init; }

	// Travel in metres, stiffness in N/m and damping in N s/m, per wheel.
	internal sealed record Axle( float TravelUp, float TravelDown, float Stiffness, float Compression, float Damping, float WheelMass, float BrakeTorque, float HandbrakeTorque );

	public float CameraDistance { get; init; } = 230f;
	public float CameraHeight { get; init; } = 105f;
	public VehicleSoundSet Sounds { get; set; }

	/// <summary>
	/// Friendly fallback names for DayZ vehicle base classes when displayName is a localization token ($STR_...).
	/// </summary>
	static readonly Dictionary<string, string> FriendlyNames = new( StringComparer.OrdinalIgnoreCase )
	{
		["CivilianSedan"] = "Olga 24",
		["OffroadHatchback"] = "ADA 4x4",
		["Hatchback_02"] = "Gunter 2",
		["Sedan_02"] = "Sarka 120",
		["Offroad_02"] = "M1025 Humvee",
		["Van_01"] = "Van",
		["TransitBus"] = "Ikarus Transit Bus",
		["Truck_01_Covered"] = "M3S Covered Truck",
		["Truck_01_Chassis"] = "M3S Truck Chassis",
		["Truck_01_Cargo"] = "M3S Cargo Truck",
		["Truck_02"] = "Truck 02"
	};

	public static string ResolveTitle( string className, string displayName )
	{
		if ( !string.IsNullOrWhiteSpace( displayName ) && !displayName.StartsWith( "$STR_", StringComparison.OrdinalIgnoreCase ) )
			return displayName.Trim();

		if ( FriendlyNames.TryGetValue( className, out var friendly ) )
			return friendly;

		return className.Replace( '_', ' ' );
	}

	public static DrivableVehicle FromConfig(
		string className,
		string displayName,
		string modelPath,
		RvConfig config,
		IReadOnlyDictionary<string, string> textureOverrides = null )
	{
		var sim = config.Classes.GetValueOrDefault( "SimulationModule" );
		var engine = sim?.Classes.GetValueOrDefault( "Engine" );
		var gearbox = sim?.Classes.GetValueOrDefault( "Gearbox" );
		var transmission = config.Classes.GetValueOrDefault( "complexGearbox" );
		var axles = sim?.Classes.GetValueOrDefault( "Axles" );
		var front = axles?.Classes.GetValueOrDefault( "Front" );
		var rear = axles?.Classes.GetValueOrDefault( "Rear" );
		var wheels = config.Classes.GetValueOrDefault( "Wheels" );
		var frontAxle = ReadAxle( front, WheelConfig( wheels, "wheel_1_1" ), config.Number( "damperSize", 0.11f ) );
		var rearAxle = ReadAxle( rear, WheelConfig( wheels, "wheel_1_2" ), config.Number( "damperSize", 0.11f ) );
		float brakes = frontAxle.BrakeTorque + rearAxle.BrakeTorque;

		var gears = gearbox?.ArrayValue( "ratios" ).Select( v => RvConfig.ToNumber( v ) ).Where( v => v > 0 ).ToArray();
		var namedGears = NamedRatios( transmission, "GearboxRatios" );
		// Arma 2 stores overall reverse, neutral and forward ratios in one numeric array.
		bool legacyGearbox = transmission is null && gearbox is null && config.OptionalArray( "gearBox" ) is { Length: > 0 };
		if ( legacyGearbox )
			namedGears = config.ArrayValue( "gearBox" ).Select( value => RvConfig.ToNumber( value ) ).ToArray();
		if ( gears is not { Length: > 0 } )
			gears = namedGears.Where( r => r > 0 ).ToArray();
		if ( gears.Length == 0 )
			gears = [3.2f, 2.4f, 1.5f, 1f, 0.84f];

		string drive = sim?.Text( "drive" )?.ToLowerInvariant() ?? config.Text( "differentialType" )?.ToLowerInvariant();
		float frontShare = drive switch
		{
			"drive_rwd" or "rear_open" or "rear_limited" => 0,
			"drive_fwd" or "front_open" or "front_limited" => 1,
			_ => Math.Clamp( config.Number( "frontRearSplit", 0.5f ), 0, 1 )
		};
		var differential = (frontShare == 1 ? front : rear)?.Classes.GetValueOrDefault( "Differential" );
		float finalDrive = differential?.Number( "ratio", 1 ) * (sim?.Classes.GetValueOrDefault( "CentralDifferential" )?.Number( "ratio", 1 ) ?? 1)
			?? NamedRatios( transmission, "TransmissionRatios" ).FirstOrDefault( r => r > 0, legacyGearbox ? 1f : 4.56f );

		var curve = new List<Vector2>();
		var samples = engine?.ArrayValue( "torqueCurve" ) ?? [];
		for ( int i = 1; i < samples.Length; i += 2 )
			curve.Add( new( RvConfig.ToNumber( samples[i-1] ), RvConfig.ToNumber( samples[i] ) ) );
		float omega = config.Number( "maxOmega", 0 );
		float peakTorque = config.Number( "peakTorque", 0 );
		if ( omega > 0 && peakTorque > 0 )
		{
			foreach ( var pair in config.ArrayValue( "torqueCurve" ).OfType<object[]>().Where( p => p.Length >= 2 ) )
				curve.Add( new( RvConfig.ToNumber( pair[0] ) * omega * 60 / MathF.Tau, RvConfig.ToNumber( pair[1] ) * peakTorque ) );
		}
		float rpm = engine?.Number( "rpmRedline", 4200 ) ?? config.Number( "redRpm", omega > 0 ? omega * 60 / MathF.Tau : 4200 );
		float circumference = config.Number( "wheelCircumference", 0 );
		float speedKmh = config.Number( "maxSpeed", 0 );
		if ( legacyGearbox && circumference > 0 && speedKmh > 0 && config.Field( "redRpm" ) is null )
			rpm = speedKmh * 1000 / 60 / circumference * gears[^1];

		float power = config.Number( "enginePower", 0 ) * 1000 / 745.7f;
		if ( power <= 0 && curve.Count > 0 )
			power = curve.Max( p => p.x * p.y ) * MathF.Tau / (60 * 745.7f);

		bool truck = modelPath.Contains( "truck", StringComparison.OrdinalIgnoreCase ) || modelPath.Contains( "bus", StringComparison.OrdinalIgnoreCase );
		return new DrivableVehicle
		{
			ClassName = className, Title = ResolveTitle( className, displayName ), ModelPath = modelPath, TextureOverrides = textureOverrides,
			Front = frontAxle, Rear = rearAxle, FrontTorqueFactor = frontShare, FrontBrakeFactor = brakes > 0 ? frontAxle.BrakeTorque / brakes : 0.5f,
			Horsepower = power, MaxRpm = rpm, TorqueCurve = curve.OrderBy( p => p.x ).ToArray(),
			LaunchRpm = engine?.Number( "rpmClutch", 1200 ) ?? config.Number( "idleRpm", 900 ),
			MaxSteeringDegrees = sim?.Classes.GetValueOrDefault( "Steering" )?.Number( "maxSteeringAngle", 35 ) ?? config.Number( "maxSteeringAngle", 35 ),
			AxleRatio = finalDrive, GearRatios = gears,
			ReverseRatio = gearbox?.Number( "reverse", 0 ) ?? -namedGears.FirstOrDefault( r => r < 0 ),
			ShiftUpRpm = rpm * (transmission?.Number( "gearUpMaxCoef", 0.95f ) ?? 0.95f),
			ShiftDownRpm = rpm * (transmission?.Number( "gearDownMinCoef", 0.35f ) ?? 0.35f),
			MaxSpeedMph = speedKmh / 1.609344f, WheelCircumference = circumference,
			CameraDistance = truck ? 340 : 230, CameraHeight = truck ? 145 : 115
		};
	}

	static float[] NamedRatios( RvConfig config, string field ) =>
		(config?.ArrayValue( field ) ?? []).Where( (_, i) => i % 2 == 1 ).Select( value => RvConfig.ToNumber( value ) ).ToArray();

	static RvConfig WheelConfig( RvConfig wheels, string marker )
	{
		if ( wheels is null )
			return null;
		foreach ( var wheel in wheels.Classes.Values )
		{
			if ( !(wheel.Text( "boneName" ) ?? wheel.Text( "center" ) ?? "").StartsWith( marker, StringComparison.OrdinalIgnoreCase ) )
				continue;
			var chain = new Stack<RvConfig>();
			for ( var entry = wheel; entry is not null && !chain.Contains( entry ); entry = wheels.Classes.GetValueOrDefault( entry.Parent ?? "" ) )
				chain.Push( entry );
			var result = new RvConfig();
			foreach ( var entry in chain )
				result.Overlay( entry );
			return result;
		}
		return null;
	}

	static Axle ReadAxle( RvConfig axle, RvConfig wheel, float defaultTravel )
	{
		var spring = axle?.Classes.GetValueOrDefault( "Suspension" );
		return new(
			spring?.Number( "travelMaxUp", 0.11f ) ?? wheel?.Number( "maxCompression", defaultTravel ) ?? defaultTravel,
			spring?.Number( "travelMaxDown", 0.14f ) ?? wheel?.Number( "maxDroop", defaultTravel ) ?? defaultTravel,
			spring?.Number( "stiffness", 0 ) ?? wheel?.Number( "springStrength", 0 ) ?? 0,
			spring?.Number( "compression", 0 ) ?? wheel?.Number( "springDamperRate", 0 ) ?? 0,
			spring?.Number( "damping", 0 ) ?? wheel?.Number( "springDamperRate", 0 ) ?? 0,
			axle?.Number( "wheelHubMass", 0 ) ?? wheel?.Number( "mass", 0 ) ?? 0,
			axle?.Number( "maxBrakeTorque", 0 ) ?? wheel?.Number( "maxBrakeTorque", 0 ) ?? 0,
			axle?.Number( "maxHandbrakeTorque", -1 ) ?? wheel?.Number( "maxHandbrakeTorque", -1 ) ?? -1 );
	}
}
