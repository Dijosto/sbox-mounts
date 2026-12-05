using Sandbox;

namespace Unity.BloonsTD6;

/// <summary>
/// The game's picture of a pop, shown for a moment where a bloon was.
/// </summary>
internal sealed class PopEffect : Component
{
	const float Lasts = 0.12f;
	const string Picture = "Assets/ResizedImages/Effects/Textures/Pop.png.vtex";

	TimeSince shown;

	public static void Show( Vector3 position, float size )
	{
		if ( Application.IsHeadless || Game.ActiveScene is not { } scene ) return;
		var texture = Texture.Load( $"mount://{BloonsTD6Mount.MountIdent}/{Picture}" );
		if ( texture is null || texture.IsError ) return;
		using ( scene.Push() )
		{
			var effect = new GameObject( true, "Pop" ) { WorldPosition = position, NetworkMode = NetworkMode.Never };
			effect.Flags |= GameObjectFlags.NotSaved;
			var sprite = effect.AddComponent<SpriteRenderer>();
			sprite.Sprite = Sprite.FromTexture( texture );
			sprite.Size = size;
			effect.AddComponent<PopEffect>().shown = 0;
		}
	}

	protected override void OnUpdate()
	{
		if ( shown > Lasts ) GameObject.Destroy();
	}
}
