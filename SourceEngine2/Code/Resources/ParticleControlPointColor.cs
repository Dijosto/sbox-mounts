using Sandbox;
using System;
using System.Collections.Generic;

namespace SourceEngine2;

[Hide]
public sealed class ParticleControlPointColor : Component
{
	[RequireComponent] public ParticleEffect Effect { get; set; }
	[Property] public Gradient Colors { get; set; }
	[Property] public Vector2 InputRange { get; set; }
	[Property] public int ControlPoint { get; set; }
	[Property] public int Axis { get; set; }
	ParticleControlPoints inputs;

	internal static Action<GameObject> Read( Dictionary<string, object> value )
	{
		if ( value.GetValueOrDefault( "m_nType" ) is not "PVEC_TYPE_FLOAT_INTERP_GRADIENT"
			|| value.GetValueOrDefault( "m_FloatInterp" ) is not Dictionary<string, object> scalar
			|| scalar.GetValueOrDefault( "m_nType" ) is not "PF_TYPE_CONTROL_POINT_COMPONENT"
			|| scalar.GetValueOrDefault( "m_nMapType" ) is not (null or "PF_MAP_TYPE_DIRECT")
			|| !ParticleLiteral.Scalar( value.GetValueOrDefault( "m_flInterpInput0" ) ?? 0, out var low )
			|| !ParticleLiteral.Scalar( value.GetValueOrDefault( "m_flInterpInput1" ) ?? 1, out var high ) || !(high > low)
			|| value.GetValueOrDefault( "m_Gradient" ) is not Dictionary<string, object> gradient
			|| gradient.GetValueOrDefault( "m_Stops" ) is not object[] { Length: > 0 } stops ) return null;

		int cp = Convert.ToInt32( scalar.GetValueOrDefault( "m_nControlPoint" ) ?? 0 );
		int axis = Convert.ToInt32( scalar.GetValueOrDefault( "m_nVectorComponent" ) ?? 0 );
		if ( cp < 0 || axis is < 0 or > 2 ) return null;
		var frames = new Gradient.ColorFrame[stops.Length];
		for ( int i = 0; i < frames.Length; i++ )
		{
			if ( stops[i] is not Dictionary<string, object> stop
				|| !ParticleLiteral.Scalar( stop.GetValueOrDefault( "m_flPosition" ) ?? 0, out var time )
				|| !float.IsFinite( time ) || time < 0 || time > 1 || (i > 0 && time <= frames[i - 1].Time)
				|| stop.GetValueOrDefault( "m_Color" ) is not Array color || !ParticleLiteral.Color24( color, out var rgb ) ) return null;
			frames[i] = new( time, rgb );
		}
		var colors = new Gradient( frames );
		return go =>
		{
			var source = go.AddComponent<ParticleControlPointColor>();
			source.ControlPoint = cp;
			source.Axis = axis;
			source.InputRange = new( low, high );
			source.Colors = colors;
		};
	}

	protected override void OnEnabled()
	{
		inputs = Components.GetInAncestorsOrSelf<ParticleControlPoints>();
		Effect.OnParticleCreated += Initialize;
	}

	protected override void OnDisabled() => Effect.OnParticleCreated -= Initialize;

	void Initialize( Particle particle )
	{
		var point = inputs?.Find( ControlPoint )?.Value ?? (ControlPoint == 0 ? WorldPosition : Vector3.Zero);
		float t = (point[Axis] - InputRange.x) / (InputRange.y - InputRange.x);
		particle.Color = Colors.Evaluate( t ) * Effect.Tint * new Color( Effect.Brightness.Evaluate( particle, 4626 ), 1 );
	}
}
