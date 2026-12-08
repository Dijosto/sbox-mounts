using Sandbox;
using System.Collections.Generic;
using System.Linq;

namespace SourceEngine2;

[Hide]
public sealed class ParticleControlPointVelocity : Component
{
	[RequireComponent] public ParticleEffect Effect { get; set; }
	[Property] public int ControlPoint { get; set; } = -1;
	[Property] public float Scale { get; set; } = 1;

	[Property] public int InheritControlPoint { get; set; } = -1;
	[Property] public float InheritScale { get; set; } = 1;

	internal static bool Read( Dictionary<string, object> op, string key, out int point, out float scale )
	{
		scale = 1;
		return int.TryParse( (op.GetValueOrDefault( key ) ?? 0).ToString(), out point ) && point >= 0
			&& op.Keys.All( k => k == key || k is "_class" or "m_flVelocityScale" )
			&& ParticleLiteral.Scalar( op.GetValueOrDefault( "m_flVelocityScale" ) ?? 1, out scale ) && float.IsFinite( scale );
	}

	ParticleControlPoints inputs;
	Vector3 previous, inherited;

	protected override void OnEnabled()
	{
		inputs = Components.GetInAncestorsOrSelf<ParticleControlPoints>();
		if ( InheritControlPoint >= 0 )
		{
			previous = ParticleControlPoints.Value( inputs, InheritControlPoint, WorldPosition );
			inherited = Vector3.Zero;
			Effect.OnPreStep += SampleMotion;
		}
		Effect.OnParticleCreated += Initialize;
	}

	protected override void OnDisabled()
	{
		Effect.OnPreStep -= SampleMotion;
		Effect.OnParticleCreated -= Initialize;
	}

	void SampleMotion( float delta )
	{
		var current = ParticleControlPoints.Value( inputs, InheritControlPoint, WorldPosition );
		inherited = delta > 0 ? (current - previous) * (InheritScale / delta) : Vector3.Zero;
		previous = current;
	}

	void Initialize( Particle particle )
	{
		particle.Velocity += inherited;
		if ( ControlPoint >= 0 ) particle.Velocity += ParticleControlPoints.Value( inputs, ControlPoint, WorldPosition ) * Scale;
	}
}
