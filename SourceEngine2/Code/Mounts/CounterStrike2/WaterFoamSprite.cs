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
	[Property] public float RadiusScale { get; set; } = 1;
	[Property] public bool Modulate { get; set; }
	[Property] public bool ScreenAligned { get; set; }
	[Property] public bool TestDepth { get; set; }
	[Property] public float Overbright { get; set; } = 1;

	struct SpriteVertex( Vector3 position, Vector4 uv, Color32 tint )
	{
		[VertexLayout.Position] public Vector3 Position = position;
		[VertexLayout.Color] public Color32 Color = tint;
		[VertexLayout.TexCoord] public Vector4 TexCoord = uv;
	}

	GpuBuffer<SpriteVertex> buffer;
	SpriteVertex[] vertices;
	Texture texture, alphaTexture;
	int count;

	internal static bool TryConfigure( Dictionary<string, object> renderer, out Action<GameObject> configure )
	{
		configure = null;
		var orientation = renderer.GetValueOrDefault( "m_nOrientationType" );
		if ( orientation is not (null or "PARTICLE_ORIENTATION_SCREEN_ALIGNED" or "PARTICLE_ORIENTATION_WORLD_Z_ALIGNED")
			|| renderer.GetValueOrDefault( "_class" ) is not "C_OP_RenderSprites"
			|| renderer.GetValueOrDefault( "m_bOnlyRenderInEffectsWaterPass" ) is not true
			|| renderer.GetValueOrDefault( "m_vecTexturesInput" ) is not object[] { Length: 1 or 2 } layers
			|| layers[0] is not Dictionary<string, object> first
			|| renderer.GetValueOrDefault( "m_vecColorScale" ) is not Dictionary<string, object> color
			|| color.GetValueOrDefault( "m_nType" ) is not "PVEC_TYPE_LITERAL_COLOR"
			|| color.GetValueOrDefault( "m_LiteralColor" ) is not Array { Length: 3 } rgb
			|| !SourceEngine2.ParticleLiteral.Scalar( renderer.GetValueOrDefault( "m_flAlphaScale" ) ?? 1, out var alpha )
			|| !SourceEngine2.ParticleLiteral.Scalar( renderer.GetValueOrDefault( "m_flRadiusScale" ) ?? 1, out var radius )
			|| !SourceEngine2.ParticleLiteral.Scalar( renderer.GetValueOrDefault( "m_flOverbrightFactor" ) ?? 1, out var overbright ) ) return false;

		string texture;
		if ( first.Count == 0 && layers.Length == 1 ) texture = "materials/particle/base_sprite.vtex";
		else if ( (first.Count == 1 || first.Count == 2 && first.GetValueOrDefault( "m_nTextureBlendMode" ) is "SPRITECARD_TEXTURE_BLEND_REPLACE")
			&& first.GetValueOrDefault( "m_hTexture" ) is string path ) texture = path;
		else return false;

		var blend = renderer.GetValueOrDefault( "m_nOutputBlendMode" );
		bool modulate = blend is "PARTICLE_OUTPUT_BLEND_MODE_MOD2X";
		if ( !modulate && blend is not "PARTICLE_OUTPUT_BLEND_MODE_ADD" ) return false;
		string layer = null;
		if ( layers.Length == 2 )
		{
			if ( layers[1] is not Dictionary<string, object> second ) return false;
			if ( second.GetValueOrDefault( "m_bEnabled" ) is not false )
			{
				if ( modulate || second.Count != 3 || second.GetValueOrDefault( "m_nTextureBlendMode" ) is not "SPRITECARD_TEXTURE_BLEND_ADD"
					|| second.GetValueOrDefault( "m_nTextureChannels" ) is not "SPRITECARD_TEXTURE_CHANNEL_MIX_A"
					|| second.GetValueOrDefault( "m_hTexture" ) is not string path ) return false;
				layer = $"mount://cs2/{path}";
			}
		}

		var tint = new Color32( Convert.ToByte( rgb.GetValue( 0 ) ), Convert.ToByte( rgb.GetValue( 1 ) ), Convert.ToByte( rgb.GetValue( 2 ) ), 255 );
		configure = go =>
		{
			var sprite = go.AddComponent<WaterFoamSprite>();
			sprite.SpriteTexture = $"mount://cs2/{texture}";
			sprite.AlphaLayer = layer;
			sprite.RadiusScale = radius;
			sprite.Modulate = modulate;
			sprite.TestDepth = renderer.GetValueOrDefault( "m_bDisableZBuffering" ) is not true;
			sprite.Overbright = overbright;
			sprite.ScreenAligned = orientation is not "PARTICLE_ORIENTATION_WORLD_Z_ALIGNED";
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
			vertices = new SpriteVertex[Math.Max( count, (vertices?.Length ?? 0) * 2 )];
			buffer = new( vertices.Length, GpuBuffer.UsageFlags.Vertex );
		}
		texture ??= Texture.Load( SpriteTexture, false );
		if ( AlphaLayer is not null ) alphaTexture ??= Texture.Load( AlphaLayer, false );
		int index = 0;
		foreach ( var particle in Effect.Particles )
		{
			var (sin, cos) = MathF.SinCos( particle.Angles.roll * MathF.PI / 180 );
			var x = new Vector3( cos, sin, 0 ) * (particle.Size.x * RadiusScale);
			if ( particle.Angles.yaw == 180 ) x = -x;
			var y = new Vector3( -sin, cos, 0 ) * (particle.Size.y * RadiusScale);
			var corner = -(x + y) * 0.5f;
			var tint = (particle.Color * Tint).WithAlpha( Math.Clamp( particle.Alpha * AlphaScale, 0, 1 ) ).ToColor32();
			vertices[index] = CardVertex( particle.Position, corner, 0, 0, tint );
			vertices[index+1] = CardVertex( particle.Position, corner + x, 1, 0, tint );
			vertices[index+2] = CardVertex( particle.Position, corner + y, 0, 1, tint );
			vertices[index+3] = vertices[index+1];
			vertices[index+4] = CardVertex( particle.Position, corner + x + y, 1, 1, tint );
			vertices[index+5] = vertices[index+2];
			index += 6;
		}
		buffer.SetData( vertices.AsSpan( 0, count ) );
	}

	SpriteVertex CardVertex( Vector3 position, Vector3 offset, float u, float v, Color32 tint ) => ScreenAligned
		? new( position, new Vector4( u, v, offset.x, -offset.y ), tint )
		: new( position + offset, new Vector4( u, v, 0, 0 ), tint );

	internal void Draw( CommandList commands, Material material )
	{
		if ( count == 0 ) return;
		commands.Attributes.Set( "SpriteTexture", texture );
		commands.Attributes.Set( "WaterSpriteTestDepth", TestDepth );
		commands.Attributes.Set( "WaterSpriteOverbright", Overbright );
		if ( !Modulate )
		{
			commands.Attributes.Set( "SpriteAlphaLayer", alphaTexture ?? Texture.White );
			commands.Attributes.Set( "SpriteAlphaLayerWeight", alphaTexture is null ? 0f : 1f );
		}
		commands.Draw( buffer, material, 0, count );
	}

	protected override void OnEnabled() => Scene.GetSystem<WaterFoamSystem>().Sprites.Add( this );

	protected override void OnDisabled()
	{
		Scene.GetSystem<WaterFoamSystem>().Sprites.Remove( this );
		buffer?.Dispose();
		buffer = null;
		texture = alphaTexture = null;
		vertices = null;
		count = 0;
	}
}
