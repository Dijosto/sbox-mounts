using Sandbox.Mounting;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace CounterStrike2;

public sealed partial class CounterStrikeMount : SourceEngine2.Source2GameMount
{
	public override string Ident => "cs2";
	public override string Title => "Counter-Strike 2";
	public override long? SteamAppId => 730;
	protected override string MapDirectory => "game/csgo/maps";
	protected override string GetMapDependencyArchive( string mapName ) =>
		$"game/csgo_community_addons/{mapName}/{mapName}_dir.vpk";
	protected override string PackagePath => "game/csgo/pak01_dir.vpk";
	protected override IReadOnlyList<string> FallbackPackagePaths => ["game/core/pak01_dir.vpk"];

	protected override Task Mount( MountContext context )
	{
		var agent = new AgentPrefab();
		agent.Tags.Add( "npc" );
		context.Add( ResourceType.PrefabFile, "entities/npcs/sas_agent.prefab", agent );
		return base.Mount( context );
	}

	protected override bool CreateMapObject( Sandbox.GameObject go, Sandbox.MapLoader.ObjectEntry entity ) =>
		entity.TypeName == "light_barn" && BarnLight.TryCreate( go, entity );

	protected override Sandbox.Material GetPostProcessingMaterial( string profilePath )
	{
		var grade = Sandbox.Texture.Load( profilePath + "/color_correction.vtex", false );
		if ( grade is not { IsError: false } ) return null;

		var material = Sandbox.Material.Create( profilePath + "/color_correction.vmat", "shaders/source2/color_correction.shader" );
		material?.Set( "g_tGradingVolume", grade );
		return material;
	}

	protected override string ResolveShader( string shader ) => shader switch
	{
		"csgo_decalmodulate.vfx" => "shaders/cs2/decal_modulate.shader",
		"sky_occluder.vfx" => "shaders/cs2/sky_occluder.shader",
		"csgo_character.vfx" => "shaders/cs2/character.shader",
		"csgo_weapon.vfx" => "shaders/cs2/weapon.shader",
		"csgo_weapon_sticker.vfx" => "shaders/cs2/weapon_sticker.shader",
		"csgo_simple_liquid.vfx" => "shaders/cs2/simple_liquid.shader",
		"csgo_simple.vfx" => "shaders/cs2/simple_surface.shader",
		"csgo_complex.vfx" => "shaders/cs2/complex_surface.shader",
		"csgo_black_unlit.vfx" => "shaders/cs2/black_unlit.shader",
		"csgo_unlitgeneric.vfx" => "shaders/cs2/unlit_generic.shader",
		"csgo_environment_blend.vfx" => "shaders/cs2/environment_blend.shader",
		"csgo_environment.vfx" => "shaders/cs2/environment.shader",
		"csgo_effects.vfx" => "shaders/cs2/effects.shader",
		"csgo_foliage.vfx" => "shaders/cs2/foliage.shader",
		"csgo_water.vfx" => "shaders/cs2/water_surface_animated.shader",
		"csgo_water_fancy.vfx" => "shaders/cs2/water_fancy.shader",
		"csgo_glass.vfx" => "shaders/cs2/glass.shader",
		"csgo_static_overlay.vfx" => "shaders/static_overlay.shader",
		"simple.vfx" => "shaders/simple.shader",
		"generic.vfx" => "shaders/generic.shader",
		"tools_generic.vfx" => "shaders/tools/tools_generic.shader",
		"visualize_physics.vfx" => "shaders/cs2/visualize_physics.shader",
		"sky.vfx" => "shaders/sky.shader",
		"csgo_simple_3layer_parallax.vfx" => "shaders/cs2/simple_3layer_parallax.shader",
		"csgo_simple_2way_blend.vfx" => "shaders/cs2/simple_2way_blend.shader",
		"csgo_vertexlitgeneric.vfx" => "shaders/cs2/vertexlit_generic.shader",
		"csgo_lightmappedgeneric.vfx" => "shaders/cs2/lightmapped_generic.shader",
		_ => "shaders/standard.shader"
	};
}
