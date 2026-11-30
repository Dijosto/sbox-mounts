namespace RealVirtuality;

/// <summary>
/// Adapts the authored crankshaft torque curve to FourWheelVehicle's constant-torque engine input.
/// </summary>
public sealed class RvEngineTorque : Component
{
	[Property] public Component Vehicle { get; set; }
	[Property] public Vector2[] Samples { get; set; }
	[Property] public float LaunchRpm { get; set; }
	[Property] public float Redline { get; set; }

	PropertyDescription rpmProperty, powerProperty;
	object engine;

	protected override void OnStart()
	{
		if ( !Vehicle.IsValid() )
			return;
		var type = TypeLibrary.GetType( Vehicle.GetType() );
		rpmProperty = type.GetProperty( "SoundRpm" );
		engine = type.GetProperty( "Engine" )?.GetValue( Vehicle );
		if ( engine is not null )
			powerProperty = TypeLibrary.GetType( engine.GetType() )?.GetProperty( "Horsepower" );
	}

	protected override void OnFixedUpdate()
	{
		if ( !Vehicle.IsValid() || powerProperty is null || Samples is not { Length: > 1 } || rpmProperty?.GetValue( Vehicle ) is not float rpm )
			return;

		rpm = MathF.Max( LaunchRpm, rpm );
		float torque = Samples[^1].y;
		for ( int i = 1; i < Samples.Length; i++ )
		{
			var a = Samples[i - 1];
			var b = Samples[i];
			if ( rpm > b.x || b.x <= a.x )
				continue;
			torque = MathX.Lerp( a.y, b.y, Math.Clamp( (rpm - a.x) / (b.x - a.x), 0, 1 ) );
			break;
		}

		// Sandbox divides rated watts by the angular speed at redline to obtain crankshaft torque.
		powerProperty.SetValue( engine, MathF.Max( torque, 0 ) * Redline * MathF.Tau / (60 * 745f) );
	}
}
