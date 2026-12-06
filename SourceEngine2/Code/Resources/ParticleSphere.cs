using Sandbox;
using System;
using System.Collections.Generic;

namespace SourceEngine2;

internal sealed class ParticleSphere
{
	float inner, outer, speedMin, speedMax;
	Vector3 bias = Vector3.One, absolute;
	bool local;

	public static ParticleSphere Read( Dictionary<string, object> op )
	{
		var sphere = new ParticleSphere();
		foreach ( var (key, value) in op )
		{
			switch ( key )
			{
				case "_class": break;
				case "m_fRadiusMin" when Scalar( value, out sphere.inner ): break;
				case "m_fRadiusMax" when Scalar( value, out sphere.outer ): break;
				case "m_fSpeedMin" when Scalar( value, out sphere.speedMin ): break;
				case "m_fSpeedMax" when Scalar( value, out sphere.speedMax ): break;
				case "m_vecDistanceBias" when Vector( value, out sphere.bias ): break;
				case "m_vecDistanceBiasAbs" when Vector( value, out sphere.absolute ): break;
				case "m_bLocalCoords" when value is bool local: sphere.local = local; break;
				default: return null;
			}
		}
		return sphere.inner >= 0 && sphere.inner <= sphere.outer ? sphere : null;
	}

	public ParticleEmitter Create( GameObject go, bool move )
	{
		var emitter = go.AddComponent<ParticleSphereEmitter>();
		emitter.Radius = outer;
		emitter.MinimumRadius = inner;
		emitter.Velocity = 0;
		if ( move ) emitter.RadialVelocity = speedMin == speedMax ? speedMin : new ParticleFloat( speedMin, speedMax );
		emitter.DistanceBias = bias;
		emitter.NormalizeBias = bias != Vector3.One;
		emitter.LocalDirection = local;
		if ( absolute.x != 0 ) emitter.OneSidedAxes |= ParticleSphereEmitter.EmitAxes.X;
		if ( absolute.y != 0 ) emitter.OneSidedAxes |= ParticleSphereEmitter.EmitAxes.Y;
		if ( absolute.z != 0 ) emitter.OneSidedAxes |= ParticleSphereEmitter.EmitAxes.Z;
		return emitter;
	}

	static bool Scalar( object value, out float number )
	{
		number = 0;
		if ( value is Dictionary<string, object> input )
		{
			if ( input.GetValueOrDefault( "m_nType" ) is not "PF_TYPE_LITERAL"
				|| input.GetValueOrDefault( "m_nMapType" ) is not (null or "PF_MAP_TYPE_DIRECT") ) return false;
			value = input.GetValueOrDefault( "m_flLiteralValue" ) ?? 0;
		}
		if ( value is not (int or long or float or double) ) return false;
		number = Convert.ToSingle( value );
		return true;
	}

	static bool Vector( object value, out Vector3 vector )
	{
		vector = default;
		if ( value is Dictionary<string, object> input )
		{
			if ( input.GetValueOrDefault( "m_nType" ) is not "PVEC_TYPE_LITERAL" ) return false;
			value = input.GetValueOrDefault( "m_vLiteralValue" );
		}
		if ( value is not Array { Length: 3 } lanes ) return false;
		vector = new( Convert.ToSingle( lanes.GetValue( 0 ) ), Convert.ToSingle( lanes.GetValue( 1 ) ), Convert.ToSingle( lanes.GetValue( 2 ) ) );
		return true;
	}
}
