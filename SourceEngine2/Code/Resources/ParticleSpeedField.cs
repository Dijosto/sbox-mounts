using Sandbox;
using System;

namespace SourceEngine2;

[Hide]
public sealed class ParticleSpeedField : ParticleController
{
	[Property] public Vector4? Range { get; set; }
	[Property] public Vector4? SecondaryOpacity { get; set; }
	[Property] public Vector4? SpinRange { get; set; }
	[Property] public ParticleFloat InitialSpin { get; set; }
	[Property] public float Blend { get; set; } = 1;
	[Property] public Curve? Opacity { get; set; }
	[Property] public Vector2 OpacityLimits { get; set; }
	[Property] public float OpacityBlend { get; set; } = 1;

	float step;
	const string StateKey = "SourceEngine2.SpeedField";

	internal static float Value( Particle p ) => p.Get<Speed>( StateKey )?.Scratch ?? 0;

	internal static float Alpha2( Particle p ) => p.Get<Speed>( StateKey )?.Alpha2 ?? 1;

	protected override void OnEnabled()
	{
		base.OnEnabled();
		// Install simulation listeners before the engine registers the particle's render listeners.
		if ( ParticleEffect is not null ) ParticleEffect.OnParticleCreated += Initialize;
	}

	protected override void OnDisabled()
	{
		if ( ParticleEffect is not null ) ParticleEffect.OnParticleCreated -= Initialize;
		base.OnDisabled();
	}

	protected override void OnBeforeStep( float delta ) => step = delta;

	void Initialize( Particle p )
	{
		if ( Opacity.HasValue ) p.Alpha = ParticleEffect.Alpha.Evaluate( p, 8525 );
		var state = new Speed( this, p.Position, SecondaryOpacity.HasValue ? p.Velocity.Length : 0, SpinRange.HasValue ? InitialSpin.Evaluate( p, 6285 ) : 0 );
		if ( Range.HasValue || SecondaryOpacity.HasValue ) p.Set( StateKey, state );
		p.AddListener( state, this );
	}

	sealed class Speed( ParticleSpeedField source, Vector3 previousPosition, float previousSpeed, float initialSpin ) : Particle.BaseListener
	{
		float multiplier = 1;
		public float Alpha2 { get; private set; } = 1;
		public float Scratch { get; private set; }

		public override void OnEnabled( Particle p ) { }
		public override void OnDisabled( Particle p ) { }

		public override void OnUpdate( Particle p, float delta )
		{
			if ( source.step <= 0 ) return;
			float speed = p.Position.Distance( previousPosition ) / source.step;
			previousPosition = p.Position;
			if ( source.SecondaryOpacity is { } opacity )
			{
				// The opacity operator precedes movement and sees the last completed displacement.
				Alpha2 = Remap( previousSpeed, opacity );
				previousSpeed = speed;
			}
			if ( source.SpinRange is { } spinRange )
			{
				// SpinUpdate precedes RemapSpeed, so the measured speed affects the next step.
				float rotation = initialSpin * multiplier * source.step * p.TimeScale;
				p.StartAngles.roll += rotation;
				p.Angles.roll += rotation;
				multiplier = Remap( speed, spinRange );
			}
			if ( source.Range is not { } range ) return;
			Scratch = float.Lerp( Scratch, Remap( speed, range ), Math.Clamp( source.Blend, 0, 1 ) );
			if ( source.Opacity is { } curve )
			{
				float target = Math.Clamp( curve.Evaluate( Scratch ), source.OpacityLimits.x, source.OpacityLimits.y );
				p.Alpha = Math.Clamp( float.Lerp( p.Alpha, target, Math.Clamp( source.OpacityBlend, 0, 1 ) ), 0, 1 );
			}
		}

		static float Remap( float speed, Vector4 range )
		{
			float fraction = range.x == range.y ? (speed >= range.x ? 1 : 0) : Math.Clamp( (speed - range.x) / (range.y - range.x), 0, 1 );
			return float.Lerp( range.z, range.w, fraction );
		}
	}
}
