using Sandbox;
using System;
using System.Collections.Generic;
using System.Linq;

namespace SourceEngine2;

[Hide]
public sealed class ParticleNormalBlend : ParticleController
{
	[Property] public Vector3 Target { get; set; }
	[Property] public Vector4? Interpolation { get; set; }
	[Property] public bool Normalize { get; set; }

	float age, amount;

	internal static bool Read( Dictionary<string, object> op, out Vector4 range )
	{
		range = default;
		if ( op.Keys.Any( k => k is not ("_class" or "m_nFieldInput" or "m_nFieldOutput" or "m_flInterpolation") )
			|| Convert.ToInt32( op.GetValueOrDefault( "m_nFieldInput" ) ) != 22 || Convert.ToInt32( op.GetValueOrDefault( "m_nFieldOutput" ) ) != 21
			|| op.GetValueOrDefault( "m_flInterpolation" ) is not Dictionary<string, object> input
			|| input.GetValueOrDefault( "m_nType" ) is not "PF_TYPE_COLLECTION_AGE" || input.GetValueOrDefault( "m_nMapType" ) is not "PF_MAP_TYPE_REMAP"
			|| input.GetValueOrDefault( "m_nInputMode" ) is not (null or "PF_INPUT_MODE_CLAMPED") ) return false;
		range = new( Number( "m_flInput0", 0 ), Number( "m_flInput1", 1 ), Number( "m_flOutput0", 0 ), Number( "m_flOutput1", 1 ) );
		return range.y > range.x;

		float Number( string key, float fallback ) => Convert.ToSingle( input.GetValueOrDefault( key ) ?? fallback );
	}

	protected override void OnEnabled()
	{
		age = 0;
		base.OnEnabled();
	}

	protected override void OnBeforeStep( float delta )
	{
		age += delta;
		if ( Interpolation is { } range )
			amount = float.Lerp( range.z, range.w, Math.Clamp( (age - range.x) / (range.y - range.x), 0, 1 ) );
	}

	protected override void OnParticleStep( Particle particle, float delta )
	{
		var normal = particle.Get<Vector3>( "SourceEngine2.Normal" );
		normal += (Target - normal) * amount;
		particle.Set( "SourceEngine2.Normal", Normalize ? normal.Normal : normal );
	}
}
