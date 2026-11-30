using System.Globalization;

namespace RealVirtuality;

/// <summary>
/// A CfgCloudlets particle definition, in engine units.
/// </summary>
internal sealed record RvCloudlet( float Lifetime, float LifetimeVariation, float Interval, float[] Diameters, Color[] Colors, float[] AnimationSpeed,
	float CircleRadius, Vector3 CircleVelocity, Vector3 Velocity, Vector3 VelocityVariation, Vector3 PositionVariation, ParticleFloat InitialRoll, ParticleFloat Spin )
{
	internal float VerticalAcceleration { get; private init; }
	internal static float BuoyantAcceleration( float weight, float volume ) =>
		weight > 0 ? 9.81f * RvUtility.Inches * (1.275f * volume / weight - 1) : 0;
	internal Vector2 Diameter => new( Diameters[0], Diameters[^1] );
	internal Vector2 LifetimeRange => new( Math.Max( 0.01f, Lifetime - LifetimeVariation ), Lifetime + LifetimeVariation );
	internal ParticleVector3 InitialVelocity => new()
	{
		X = new ParticleFloat( Velocity.x - VelocityVariation.x, Velocity.x + VelocityVariation.x ),
		Y = new ParticleFloat( Velocity.y - VelocityVariation.y, Velocity.y + VelocityVariation.y ),
		Z = new ParticleFloat( Velocity.z - VelocityVariation.z, Velocity.z + VelocityVariation.z )
	};

	internal static RvCloudlet Read( RvConfig cloud, float intensity, float interval )
	{
		if ( cloud?.OptionalArray( "size" ) is not { Length: > 0 } size )
			return null;
		var colors = cloud.ArrayValue( "color" ).OfType<object[]>().Where( row => row.Length == 4 )
			.Select( row => new Color( Value( row[0] ), Value( row[1] ), Value( row[2] ), Value( row[3] ) ) ).ToArray();
		float lifetime = cloud.Text( "lifeTime" ) is { } expression ? Value( expression ) : cloud.Number( "lifeTime", 0 );
		float variation = cloud.Text( "lifeTimeVar" ) is { } spread ? Value( spread ) : cloud.Number( "lifeTimeVar", 0 );
		float spacing = cloud.Text( "interval" ) is { } formula ? Value( formula ) : cloud.Number( "interval", 0 );
		var diameter = Array.ConvertAll( size, v => Value( v ) * RvUtility.Inches );
		if ( diameter.Length == 1 )
			diameter = [diameter[0], diameter[0]];
		if ( colors.Length == 1 )
			colors = [colors[0], colors[0]];
		var speed = cloud.ArrayValue( "animationSpeed" ).Select( Value ).ToArray();
		return lifetime > 0 && diameter.All( v => v > 0 ) && colors.Length > 1 ? new( lifetime, Math.Max( 0, variation ), Math.Max( 0, spacing ), diameter, colors, speed,
			cloud.Number( "circleRadius", 0 ) * RvUtility.Inches, Vector( "circleVelocity" ) * new Vector3( 1, -1, 1 ),
			Vector( "moveVelocity" ), Vector( "moveVelocityVar" ).Abs(), Vector( "positionVar" ).Abs(),
			Range( "angle", "angleVar", 180 / MathF.PI ), SpinCurve() )
		{
			VerticalAcceleration = BuoyantAcceleration( cloud.Number( "weight", 0 ), cloud.Number( "volume", 0 ) )
		} : null;

		ParticleFloat SpinCurve()
		{
			var initial = Range( "rotationVelocity", "rotationVelocityVar", 360 );
			float weight = cloud.Number( "weight", 0 );
			float rubbing = cloud.Number( "rubbing", 0 );
			if ( weight <= 0 || rubbing <= 0 )
				return initial;
			// Approximate angular drag over the nominal lifetime using the configured friction-to-mass ratio.
			Curve Decay( float velocity )
			{
				var frames = new Curve.Frame[17];
				for ( int i = 0; i < frames.Length; i++ )
				{
					float age = (float)i / (frames.Length - 1);
					frames[i] = new Curve.Frame( age, velocity * MathF.Exp( -age * lifetime * rubbing / weight ) );
				}
				return new Curve( frames );
			}
			return new ParticleFloat { Type = ParticleFloat.ValueType.CurveRange, CurveA = Decay( initial.ConstantA ), CurveB = Decay( initial.ConstantB ) };
		}

		ParticleFloat Range( string centerField, string spreadField, float units )
		{
			float center = cloud.Number( centerField, 0 );
			float spread = Math.Abs( cloud.Number( spreadField, 0 ) );
			return new ParticleFloat( (center - spread) * units, (center + spread) * units );
		}

		Vector3 Vector( string key )
		{
			if ( cloud.OptionalArray( key ) is not { Length: 3 } xyz )
				return Vector3.Zero;
			return RvUtility.EnginePoint( new System.Numerics.Vector3( Value( xyz[0] ), Value( xyz[1] ), Value( xyz[2] ) ) );
		}

		float Value( object field ) => Evaluate( field, intensity, interval );
	}

	internal static float Evaluate( object field, float intensity, float interval )
	{
		if ( field is float f )
			return f;
		if ( field is int i )
			return i;
		if ( field is not string text )
			return 0;
		// Retail cloudlets encode these fields as a sum of numeric and intensity products.
		float sum = 0;
		// Retail CloudMedDark omits the final plus in its increasing size curve.
		if ( text == "0.0125 * intensity 15" )
			text = "0.0125 * intensity + 15";
		foreach ( var term in text.Replace( " - ", " + -1 * " ).Split( '+' ) )
		{
			float product = 1;
			foreach ( var word in term.Split( '*', StringSplitOptions.TrimEntries ) )
			{
				if ( word.Equals( "intensity", StringComparison.OrdinalIgnoreCase ) || word.Equals( "fireIntensity", StringComparison.OrdinalIgnoreCase ) )
					product *= intensity;
				else if ( word.Equals( "interval", StringComparison.OrdinalIgnoreCase ) )
					product *= interval;
				else if ( float.TryParse( word, NumberStyles.Float, CultureInfo.InvariantCulture, out var number ) )
					product *= number;
				else
					return 0;
			}
			sum += product;
		}
		return sum;
	}
}
