using Sandbox;
using Sandbox.Rendering;
using System;
using System.Collections.Generic;

namespace SourceEngine2;

[Hide]
public sealed class RefractiveParticleSprite : Component
{
	[RequireComponent] public ParticleEffect Effect { get; set; }
	[Property] public string NormalSheet { get; set; }
	[Property] public float Strength { get; set; }
	[Property] public float RadiusScale { get; set; }
	[Property] public float AlphaScale { get; set; }
	[Property] public float CenterY { get; set; }
	[Property] public float FeatherDistance { get; set; }

	Texture sheet;
	Vertex[] vertices;
	GpuBuffer<Vertex> buffer;
	internal BBox Bounds { get; private set; }

	protected override void OnEnabled() => Scene.GetSystem<RefractiveParticleSystem>().Sprites.Add( this );

	protected override void OnDisabled()
	{
		Scene.GetSystem<RefractiveParticleSystem>().Sprites.Remove( this );
		buffer?.Dispose();
		buffer = null;
		vertices = null;
	}

	internal void Prepare()
	{
		int count = Effect.Particles.Count * 6;
		if ( count == 0 ) return;
		if ( vertices is null || count > vertices.Length )
		{
			buffer?.Dispose();
			vertices = new Vertex[Math.Max( count, (vertices?.Length ?? 0) * 2 )];
			buffer = new( vertices.Length, GpuBuffer.UsageFlags.Vertex );
		}

		int index = 0;
		var bounds = BBox.FromPositionAndSize( Effect.Particles[0].Position, 0 );
		float extent = 0;
		foreach ( var particle in Effect.Particles )
		{
			var (sin, cos) = MathF.SinCos( particle.Angles.roll * MathF.PI / 180 );
			var right = new Vector2( cos, sin ) * (particle.Size.x * RadiusScale);
			var down = new Vector2( sin, -cos ) * (particle.Size.y * RadiusScale);
			if ( particle.Angles.yaw == 180 ) right = -right;
			var corner = -right * 0.5f - down * (0.5f + CenterY);
			var tint = new Vector4( particle.Color.r, particle.Color.g, particle.Color.b, particle.Color.a * particle.Alpha * AlphaScale );
			bounds = bounds.AddPoint( particle.Position );
			extent = Math.Max( extent, right.Length * 0.5f + down.Length * (0.5f + MathF.Abs( CenterY )) );
			var time = particle.SequenceTime;
			Vertex Corner( float u, float v, Vector2 offset ) => new Vertex( particle.Position,
				new Vector4( u, v, particle.Sequence, Math.Max( 0, time.x ) + time.y + time.z ), Color32.White )
				{ Tangent = tint, TexCoord1 = new Vector4( offset.x, offset.y, 0, 0 ) };

			vertices[index] = Corner( 0, 0, corner );
			vertices[index + 1] = Corner( 1, 0, corner + right );
			vertices[index + 2] = Corner( 0, 1, corner + down );
			vertices[index + 3] = vertices[index + 1];
			vertices[index + 4] = Corner( 1, 1, corner + right + down );
			vertices[index + 5] = vertices[index + 2];
			index += 6;
		}
		Bounds = bounds.Grow( extent );
		buffer.SetData( vertices.AsSpan( 0, index ) );
	}

	internal void Draw( CommandList commands, Material material )
	{
		sheet ??= Texture.Load( NormalSheet, false );
		commands.Attributes.Set( "NormalSheet", sheet );
		commands.Attributes.Set( "SheetInfo", sheet.SequenceData );
		commands.Attributes.Set( "SnapToFrame", Effect.SnapToFrame );
		commands.Attributes.Set( "RefractionAmount", Strength );
		commands.Attributes.Set( "FeatherDistance", FeatherDistance );
		commands.Draw( buffer, material, 0, Effect.Particles.Count * 6 );
	}
}

internal sealed class RefractiveParticleSystem : GameObjectSystem<RefractiveParticleSystem>
{
	internal readonly List<RefractiveParticleSprite> Sprites = [];
	readonly Dictionary<CameraComponent, CommandList> cameras = [];
	readonly List<CameraComponent> removed = [];
	Material material;

	public RefractiveParticleSystem( Scene scene ) : base( scene )
	{
		Listen( Stage.FinishUpdate, 1, Update, "Refractive particles" );
	}

	void Update()
	{
		if ( Sprites.Count == 0 && cameras.Count == 0 ) return;
		foreach ( var (camera, commands) in cameras )
		{
			if ( Sprites.Count != 0 && camera.IsValid() && camera.Active ) continue;
			if ( camera.IsValid() ) camera.RemoveCommandList( commands );
			removed.Add( camera );
		}
		foreach ( var camera in removed ) cameras.Remove( camera );
		removed.Clear();
		if ( Sprites.Count == 0 ) return;
		foreach ( var sprite in Sprites ) sprite.Prepare();
		foreach ( var camera in Scene.GetAll<CameraComponent>() )
		{
			if ( !cameras.TryGetValue( camera, out var commands ) )
			{
				cameras[camera] = commands = new( "Refractive particles" );
				camera.AddCommandList( commands, Sandbox.Rendering.Stage.AfterTransparent );
			}
			commands.Reset();
			var frustum = camera.GetFrustum();
			bool grabbed = false;
			foreach ( var sprite in Sprites )
			{
				if ( sprite.Effect.Particles.Count == 0 || !frustum.IsInside( sprite.Bounds, true ) ) continue;
				if ( !grabbed )
				{
					commands.Attributes.GrabFrameTexture( "FrameBufferCopyTexture" );
					commands.Attributes.GrabDepthTexture( "ParticleSceneDepth" );
					grabbed = true;
				}
				material ??= Material.FromShader( "shaders/source2/refractive_sprite.shader" );
				sprite.Draw( commands, material );
			}
		}
	}

	public override void Dispose()
	{
		foreach ( var (camera, commands) in cameras )
			if ( camera.IsValid() ) camera.RemoveCommandList( commands );
		cameras.Clear();
		base.Dispose();
	}
}
