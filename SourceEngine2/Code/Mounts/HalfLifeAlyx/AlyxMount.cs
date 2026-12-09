using Sandbox.Mounting;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace HalfLifeAlyx;

public sealed partial class AlyxMount : SourceEngine2.Source2GameMount
{
	public override string Ident => "hlalyx";
	public override string Title => "Half-Life: Alyx";
	public override long? SteamAppId => 546560;
	protected override string MapDirectory => "game/hlvr/maps";
	protected override string LightCookieAtlas => "materials/effects/lightcookies.vtex";
	protected override string PackagePath => "game/hlvr/pak01_dir.vpk";

	protected override Sandbox.Material CreateTonemappingMaterial( string profilePath, IReadOnlyDictionary<string, object> curve )
		=> CreateFilmicMaterial( profilePath, curve, clampToWhite: false );

	protected override Task Mount( MountContext context )
	{
		context.Add( ResourceType.AnimationGraph, "animgraphs/alyx.ag", new AlyxCharacterGraph() );
		return base.Mount( context );
	}
	protected override IReadOnlyList<string> FallbackPackagePaths => ["game/core/pak01_dir.vpk"];

	protected override bool CreateMapObject( Sandbox.GameObject go, Sandbox.MapLoader.ObjectEntry entity )
	{
		switch ( entity.TypeName )
		{
			case "hl_vr_texture_based_animatable": return KeyframeAnimation.Create( this, go, entity );
			case "info_particle_system": return SourceEngine2.MapParticle.Create( go, entity );
			case "logic_relay": return MapRelay.Create( go, entity );
			case "point_render_attr_curve": return RenderAttributeCurve.Create( go, entity );
			case "func_combine_barrier": break;
			default: return false;
		}
		var model = entity.GetResource<Sandbox.Model>( "model" );
		if ( model is null || model.IsError ) return false;

		var renderer = go.AddComponent<Sandbox.ModelRenderer>();
		renderer.Model = model;
		renderer.Tint = entity.GetValue( "rendercolor", Color.White );
		renderer.Enabled = !entity.GetValue<bool>( "startdisabled" );
		return true;
	}

	protected override void ConfigureMaterial( Sandbox.Material material )
	{
		if ( material.ShaderName == "vr_projected_decals.vfx" && material.GetFeature( "F_BLEND_MODE" ) == 3
			&& material.GetFeature( "F_TRIPLANAR_MAPPING" ) == 1 && material.GetFeature( "F_NORMAL_MAP" ) == 1
			&& material.GetFeature( "F_SPECULAR" ) == 1 && material.GetFeature( "F_SPECULAR_CUBE_MAP" ) == 1
			&& material.GetFeature( "F_USE_SHEETS" ) == 0 && material.GetFeature( "F_PARALLAX" ) == 0
			&& material.GetFeature( "F_CUTOFF_ANGLE" ) == 0 && material.GetFeature( "F_ALPHA_MODE" ) == 0 )
		{
			material.Shader = Sandbox.Shader.Load( LiquidProjector.Surface );
			return;
		}
		if ( material.ShaderName != "shaders/standard.shader" ) return;
		var foliage = material.GetFeature( "F_FOLIAGE_ANIMATION" );
		if ( material.GetFeature( "F_PRE_BAKED_VERTEX_ANIMATION" ) != 0 )
			material.Shader = Sandbox.Shader.Load( "shaders/hlvr/keyframe_animation.shader" );
		else if ( foliage is 1 or 3 )
			material.Shader = Sandbox.Shader.Load( "shaders/hlvr/branch.shader" );
		else if ( foliage == 4 || (foliage == 0 && material.GetFeature( "F_FOLIAGE_UV_ANIMATION" ) != 0) )
			material.Shader = Sandbox.Shader.Load( "shaders/hlvr/frond.shader" );
		else if ( material.GetFeature( "F_TEXTURE_ANIMATION" ) != 0 )
			material.Shader = Sandbox.Shader.Load( "shaders/cs2/complex_surface.shader" );
	}

	protected override string ResolveShader( string shader ) => shader switch
	{
		"vr_standard.vfx" or "vr_complex.vfx" => "shaders/standard.shader",
		"vr_black_unlit.vfx" => "shaders/cs2/black_unlit.shader",
		"vr_power_cables.vfx" => "shaders/hlvr/power_cables.shader",
		"vr_tarps.vfx" => "shaders/hlvr/tarp.shader",
		"vr_cilia.vfx" => "shaders/hlvr/cilia.shader",
		"vr_xen_foliage.vfx" => "shaders/hlvr/xen_foliage.shader",
		"vr_skin.vfx" => "shaders/hlvr/skin.shader",
		"vr_eyeball.vfx" => "shaders/eyeball.shader",
		"generic.vfx" => "shaders/cs2/generic_surface.shader",
		"tools_generic.vfx" => "shaders/tools/tools_generic.shader",
		"tools_sprite.vfx" => "shaders/tools/tools_sprite.shader",
		"sky.vfx" => "shaders/sky.shader",
		"vr_static_overlay.vfx" => "shaders/static_overlay.shader",
		"vr_simple_blend_to_triplanar.vfx" or "vr_simple_blend_to_xen_membrane.vfx" => "shaders/hlvr/simple_blend_to_triplanar.shader",
		"vr_simple_2way_blend.vfx" => "shaders/hlvr/simple_2way_blend.shader",
		"vr_parallax_occlusion.vfx" => "shaders/hlvr/parallax_occlusion.shader",
		"vr_simple_2layer_parallax.vfx" => "shaders/hlvr/simple_2layer_parallax.shader",
		"vr_simple_3layer_parallax.vfx" => "shaders/hlvr/simple_3layer_parallax.shader",
		"vr_bloody_simple.vfx" => "shaders/hlvr/bloody_simple.shader",
		"vr_energy_field.vfx" => "shaders/hlvr/energy_field.shader",
		"vr_wireframe_hologram.vfx" => "shaders/hlvr/wireframe_hologram.shader",
		"vr_hud_panel.vfx" => "shaders/hlvr/hud_panel.shader",
		"vr_item_counter.vfx" => "shaders/hlvr/item_counter.shader",
		"vr_monitor.vfx" => "shaders/hlvr/monitor.shader",
		"vr_panorama.vfx" => "shaders/hlvr/panorama.shader",
		"vr_simple_markable.vfx" => "shaders/hlvr/simple_markable.shader",
		"vr_simple.vfx" => "shaders/hlvr/simple.shader",
		"vr_simple_liquid.vfx" => "shaders/cs2/simple_liquid.shader",
		"refract.vfx" => "shaders/hlvr/refract.shader",
		"vr_glass.vfx" => "shaders/hlvr/glass.shader",
		"vr_glass_markable.vfx" => "shaders/hlvr/markable_glass.shader",
		_ => base.ResolveShader( shader )
	};
}
