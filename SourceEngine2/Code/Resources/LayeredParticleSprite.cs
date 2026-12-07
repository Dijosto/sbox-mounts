using System;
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

	internal override string ShaderPath => "shaders/source2/layered_sprite.shader";
	internal override int SecondarySequence( Particle p ) => Math.Min( SequenceMax, SequenceMin + (int)(p.Rand( 6247 ) * (SequenceMax - SequenceMin + 1)) );

	internal override void Configure( CommandList commands )
	{
		commands.Attributes.Set( "LayerParameters", new Vector4( LayerRate, LayerZoom, SizeFade.Min, SizeFade.Max ) );
	}
}
