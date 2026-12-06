using Sandbox;
using Sandbox.Rendering;
using System;
using System.Collections.Generic;

namespace CounterStrike2;

internal sealed class WaterFoamSystem : GameObjectSystem<WaterFoamSystem>
{
	internal readonly List<WaterFoamSprite> Sprites = [];
	readonly Dictionary<CameraComponent, View> views = [];
	readonly List<CameraComponent> removed = [];
	Material material, modulateMaterial;

	public WaterFoamSystem( Scene scene ) : base( scene )
	{
		Listen( Stage.FinishUpdate, 1, Update, "Water foam" );
	}

	void Update()
	{
		if ( Sprites.Count == 0 && views.Count == 0 ) return;
		foreach ( var (camera, view) in views )
		{
			if ( Sprites.Count > 0 && camera.IsValid() && camera.Active && view.Size == SizeFor( camera ) ) continue;
			view.Release( camera );
			removed.Add( camera );
		}
		foreach ( var camera in removed ) views.Remove( camera );
		removed.Clear();
		if ( Sprites.Count == 0 ) return;

		material ??= Material.FromShader( "shaders/cs2/water_effect_sprite.shader" );
		bool needsDepth = false;
		bool hasModulate = false;
		foreach ( var sprite in Sprites )
		{
			sprite.Prepare();
			if ( sprite.Effect.Particles.Count == 0 ) continue;
			needsDepth |= sprite.TestDepth;
			hasModulate |= sprite.Modulate;
		}
		if ( hasModulate ) modulateMaterial ??= Material.FromShader( "shaders/cs2/water_effect_mod2x.shader" );
		foreach ( var camera in Scene.GetAll<CameraComponent>() )
		{
			if ( !views.TryGetValue( camera, out var view ) )
				views.Add( camera, view = new View( camera, SizeFor( camera ) ) );
			view.Commands.Reset();
			if ( needsDepth ) view.Commands.Attributes.GrabDepthTexture( "WaterSceneDepth" );
			view.Commands.Clear( view.Texture, new Color( 0.5f, 0.5f, 0.5f ) );
			view.Commands.SetRenderTarget( view.Target );
			foreach ( var sprite in Sprites ) sprite.Draw( view.Commands, sprite.Modulate ? modulateMaterial : material );
			view.Commands.ClearRenderTarget();
		}
	}

	static Vector2Int SizeFor( CameraComponent camera )
	{
		var size = camera.RenderTarget is { } texture ? new Vector2( texture.Width, texture.Height ) : camera.ScreenRect.Size;
		return new( Math.Max( 1, (int)size.x / 2 ), Math.Max( 1, (int)size.y / 2 ) );
	}

	public override void Dispose()
	{
		foreach ( var (camera, view) in views ) view.Release( camera );
		views.Clear();
		base.Dispose();
	}

	sealed class View
	{
		public readonly Vector2Int Size;
		public readonly CommandList Commands = new( "Water foam" );
		public readonly Texture Texture;
		public readonly RenderTarget Target;

		public View( CameraComponent camera, Vector2Int size )
		{
			Size = size;
			Texture = Sandbox.Texture.CreateRenderTarget().WithSize( size.x, size.y ).WithFormat( ImageFormat.RGBA16161616F ).Create();
			Target = RenderTarget.From( Texture );
			camera.RenderAttributes.Set( "CS2WaterEffects", Texture );
			camera.RenderAttributes.Set( "CS2WaterEffectsActive", true );
			camera.AddCommandList( Commands, Sandbox.Rendering.Stage.AfterOpaque );
		}

		public void Release( CameraComponent camera )
		{
			if ( camera.IsValid() )
			{
				camera.RemoveCommandList( Commands );
				camera.RenderAttributes.Set( "CS2WaterEffectsActive", false );
				camera.RenderAttributes.Set( "CS2WaterEffects", Sandbox.Texture.Black );
			}
			Target.Dispose();
			Texture.Dispose();
		}
	}
}
