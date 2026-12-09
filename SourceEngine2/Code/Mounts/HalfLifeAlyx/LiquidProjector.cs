using Sandbox;
using SourceEngine2;
using System;
using System.Collections.Generic;
using System.Linq;

namespace HalfLifeAlyx;

[Hide]
public sealed class LiquidProjector : ParticleProjection
{
	internal const string Surface = "shaders/hlvr/liquid_projector.shader";
	internal static Action<GameObject> Read( Dictionary<string, object> renderer )
	{
		if ( renderer.GetValueOrDefault( "m_hProjectedMaterial" ) is not string path
			|| renderer.GetValueOrDefault( "m_bProjectWater" ) is not false
			|| renderer.Keys.Any( key => key is not ("_class" or "m_hProjectedMaterial" or "m_bProjectWater") ) ) return null;
		var material = Material.Load( $"mount://hlalyx/{path}" );
		if ( material?.ShaderName != Surface ) return null;
		return go => go.AddComponent<LiquidProjector>().Material = material;
	}
}
