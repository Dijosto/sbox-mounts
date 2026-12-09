using Sandbox.Mounting;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace CounterStrike2;

public sealed partial class CounterStrikeMount : SourceEngine2.Source2GameMount
{
	public override string Ident => "cs2";
	public override string Title => "Counter-Strike 2";
	public override long? SteamAppId => 730;
	protected override bool UseSkyboxReferencePosition => false;
	protected override bool UseStationarySunCascades => true;
	protected override Sandbox.Material GetCubemapFogMaterial( Sandbox.MapLoader.ObjectEntry entity ) =>
		entity.GetValue<int>( "cubemapfogsource" ) == 2 ? entity.GetResource<Sandbox.Material>( "cubemapfogskymaterial" ) : null;

	protected override string GetCubemapFogSkyTarget( Sandbox.MapLoader.ObjectEntry entity ) =>
		entity.GetValue<int>( "cubemapfogsource" ) == 1 ? entity.GetString( "cubemapfogskyentity" ) : null;

	protected override string MapDirectory => "game/csgo/maps";
	protected override string GetMapDependencyArchive( string mapName ) =>
		$"game/csgo_community_addons/{mapName}/{mapName}_dir.vpk";
	protected override string PackagePath => "game/csgo/pak01_dir.vpk";
	protected override IReadOnlyList<string> FallbackPackagePaths => ["game/core/pak01_dir.vpk"];

	Lazy<Sandbox.Texture> environmentBrdf;

	protected override Task Mount( MountContext context )
	{
		environmentBrdf = new( () => LoadTexturePlane( "textures/dev/brdf_lut.vtex", 1 ) );
		var agent = new AgentPrefab();
		agent.Tags.Add( "npc" );
		context.Add( ResourceType.PrefabFile, "entities/npcs/sas_agent.prefab", agent );
		return base.Mount( context );
	}

	protected override bool CreateMapObject( Sandbox.GameObject go, Sandbox.MapLoader.ObjectEntry entity ) =>
		entity.TypeName switch
		{
			"prop_physics_multiplayer" => CreatePhysicsProp( go, entity ),
			"info_map_parameters" => MapWeather.Create( go, entity ),
			"info_particle_system" => SourceEngine2.MapParticle.Create( go, entity ),
			"light_barn" => BarnLight.TryCreate( go, entity ),
			"func_movelinear" => LinearMover.Create( go, entity ),
			"info_target" => MovementTarget.Create( go, entity ),
			"logic_auto" => MapSpawnOutputs.Create( go, entity ),
			"sky_camera_volume" => SkyCameraVolume.Create( go, entity ),
			"sky_camera_volume_target" => SkyCameraTarget.Create( go, entity ),
			_ => false
		};

	static bool CreatePhysicsProp( Sandbox.GameObject go, Sandbox.MapLoader.ObjectEntry entity )
	{
		var model = entity.GetResource<Sandbox.Model>( "model" );
		if ( model is null || model.IsError ) return false;

		const int startAsleep = 1, debris = 4, motionDisabled = 8;
		int flags = entity.GetValue<int>( "spawnflags" );
		if ( (flags & debris) != 0 ) go.Tags.Add( "debris" );

		var prop = go.AddComponent<Sandbox.Prop>();
		prop.Model = model;
		prop.MaterialGroup = entity.GetString( "skin", "default" );
		prop.Tint = entity.GetValue( "rendercolor", Color.White );
		prop.StartAsleep = (flags & startAsleep) != 0;
		prop.IsStatic = (flags & motionDisabled) != 0;
		return true;
	}

	protected override Sandbox.SceneObject CreateMapSceneObject( Sandbox.SceneWorld world, Sandbox.MapLoader.ObjectEntry entity ) =>
		entity.TypeName == "path_particle_rope_clientside" ? StaticParticleCable.Create( world, entity ) : null;

