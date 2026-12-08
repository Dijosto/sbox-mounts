namespace Doom;

public sealed class FuzzSprite : Component
{
	[RequireComponent] public SpriteRenderer Renderer { get; set; }

	internal static void Apply( SpriteRenderer sprite )
	{
		sprite.Opaque = false;
		sprite.Refraction = true;
		sprite.RefractionStrength = 2;
		sprite.OverlayColor = Color.Black;
		sprite.Shadows = false;
		sprite.NormalTexture = sprite.Texture;
		sprite.GameObject.GetOrAddComponent<FuzzSprite>().Renderer = sprite;
	}

	protected override void OnPreRender()
	{
		if ( Renderer.IsValid() && Renderer.NormalTexture != Renderer.Texture )
			Renderer.NormalTexture = Renderer.Texture;
	}
}
