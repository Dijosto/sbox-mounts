using Sandbox;
using System;

namespace SourceEngine2;

[Hide]
public sealed class ParticleControlPointRoll : Component
{
	[RequireComponent] public ParticleEffect Effect { get; set; }
	[Property] public int ControlPoint { get; set; }
	[Property] public int Axis { get; set; }
	[Property] public float Offset { get; set; }
	[Property] public ParticleFloat? Remap { get; set; }

	ParticleControlPoints inputs;

	protected override void OnEnabled()
	{
		inputs = Components.GetInAncestorsOrSelf<ParticleControlPoints>();
		Effect.OnParticleCreated += Initialize;
	}

	protected override void OnDisabled() => Effect.OnParticleCreated -= Initialize;

	void Initialize( Particle particle )
	{
		var axes = ParticleControlPoints.Axes( inputs, ControlPoint, WorldRotation );
		float angle = Axis switch
		{
			1 => MathF.Atan2( axes.Right.z, axes.Right.x ),
			2 => MathF.Atan2( axes.Up.z, axes.Up.y ),
			_ => MathF.Atan2( axes.Forward.y, axes.Forward.x )
		};
		angle += MathF.PI + Offset.DegreeToRadian();
		if ( Remap is { } remap ) angle = remap.Evaluate( angle, 0 );
		particle.Angles.roll = particle.StartAngles.roll = angle.RadianToDegree();
	}
}
