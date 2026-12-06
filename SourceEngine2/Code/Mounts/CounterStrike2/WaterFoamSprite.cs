using Sandbox;
using Sandbox.Rendering;
using System;
using System.Collections.Generic;

namespace CounterStrike2;

[Hide]
public sealed class WaterFoamSprite : Component
{
	[RequireComponent] public ParticleEffect Effect { get; set; }
	[Property] public string SpriteTexture { get; set; }
	[Property] public string AlphaLayer { get; set; }
	[Property] public Color Tint { get; set; }
	[Property] public float AlphaScale { get; set; }

	GpuBuffer<Vertex> buffer;
	Vertex[] vertices;
	RenderAttributes attributes;
	int count;

	internal static bool TryConfigure( Dictionary<string, object> renderer, out Action<GameObject> configure )
	{
		configure = null;
		if ( renderer.GetValueOrDefault( "m_nOrientationType" ) is not "PARTICLE_ORIENTATION_WORLD_Z_ALIGNED"
			|| renderer.GetValueOrDefault( "m_nOutputBlendMode" ) is not "PARTICLE_OUTPUT_BLEND_MODE_ADD"
			|| renderer.GetValueOrDefault( "m_bDisableZBuffering" ) is not true
			|| renderer.GetValueOrDefault( "m_vecTexturesInput" ) is not object[] { Length: 2 } layers
			|| layers[0] is not Dictionary<string, object> first || layers[1] is not Dictionary<string, object> second
			|| first.Count != 2 || second.Count != 3
			|| first.GetValueOrDefault( "m_nTextureBlendMode" ) is not "SPRITECARD_TEXTURE_BLEND_REPLACE"
			|| second.GetValueOrDefault( "m_nTextureBlendMode" ) is not "SPRITECARD_TEXTURE_BLEND_ADD"
			|| second.GetValueOrDefault( "m_nTextureChannels" ) is not "SPRITECARD_TEXTURE_CHANNEL_MIX_A"
			|| first.GetValueOrDefault( "m_hTexture" ) is not string texture || second.GetValueOrDefault( "m_hTexture" ) is not string layer
			|| renderer.GetValueOrDefault( "m_vecColorScale" ) is not Dictionary<string, object> color
			|| color.GetValueOrDefault( "m_nType" ) is not "PVEC_TYPE_LITERAL_COLOR"
			|| color.GetValueOrDefault( "m_LiteralColor" ) is not Array { Length: 3 } rgb
			|| !SourceEngine2.ParticleLiteral.Scalar( renderer.GetValueOrDefault( "m_flAlphaScale" ) ?? 1, out var alpha ) ) return false;

		var tint = new Color32( Convert.ToByte( rgb.GetValue( 0 ) ), Convert.ToByte( rgb.GetValue( 1 ) ), Convert.ToByte( rgb.GetValue( 2 ) ), 255 );
		configure = go =>
		{
			var sprite = go.AddComponent<WaterFoamSprite>();
			sprite.SpriteTexture = $"mount://cs2/{texture}";
			sprite.AlphaLayer = $"mount://cs2/{layer}";
			sprite.Tint = tint;
			sprite.AlphaScale = alpha;
		};
		return true;
	}

	internal void Prepare()
	{
		count = Effect.Particles.Count * 6;
		if ( count == 0 ) return;
		if ( buffer is null || vertices.Length < count )
		{
			buffer?.Dispose();
			vertices = new Vertex[Math.Max( count, (vertices?.Length ?? 0) * 2 )];
			buffer = new( vertices.Length, GpuBuffer.UsageFlags.Vertex );
		}
		if ( attributes is null )
		{
			attributes = new();
			attributes.Set( "SpriteTexture", Texture.Load( SpriteTexture, false ) );
			attributes.Set( "SpriteAlphaLayer", Texture.Load( AlphaLayer, false ) );
			attributes.Set( "SpriteAlphaLayerWeight", 1f );
		}
		int index = 0;
		foreach ( var particle in Effect.Particles )
		{
			var (sin, cos) = MathF.SinCos( particle.Angles.roll * MathF.PI / 180 );
			var x = new Vector3( cos, sin, 0 ) * particle.Size.x;
			if ( particle.Angles.yaw == 180 ) x = -x;
			var y = new Vector3( -sin, cos, 0 ) * particle.Size.y;
			var origin = particle.Position - (x + y) * 0.5f;
			var tint = (particle.Color * Tint).WithAlpha( Math.Clamp( particle.Alpha * AlphaScale, 0, 1 ) ).ToColor32();
			vertices[index] = new( origin, Vector4.Zero, tint );
			vertices[index+1] = new( origin + x, new Vector4( 1, 0, 0, 0 ), tint );
			vertices[index+2] = new( origin + y, new Vector4( 0, 1, 0, 0 ), tint );
			vertices[index+3] = vertices[index+1];
			vertices[index+4] = new( origin + x + y, new Vector4( 1, 1, 0, 0 ), tint );
			vertices[index+5] = vertices[index+2];
			index += 6;
		}
		buffer.SetData( vertices.AsSpan( 0, count ) );
	}

	internal void Draw( CommandList commands, Material material )
	{
		if ( count > 0 ) commands.Draw( buffer, material, 0, count, attributes );
	}

	protected override void OnEnabled() => Scene.GetSystem<WaterFoamSystem>().Sprites.Add( this );

	protected override void OnDisabled()
	{
		Scene.GetSystem<WaterFoamSystem>().Sprites.Remove( this );
		buffer?.Dispose();
		buffer = null;
		attributes = null;
		vertices = null;
		count = 0;
	}
}
