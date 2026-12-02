namespace Cyberpunk2077;

/// <summary>
/// Makes a car drivable the way the sandbox's buggy is: a copy of the buggy prefab, with its handling, sounds, lights,
/// camera and seat, fitted to the car's model and layout.
/// </summary>
/// <remarks>
/// The buggy's components are the sandbox game's, which a mount can't reference: they're found and set by name. The
/// driver's hands and feet hold on to the steering wheel's and pedals' bones: their targets keep the buggy's
/// rotations in the body's space and move to where the car's steering wheel and pedals are.
/// </remarks>
internal static class VehicleFitter
{
	public const string BuggyPrefab = "vehicles/buggy/buggy.prefab";

	/// <summary>
	/// What a car weighs, in kg, without its wheels.
	/// </summary>
	const float Mass = 1400;

	/// <summary>
	/// How far each wheel hangs below where it sits on the model, inches: about how far the buggy's springs settle under
	/// a car's weight, so it rests where the model has it.
	/// </summary>
	const float SpringLength = 5.5f;

	/// <summary>
	/// How far the steering wheel turns at full lock, degrees: further than the buggy's, as cars' do.
	/// </summary>
	const float SteeringWheelAngle = 160;

	/// <summary>
	/// From the seat bone, where the chair puts the driver and where they see from. The sitting player's hips end up
	/// about 20 inches above and 12 behind where the chair puts them, which brings them to just above and behind the
	/// seat bone, on the cushion.
	/// </summary>
	static readonly Vector3 SitOffset = new( 9, 0, -16 );
	static readonly Vector3 EyeOffset = new( -3, 0, 31 );

	/// <summary>
	/// How far outside the car's box the driver gets out.
	/// </summary>
	const float ExitClearance = 24;

	/// <summary>
	/// The car, in the active scene. Null if the buggy isn't available to copy.
	/// </summary>
	public static GameObject Create( string title, Model model, VehicleLayout layout )
	{
		var prefab = ResourceLibrary.Get<PrefabFile>( BuggyPrefab );
		if ( prefab is null ) return null;

		var root = GameObject.Clone( prefab );
		root.BreakFromPrefab();
		root.Name = title;
		root.WorldTransform = Transform.Zero;

		// The prefab's scene is disabled while it's built, and so are the copy's components
		if ( root.GetComponent<SkinnedModelRenderer>( true ) is not { } renderer ) return null;

		var buggy = renderer.Model;
		renderer.Model = model;

		if ( root.GetComponent<Prop>( true ) is { } prop ) prop.Model = model;
		if ( root.GetComponent<ModelCollider>( true ) is { } collider ) collider.Model = model;

		FitHandling( Find( root, "FourWheelVehicle" ), layout );
		FitSeat( root, layout );
		FitControls( root, buggy, layout );
		FitLights( root, layout );

		if ( Find( root, "VehicleCamera" ) is { } camera && buggy is not null && buggy.Bounds.Size.x > 0 )
		{
			// Back far enough to see a bigger car the way the buggy's camera sees it
			var scale = Math.Clamp( layout.Bounds.Size.x / buggy.Bounds.Size.x, 1, 1.6f );
			Scale( camera, "Distance", scale );
			Scale( camera, "Height", scale );
		}

		return root;
	}

	static Component Find( GameObject root, string type ) => root.Components.GetAll( FindMode.EverythingInSelf ).FirstOrDefault( c => c.GetType().Name == type );

	static void Set( object target, string property, object value )
	{
		if ( target is null || !TypeLibrary.SetProperty( target, property, value ) )
			Log.Warning( $"Couldn't set {target?.GetType().Name}.{property} on a vehicle" );
	}

	static void Scale( object target, string property, float scale )
	{
		if ( TypeLibrary.GetPropertyValue( target, property ) is float value ) Set( target, property, value * scale );
	}

