using Sandbox;
using Sandbox.Mounting;
using System.Collections.Generic;

namespace Dota2;

public sealed class DotaMount : SourceEngine2.Source2GameMount
{
	public override string Ident => "dota2";
	public override string Title => "Dota 2";
	public override long? SteamAppId => 570;
	protected override string MapDirectory => "game/dota/maps";
	protected override string PackagePath => "game/dota/pak01_dir.vpk";
	protected override IReadOnlyList<string> FallbackPackagePaths => ["game/core/pak01_dir.vpk"];

	protected override bool CreateMapObject( GameObject go, MapLoader.ObjectEntry entity )
	{
		if ( entity.TypeName != "env_global_light" ) return false;

		var sun = go.AddComponent<DirectionalLight>();
		sun.LightColor = entity.GetValue( "color", Color.White ).ToLinear().WithAlpha( 1 );
		sun.Intensity = entity.GetValue( "lightscale", 1f );
		sun.Shadows = entity.GetValue( "enableshadows", true );
		sun.Enabled = !entity.GetValue<bool>( "startdisabled" );
		return true;
	}

	protected override string ResolveShader( string shader ) => shader switch
	{
		"water_dota.vfx" => "shaders/dota/water.shader",
		"ice_surface_dota.vfx" => "shaders/dota/ice_surface.shader",
		"crystal.vfx" => "shaders/dota/crystal.shader",
		"multiblend.vfx" => "shaders/dota/multiblend.shader",
		"projected_dota.vfx" => "shaders/dota/ground_projection.shader",
		"stickers.vfx" => "shaders/dota/sticker.shader",
		"hero.vfx" => "shaders/dota/hero.shader",
		"global_lit_simple.vfx" => "shaders/dota/global_lit.shader",
		"ui.vfx" or "unlit.vfx" => "shaders/unlit.shader",
		_ => "shaders/standard.shader"
	};
}
