using Sandbox;
using SourceEngine2;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Dota2;

internal static class GroundProjection
{
	static readonly string[] unsupportedFeatures =
	[
		"F_USE_SHEETS", "F_NORMAL_MAP", "F_DETAIL", "F_FOG",
		"F_HEIGHT_FADE", "F_SPRAY_FEATURES", "F_REFRACT", "F_HEIGHT_MAP", "F_FLOW_EFFECT"
	];

	internal static Action<GameObject> Read( Dictionary<string, object> renderer )
	{
		if ( renderer.Keys.Any( k => k is not ("_class" or "m_hProjectedMaterial" or "m_vecProjectedMaterials" or "m_bFlipHorizontal" or "m_bProjectWater"
			or "m_bEnableProjectedDepthControls" or "m_flMinProjectionDepth" or "m_flMaxProjectionDepth") ) ) return null;

		var path = (renderer.GetValueOrDefault( "m_hProjectedMaterial" ), renderer.GetValueOrDefault( "m_vecProjectedMaterials" )) switch
		{
			(string direct, null) => direct,
			(null, object[] { Length: 1 } slots) when slots[0] is Dictionary<string, object> { Count: 1 } slot => slot.GetValueOrDefault( "m_hMaterial" ) as string,
			_ => null
		};
		if ( path is null ) return null;

		Vector2 depth = default;
		if ( renderer.GetValueOrDefault( "m_bEnableProjectedDepthControls" ) is true )
		{
			if ( !ParticleLiteral.Scalar( renderer.GetValueOrDefault( "m_flMinProjectionDepth" ), out var min )
				|| !ParticleLiteral.Scalar( renderer.GetValueOrDefault( "m_flMaxProjectionDepth" ), out var max )
				|| !float.IsFinite( min ) || !float.IsFinite( max ) || min >= max ) return null;
			depth = new( min, max );
		}

		var material = Material.Load( $"mount://dota2/{path}" );
		if ( material?.ShaderName != "shaders/dota/ground_projection.shader" ) return null;

		foreach ( var feature in unsupportedFeatures )
			if ( material.GetFeature( feature ) != 0 ) return null;

		bool flip = renderer.GetValueOrDefault( "m_bFlipHorizontal" ) is true;
		return go =>
		{
			var draw = go.AddComponent<ParticleProjection>();
			draw.Material = material;
			draw.DepthRange = depth;
			draw.FlipHorizontal = flip;
		};
	}
}
