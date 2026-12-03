using Sandbox;

namespace UnrealEngine2.Base;

internal sealed class TextureAnimationFrame : GameObjectSystem<TextureAnimationFrame>
{
	public TextureAnimationFrame( Scene scene ) : base( scene )
	{
		// A linked Unreal texture with no frame rate advances once per rendered update.
		if ( !Application.IsDedicatedServer )
			Listen( Stage.PrepareRender, 0, () => scene.RenderAttributes.Set( "UE2AnimationFrame", (int)Application.FrameCount ), "Animated textures" );
	}
}
