using Sandbox;
using System.Collections.Generic;

namespace SourceEngine2;

internal sealed class ParticleSphere
{
	float inner, outer, speedMin, speedMax;
	Vector3 bias = Vector3.One, absolute;
	Vector3 localSpeedMin, localSpeedMax;
	bool local;
	int controlPoint;

	public static ParticleSphere Read( Dictionary<string, object> op )
	{
		var sphere = new ParticleSphere();
		foreach ( var (key, value) in op )
		{
			switch ( key )
			{
				case "_class": break;
				case "m_nControlPointNumber" when int.TryParse( value?.ToString(), out sphere.controlPoint ) && sphere.controlPoint >= 0: break;
				case "m_fRadiusMin" when ParticleLiteral.Scalar( value, out sphere.inner ): break;
				case "m_fRadiusMax" when ParticleLiteral.Scalar( value, out sphere.outer ): break;
				case "m_fSpeedMin" when ParticleLiteral.Scalar( value, out sphere.speedMin ): break;
				case "m_fSpeedMax" when ParticleLiteral.Scalar( value, out sphere.speedMax ): break;
				case "m_LocalCoordinateSystemSpeedMin" when ParticleLiteral.Vector( value, out sphere.localSpeedMin ): break;
				case "m_LocalCoordinateSystemSpeedMax" when ParticleLiteral.Vector( value, out sphere.localSpeedMax ): break;
				case "m_vecDistanceBias" when ParticleLiteral.Vector( value, out sphere.bias ): break;
				case "m_vecDistanceBiasAbs" when ParticleLiteral.Vector( value, out sphere.absolute ): break;
				case "m_bLocalCoords" when value is bool local: sphere.local = local; break;
				default: return null;
			}
		}
		return sphere.inner >= 0 && sphere.inner <= sphere.outer ? sphere : null;
	}

	public ParticleEmitter Create( GameObject go, bool move )
	{
		var origin = go;
		if ( controlPoint != 0 )
		{
			origin = new GameObject( go, false, $"Control point {controlPoint}" );
			var placement = go.AddComponent<ParticleEmitterPlacement>();
			placement.Origin = origin;
			placement.ControlPoint = controlPoint;
		}
		var emitter = origin.AddComponent<ParticleSphereEmitter>();
		emitter.Radius = outer;
		emitter.MinimumRadius = inner;
		emitter.Velocity = 0;
		if ( move )
		{
			emitter.RadialVelocity = speedMin == speedMax ? speedMin : new ParticleFloat( speedMin, speedMax );
			ParticleLocalVelocity.Add( go, localSpeedMin, localSpeedMax, controlPoint );
		}
		emitter.DistanceBias = bias;
		emitter.NormalizeBias = bias != Vector3.One;
		emitter.LocalDirection = local;
		if ( absolute.x != 0 ) emitter.OneSidedAxes |= ParticleSphereEmitter.EmitAxes.X;
		if ( absolute.y != 0 ) emitter.OneSidedAxes |= ParticleSphereEmitter.EmitAxes.Y;
		if ( absolute.z != 0 ) emitter.OneSidedAxes |= ParticleSphereEmitter.EmitAxes.Z;
		if ( origin != go ) origin.Enabled = true;
		return emitter;
	}
}
