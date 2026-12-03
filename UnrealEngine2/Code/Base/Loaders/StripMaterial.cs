using Sandbox;
using Sandbox.Mounting;

namespace UnrealEngine2.Base;

internal sealed class StripMaterial( string bitmap, int blend ) : ResourceLoader<GameMount>
{
	protected override object Load()
	{
		var texture = Texture.Load( $"mount://{Host.Ident}/textures/{bitmap}.vtex" );
		if ( texture is not { IsError: false } ) return null;
		var material = Material.Create( Path, "shaders/ue2/strip.shader" );
		material.SetFeature( "F_UE2_BLEND", blend );
		material.Set( "g_tColor", texture );
		return material;
	}
}