	static void FitHandling( Component vehicle, VehicleLayout layout )
	{
		if ( vehicle is null ) return;

		void Axle( string axle, float radius, float width )
		{
			var parameters = TypeLibrary.GetPropertyValue( vehicle, axle );
			Set( parameters, "WheelRadius", radius );
			Set( parameters, "TyreWidth", width );
			Set( parameters, "SpringAdditionalLength", SpringLength );
		}

		Axle( "FrontAxle", layout.FrontRadius, layout.FrontWidth );
		Axle( "RearAxle", layout.RearRadius, layout.RearWidth );

		var body = TypeLibrary.GetPropertyValue( vehicle, "Body" );
		Set( body, "MassOverride", Mass );
		Set( body, "MassCenterOverride", new Vector3( layout.Bounds.Center.x, 0, (layout.FrontRadius + layout.RearRadius) / 2 + 6 ) );

		Set( vehicle, "SteeringWheelAxis", layout.SteeringAxis );
		Set( vehicle, "SteeringWheelAngle", SteeringWheelAngle );
	}

	static void FitSeat( GameObject root, VehicleLayout layout )
	{
		if ( root.GetComponent<BaseChair>( true ) is not { } chair ) return;

		var sit = layout.Seat.Position + SitOffset;
		if ( chair.SeatPosition.IsValid() ) chair.SeatPosition.WorldPosition = sit;
		if ( chair.EyePosition.IsValid() ) chair.EyePosition.WorldPosition = layout.Seat.Position + EyeOffset;

		var box = layout.Bounds;
		foreach ( var exit in chair.ExitPoints.Where( e => e.IsValid() ) )
		{
			exit.WorldPosition = exit.Name switch
			{
				"left" => new Vector3( layout.Seat.Position.x, box.Maxs.y + ExitClearance, box.Mins.z + 8 ),
				"right" => new Vector3( layout.Seat.Position.x, box.Mins.y - ExitClearance, box.Mins.z + 8 ),
				_ => new Vector3( box.Mins.x - ExitClearance, layout.Seat.Position.y, box.Mins.z + 8 ),
			};
		}
	}

	/// <summary>
	/// The hands to the steering wheel's grips, the feet to the pedals, keeping their offsets from the buggy's.
	/// </summary>
	static void FitControls( GameObject root, Model buggy, VehicleLayout layout )
	{
		Transform BuggyRest( string bone ) => buggy is not null && buggy.Bones.HasBone( bone ) ? buggy.Bones.GetBone( bone ).LocalTransform : Transform.Zero;

		void Hold( string target, string bone, Transform rest, Func<Transform, Vector3> where )
		{
			var held = root.GetAllObjects( true ).FirstOrDefault( o => o.Name == target );
			if ( held is null ) return;

			// The target as it sits on the buggy, in the body's space; the same turn, at the car's place for it
			var onBuggy = BuggyRest( bone ).ToWorld( held.LocalTransform );
			held.LocalTransform = rest.ToLocal( new Transform( where( onBuggy ), onBuggy.Rotation ) );
		}

		var wheel = layout.SteeringWheel;
		Hold( "Hand L Position", "steering_wheel", wheel, _ => layout.LeftHand );
		Hold( "Hand R Position", "steering_wheel", wheel, _ => layout.RightHand );

		// Feet sit on their pedals as they do on the buggy's
		Hold( "Foot Gas", "pedal_gas", layout.GasPedal, t => layout.GasPedal.Position + (t.Position - BuggyRest( "pedal_gas" ).Position) );
		Hold( "Foot Brake", "pedal_brake", layout.BrakePedal, t => layout.BrakePedal.Position + (t.Position - BuggyRest( "pedal_brake" ).Position) );
		Hold( "Foot Clutch", "pedal_clutch", layout.ClutchPedal, t => layout.ClutchPedal.Position + (t.Position - BuggyRest( "pedal_clutch" ).Position) );

		if ( root.GetAllObjects( true ).FirstOrDefault( o => o.Name == "Hand Horn Position" ) is { } horn )
			horn.WorldPosition = wheel.Position;
	}

	static void FitLights( GameObject root, VehicleLayout layout )
	{
		void Place( string name, Transform at )
		{
			if ( root.GetAllObjects( true ).FirstOrDefault( o => o.Name == name ) is { } light ) light.WorldTransform = at;
		}

		Place( "headlight_l", layout.LeftHeadlight );
		Place( "headlight_r", layout.RightHeadlight );
		Place( "lightbar_l", layout.LeftHeadlight );
		Place( "lightbar_r", layout.RightHeadlight );
		Place( "exhaust", layout.Exhaust );
	}
}
