namespace RealVirtuality;

/// <summary>
/// A class in a binarized addon configuration. Child class bodies live at absolute offsets.
/// </summary>
internal sealed class RvConfig
{
	public Dictionary<string, RvConfig> Classes { get; } = new( StringComparer.OrdinalIgnoreCase );
	readonly Dictionary<string, object> fields = new( StringComparer.OrdinalIgnoreCase );
	public IEnumerable<string> FieldNames => fields.Keys;
	public string Parent { get; private set; }
	public object Field( string key ) => fields.GetValueOrDefault( key );
	public string Text( string key ) => fields.GetValueOrDefault( key ) as string;
	public object[] OptionalArray( string key ) => fields.GetValueOrDefault( key ) as object[];
	public object[] ArrayValue( string key ) => OptionalArray( key ) ?? [];
	public float Number( string key, float fallback ) => ToNumber( fields.GetValueOrDefault( key ), fallback );

	/// <summary>
	/// An array element as a number. Configs store whole numbers as integers,
	/// and arithmetic the binarizer left unevaluated as text.
	/// </summary>
	public static float ToNumber( object value, float fallback = 0 ) => value switch
	{
		float f => f,
		int i => i,
		long l => l,
		string s => RvArithmetic.Evaluate( s, fallback ),
		_ => fallback
	};

	// Addon patches and inherited vehicle definitions override individual fields.
	public void Overlay( RvConfig other )
	{
		foreach ( var (key, value) in other.fields )
			fields[key] = value;
		foreach ( var (name, child) in other.Classes )
		{
			if ( !Classes.TryGetValue( name, out var target ) )
				Classes[name] = target = new();
			target.Overlay( child );
		}
		if ( !string.IsNullOrEmpty( other.Parent ) )
			Parent = other.Parent;
	}

	public RvConfig DrivingFields()
	{
		var result = new RvConfig();
		foreach ( var key in new[] { "selectionHRotorStill", "selectionHRotorMove", "selectionVRotorStill", "selectionVRotorMove", "isUav", "startDuration", "maxMainRotorDive", "altFullForce", "altNoForce", "extCameraPosition", "envelope", "liftForceCoef", "cyclicAsideForceCoef", "cyclicForwardForceCoef", "backRotorForceCoef", "bodyFrictionCoef", "mainRotorSpeed", "backRotorSpeed", "simulation", "maxSpeed", "enginePower", "torqueCurve", "peakTorque", "redRpm", "maxOmega", "idleRpm", "frontRearSplit", "differentialType", "wheelCircumference", "maxSteeringAngle", "gearBox", "damperSize", "soundEngineOnExt", "soundEngineOffExt", "soundEngine" } )
			if ( fields.TryGetValue( key, out var value ) )
				result.fields[key] = value;
		foreach ( var key in new[] { "SimulationModule", "complexGearbox", "Wheels", "ViewPilot" } )
			if ( Classes.TryGetValue( key, out var child ) )
				result.Classes[key] = child;
		if ( Classes.TryGetValue( "Sounds", out var sounds ) )
		{
			var motor = new RvConfig();
			foreach ( var name in new[] { "EngineExt", "RotorExt", "Engine", "EngineLowOut", "EngineHighOut", "IdleOut" } )
				if ( sounds.Classes.TryGetValue( name, out var sample ) )
					motor.Classes[name] = sample;
			if ( motor.Classes.Count > 0 )
				result.Classes["Sounds"] = motor;
		}
		return result;
	}

	public static RvConfig Read( byte[] bytes )
	{
		using var r = new BinaryReader( new MemoryStream( bytes, false ) );
		if ( r.ReadUInt32() != 0x50617200 )
			throw new InvalidDataException( "Expected raP configuration." );
		object Value( byte type, int depth ) => type switch
		{
			0 or 4 => r.CString(),
			1 => r.ReadSingle(),
			2 => r.ReadInt32(),
			3 when depth < 32 => List( depth + 1 ),
			6 => r.ReadInt64(),
			_ => throw new InvalidDataException( "Unknown raP value." )
		};
		object[] List( int depth )
		{
			// Every element takes at least a type byte and one more.
			int n = r.Read7BitEncodedInt();
			if ( n < 0 || n > (bytes.Length - r.BaseStream.Position) / 2 )
				throw new InvalidDataException( "Invalid raP array size." );
			var result = new object[n];
			for ( int i = 0; i < n; i++ )
				result[i] = Value( r.ReadByte(), depth );
			return result;
		}
		// Each class entry takes at least six bytes of its parent, so a valid file never revisits more bodies than this.
		// Siblings sharing an offset would otherwise multiply with depth.
		int budget = bytes.Length / 6 + 1;
		RvConfig Class( uint pos, int depth )
		{
			if ( depth > 32 || pos >= bytes.Length || --budget < 0 )
				throw new InvalidDataException( "Invalid raP class offset." );
			r.BaseStream.Position = pos;
			var node = new RvConfig { Parent = r.CString() };
			int count = r.Read7BitEncodedInt();
			if ( count < 0 || count > bytes.Length - r.BaseStream.Position )
				throw new InvalidDataException( "Invalid raP entry count." );
			for ( int i = 0; i < count; i++ )
			{
				switch ( r.ReadByte() )
				{
					case 0:
						string name = r.CString();
						uint offset = r.ReadUInt32();
						long next = r.BaseStream.Position;
						node.Classes[name] = Class( offset, depth + 1 );
						r.BaseStream.Position = next;
						break;
					case 1:
						byte type = r.ReadByte();
						node.fields[r.CString()] = Value( type, 0 );
						break;
					case 5:
						r.Skip( 4 );
						goto case 2;
					case 2:
						node.fields[r.CString()] = List( 0 );
						break;
					case 3:
					case 4:
						r.CString();
						break;
					default:
						throw new InvalidDataException( "Unknown raP entry." );
				}
			}
			return node;
		}
		return Class( 16, 0 );
	}
}
