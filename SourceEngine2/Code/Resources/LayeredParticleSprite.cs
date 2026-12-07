using System;
using System.Collections.Generic;
using System.Linq;
using Sandbox;
using Sandbox.Rendering;

namespace SourceEngine2;

[Hide]
public sealed class LayeredParticleSprite : SheetParticleSprite
{
	[Property] public string TextureSheet { get; set; }
	internal override string SheetPath => TextureSheet;
	[Property] public int SequenceMin { get; set; }
	[Property] public int SequenceMax { get; set; }
	[Property] public float LayerRate { get; set; }
	[Property] public float LayerZoom { get; set; }
	[Property] public RangedFloat SizeFade { get; set; }

	[Property] public RangedFloat DistanceFade { get; set; }
	[Property] public Vector2 DistanceAlpha { get; set; }

	internal static bool ReadDistanceFade( Dictionary<string, object> inputs, out RangedFloat range, out Vector2 alpha )
	{
		range = default;
		alpha = default;
		if ( inputs.Keys.Any( k => k is not ("m_nCPin" or "m_flInputMin" or "m_flInputMax" or "m_flDistanceInputMin" or "m_flDistanceInputMax"
			or "m_flAlphaScaleMin" or "m_flAlphaScaleMax") )
			|| Convert.ToInt32( inputs.GetValueOrDefault( "m_nCPin" ) ?? -1 ) != 0
			|| Convert.ToSingle( inputs.GetValueOrDefault( "m_flInputMin" ) ) != Convert.ToSingle( inputs.GetValueOrDefault( "m_flInputMax" ) ?? 1 ) ) return false;
		if ( !ParticleLiteral.Scalar( inputs.GetValueOrDefault( "m_flDistanceInputMin" ) ?? 0, out float near )
			|| !ParticleLiteral.Scalar( inputs.GetValueOrDefault( "m_flDistanceInputMax" ), out float far )
			|| !float.IsFinite( near ) || !float.IsFinite( far ) || near < 0 || near >= far ) return false;
		range = new( near, far );
		alpha = new( Convert.ToSingle( inputs.GetValueOrDefault( "m_flAlphaScaleMin" ) ), Convert.ToSingle( inputs.GetValueOrDefault( "m_flAlphaScaleMax" ) ?? 1 ) );
		return float.IsFinite( alpha.x ) && float.IsFinite( alpha.y );
	}

	internal override string ShaderPath => "shaders/source2/layered_sprite.shader";
	internal override int SecondarySequence( Particle p ) => DistanceFade.Max > 0 ? 0 : Math.Min( SequenceMax, SequenceMin + (int)(p.Rand( 6247 ) * (SequenceMax - SequenceMin + 1)) );

	internal override void Configure( CommandList commands )
	{
		commands.Attributes.Set( "EmitterDistanceFade", new Vector4( DistanceFade.Min, DistanceFade.Max, DistanceAlpha.x, DistanceAlpha.y ) );
		commands.Attributes.Set( "EmitterPosition", WorldPosition );
		commands.Attributes.Set( "LayerParameters", new Vector4( LayerRate, LayerZoom, SizeFade.Min, SizeFade.Max ) );
	}
}
