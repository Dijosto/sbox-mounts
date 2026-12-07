using Sandbox;
using Sandbox.Rendering;

namespace SourceEngine2;

[Hide]
public sealed class RefractiveParticleSprite : SheetParticleSprite
{
	[Property] public string NormalSheet { get; set; }
	internal override string SheetPath => NormalSheet;
	[Property] public float Strength { get; set; }
	internal override string ShaderPath => "shaders/source2/refractive_sprite.shader";
	internal override bool NeedsSceneColor => true;
	internal override void Configure( CommandList commands ) => commands.Attributes.Set( "RefractionAmount", Strength );
}
