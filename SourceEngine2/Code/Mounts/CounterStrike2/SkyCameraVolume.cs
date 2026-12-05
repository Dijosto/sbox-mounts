using Sandbox;
using System;
using Sandbox.Rendering;
using Sandbox.Volumes;

namespace CounterStrike2;

[Hide]
public sealed class SkyCameraVolume : SkyboxVolume
{
	string targetName;

	internal static bool Create( GameObject go, MapLoader.ObjectEntry data )
	{
		var volume = go.AddComponent<SkyCameraVolume>();
		volume.targetName = data.GetValue<string>( "target" );
		volume.Bounds = new( data.GetValue<Vector3>( "box_mins", -256 ), data.GetValue<Vector3>( "box_maxs", 256 ) );
		volume.Priority = data.GetValue<int>( "priority" );
		volume.Enabled = !data.GetValue<bool>( "startdisabled" );
		if ( data.GetValue<bool>( "SkyboxBlurEffect" ) )
		{
			var region = go.AddComponent<PostProcessVolume>();
			region.SceneVolume = new SceneVolume { Type = SceneVolume.VolumeTypes.Box, Box = volume.Bounds };
			region.Priority = volume.Priority;
			region.BlendDistance = 0;
			go.AddComponent<SkyCameraBlur>().Origin = data.GetValue<Vector3>( "blur_origin" ) + data.WorldOrigin;
		}
		return true;
	}

	protected override void OnStart()
	{
		var map = GameObject.GetComponentInParent<MapInstance>();
		if ( !map.IsValid() || string.IsNullOrEmpty( targetName ) ) return;
		foreach ( var camera in map.GetComponentsInChildren<SkyCameraTarget>( true ) )
		{
			if ( !string.Equals( camera.TargetName, targetName, StringComparison.OrdinalIgnoreCase ) ) continue;
			Target = camera.GameObject;
			CameraScale = camera.Scale;
			Background = camera.Material;
			break;
		}
	}
}

[Hide]
public sealed class SkyCameraTarget : Component
{
	internal string TargetName { get; private set; }
	internal float Scale { get; private set; }
	internal Material Material { get; private set; }

	internal static bool Create( GameObject go, MapLoader.ObjectEntry data )
	{
		var camera = go.AddComponent<SkyCameraTarget>();
		camera.TargetName = data.TargetName;
		camera.Scale = data.GetValue( "scale", 16f );
		camera.Material = data.GetResource<Material>( "sky_material" );
		return true;
	}
}

[Hide]
public sealed class SkyCameraBlur : BasePostProcess
{
	internal Vector3 Origin { get; set; }
	Material material;

	public override void Render()
	{
		if ( Camera.RenderExcludeTags.Has( "skybox" ) || (!Camera.RenderTags.IsEmpty && !Camera.RenderTags.Has( "skybox" )) ) return;
		var volume = SkyboxVolume.At( Scene.SceneWorld, Camera.WorldPosition );
		var effect = volume?.GameObject.GetComponent<SkyCameraBlur>();
		if ( !effect.IsValid() || !effect.Active ) return;
		material ??= Material.FromShader( "shaders/cs2/sky_camera_blur.shader" );
		Attributes.Set( "BlurOrigin", effect.Origin );
		Blit( BlitMode.WithBackbuffer( material, Stage.AfterSkybox ), "Sky camera blur" );
	}
}
