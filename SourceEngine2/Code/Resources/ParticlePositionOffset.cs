using Sandbox;
using System.Collections.Generic;

namespace SourceEngine2;

[Hide]
public class ParticlePositionOffset : Component
{
	[RequireComponent] public ParticleEffect Effect { get; set; }
	[Property] public ParticleVector3 Offset { get; set; }
	[Property] public int ControlPoint { get; set; }
	[Property] public bool LocalSpace { get; set; }

	internal static bool TryRead( Dictionary<string, object> entry, out ParticleVector3 offset, out bool localSpace, out int controlPoint, bool normal = false )
	{
		Vector3 min = default, max = default;
		localSpace = false;
		controlPoint = 0;
		offset = default;
		foreach ( var (key, parameter) in entry )
		{
			if ( key == "_class" || normal && key == "m_bNormalize" && parameter is bool ) continue;
			if ( key == "m_nControlPointNumber" && int.TryParse( parameter?.ToString(), out controlPoint ) && controlPoint >= 0 ) continue;
			if ( key == "m_OffsetMin" && ParticleLiteral.Vector( parameter, out min ) ) continue;
			if ( key == "m_OffsetMax" && ParticleLiteral.Vector( parameter, out max ) ) continue;
			if ( key == "m_bLocalCoords" && parameter is bool local ) { localSpace = local; continue; }
			return false;
		}
		offset = new ParticleVector3 { X = new( min.x, max.x ), Y = new( min.y, max.y ), Z = new( min.z, max.z ) };
		return true;
	}

	ParticleControlPoints inputs;

	protected override void OnEnabled()
	{
		if ( LocalSpace ) inputs = Components.GetInAncestorsOrSelf<ParticleControlPoints>();
		Effect.OnParticleCreated += Initialize;
	}
	protected override void OnDisabled() => Effect.OnParticleCreated -= Initialize;

	protected virtual void Initialize( Particle particle )
	{
		Apply( particle, Offset, OffsetRotation );
	}

	protected Rotation OffsetRotation => LocalSpace ? ParticleControlPoints.Axes( inputs, ControlPoint, WorldRotation ) : Rotation.Identity;

	internal static void Apply( Particle particle, ParticleVector3 range, Rotation rotation )
	{
		var offset = rotation * range.Evaluate( particle, 2731 );
		particle.Position += offset;
		particle.StartPosition += offset;
	}
}
