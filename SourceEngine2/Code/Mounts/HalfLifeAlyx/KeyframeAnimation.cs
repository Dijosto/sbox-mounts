using Sandbox;
using SourceEngine2;
using System;

namespace HalfLifeAlyx;

internal sealed class KeyframeAnimation : Component, IMapInput
{
	public string TargetName { get; private set; }

	ModelRenderer renderer;
	float fps, frame;
	int frameCount;
	bool loop, playing;

	internal static bool Create( GameObject go, MapLoader.ObjectEntry data )
	{
		var model = data.GetResource<Model>( "model" );
		if ( model is null || model.IsError ) return false;

		var position = data.GetResource<Texture>( "texture_based_animation_position_keys" );
		var rotation = data.GetResource<Texture>( "texture_based_animation_rotation_keys" );
		if ( position is not { IsError: false } || rotation is not { IsError: false }
			|| position.Width != rotation.Width || position.Height != rotation.Height ) return false;

		var renderer = go.AddComponent<ModelRenderer>();
		renderer.Model = model;
		renderer.Attributes.Set( "PositionKeyFrames", position );
		renderer.Attributes.Set( "RotationKeyFrames", rotation );
		renderer.Attributes.Set( "KeyFrameInvHeight", 1f / position.Height );
		renderer.Enabled = !data.GetValue<bool>( "startdisabled" );

		var animation = go.AddComponent<KeyframeAnimation>();
		animation.TargetName = data.TargetName;
		animation.renderer = renderer;
		animation.frameCount = position.Height;
		animation.fps = data.GetValue( "fps", 30f );
		animation.loop = data.GetValue<bool>( "loop" );
		return true;
	}

	public void Accept( MapLoader.EntityOutput output )
	{
		switch ( output.InputName )
		{
			case "Enable": renderer.Enabled = true; break;
			case "Disable": renderer.Enabled = false; break;
			case "Start":
				frame = 0;
				renderer.Attributes.Set( "KeyFrame", frame );
				playing = true;
				break;
			case "Stop": playing = false; break;
			case "Kill": GameObject.Destroy(); break;
		}
	}

	protected override void OnUpdate()
	{
		if ( !playing ) return;
		frame += Time.Delta * fps;
		if ( loop ) frame %= frameCount;
		else if ( frame >= frameCount - 1 )
		{
			frame = frameCount - 1;
			playing = false;
		}
		renderer.Attributes.Set( "KeyFrame", Math.Clamp( frame, 0, frameCount - 1 ) );
	}
}