	protected override void ConfigureBreakPiece( Sandbox.Gib piece, Vector3? impactPosition )
	{
		foreach ( var material in piece.Model.Materials )
		{
			if ( material?.ShaderName != "shaders/cs2/glass.shader" || material.GetFeature( "F_VERTEX_BREAK_ANIMATION" ) == 0 ) continue;
			var glass = piece.GameObject.AddComponent<ShatteredGlass>();
			glass.ImpactPosition = impactPosition.HasValue ? piece.WorldTransform.PointToLocal( impactPosition.Value ) : Vector3.Zero;
			glass.BrokenAt = Sandbox.Time.Now;
			break;
		}
	}

	protected override void ConfigureMaterial( Sandbox.Material material )
	{
		bool usesEnvironmentBrdf = material.ShaderName switch
		{
			"shaders/cs2/complex_surface.shader" => material.GetFeature( "F_UNLIT" ) == 0,
			"shaders/cs2/lightmapped_generic.shader" => material.GetFeature( "F_SPECULAR_INDIRECT" ) != 0,
			_ => false
		};
		if ( usesEnvironmentBrdf && environmentBrdf.Value is { } lookup )
		{
			material.Set( "EnvironmentBrdf", lookup );
			material.SetFeature( "F_ENVIRONMENT_BRDF_LOOKUP", 1 );
			return;
		}

		if ( material.ShaderName is "shaders/cs2/foliage.shader" or "shaders/cs2/static_overlay.shader" )
		{
			BindAverage( "Color", "AverageColor" );
			if ( material.ShaderName == "shaders/cs2/foliage.shader" && material.GetVector4( "g_bApplyColorCorrectionToTransmissiveColor" ).x != 0 )
				BindAverage( "TransmissiveColor", "AverageTransmissiveColor" );
			return;
		}

		bool blended = material.ShaderName == "shaders/cs2/environment_blend.shader";
		if ( !blended && material.ShaderName != "shaders/cs2/environment.shader" ) return;

		if ( material.GetFeature( "F_WETNESS" ) != 0 )
			material.Set( "RainRipples", Sandbox.Texture.Load( "mount://cs2/materials/dev/rain_ripples.vtex", false ) );

		BindAverage( "Color1", "AverageColor1" );
		if ( blended )
		{
			// Older materials use the shader's original names for the second layer's border features.
			CopyFeatureAlias( "F_BLEND_EFFECTS", "F_BLEND_EFFECTS_2" );
			CopyFeatureAlias( "F_BORDER_BLEND_MODE", "F_BORDER_BLEND_MODE_2" );
			CopyFeatureAlias( "F_BORDER_ROUGHNESS", "F_BORDER_ROUGHNESS_2" );
			BindAverage( "Color2", "AverageColor2" );
			if ( material.GetFeature( "F_ENABLE_LAYER_3" ) != 0 ) BindAverage( "Color3", "AverageColor3" );
		}

		void CopyFeatureAlias( string alias, string name )
		{
			var value = material.GetFeature( alias );
			if ( value != 0 && material.GetFeature( name ) == 0 ) material.SetFeature( name, value );
		}

		void BindAverage( string texture, string parameter )
		{
			if ( material.GetTexture( texture )?.AverageColor is { } average ) material.Set( parameter, average );
		}
	}

	protected override string ResolveShader( string shader ) => shader switch
	{
		"cables.vfx" => "shaders/cs2/cable.shader",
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
		"csgo_static_overlay.vfx" => "shaders/cs2/static_overlay.shader",
		"simple.vfx" => "shaders/simple.shader",
		"generic.vfx" => "shaders/cs2/generic_surface.shader",
		"tools_generic.vfx" => "shaders/tools/tools_generic.shader",
		"visualize_physics.vfx" => "shaders/cs2/visualize_physics.shader",
		"sky.vfx" => "shaders/sky.shader",
		"unlit.vfx" => "shaders/unlit.shader",
		"csgo_simple_3layer_parallax.vfx" => "shaders/cs2/simple_3layer_parallax.shader",
		"csgo_simple_2way_blend.vfx" => "shaders/cs2/simple_2way_blend.shader",
		"csgo_vertexlitgeneric.vfx" => "shaders/cs2/vertexlit_generic.shader",
		"csgo_lightmappedgeneric.vfx" => "shaders/cs2/lightmapped_generic.shader",
		_ => "shaders/standard.shader"
	};
}
