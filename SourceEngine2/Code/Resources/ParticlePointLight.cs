using Sandbox;
using System;
using System.Collections.Generic;
using System.Linq;

namespace SourceEngine2;

internal static class ParticlePointLight
{
	internal static Action<GameObject> Read( Dictionary<string, object> renderer )
	{
		if ( renderer.Keys.Any( key => key is not ("_class" or "m_vecColorScale" or "m_flIntensity" or "m_flRadiusMultiplier" or "m_bCastShadows") )
			|| !ParticleLiteral.Scalar( renderer.GetValueOrDefault( "m_flIntensity" ) ?? 1, out var intensity )
			|| !ParticleLiteral.Scalar( renderer.GetValueOrDefault( "m_flRadiusMultiplier" ) ?? 8, out var radius )
			|| !float.IsFinite( intensity ) || !float.IsFinite( radius ) || intensity < 0 || radius < 0 ) return null;

		var color = Color.White;
		if ( renderer.TryGetValue( "m_vecColorScale", out var input )
			&& (input is not Dictionary<string, object> scale || scale.GetValueOrDefault( "m_nType" ) is not "PVEC_TYPE_LITERAL_COLOR"
			|| !ParticleLiteral.Color24( scale.GetValueOrDefault( "m_LiteralColor" ), out color )) ) return null;

		bool shadows = renderer.GetValueOrDefault( "m_bCastShadows" ) is true;
		return go =>
		{
			var light = go.AddComponent<ParticleLightRenderer>();
			light.LightColor = color.ToLinear();
			light.Brightness = intensity;
			light.Attenuation = 0;
			light.CastShadows = shadows;
			// ParticleEffect stores diameter. The light range is measured against authored radius.
			light.Scale = radius * 0.5f;
		};
	}
}
