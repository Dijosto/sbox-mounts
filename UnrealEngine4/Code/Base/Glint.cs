using Sandbox;
using System;
using System.Collections.Generic;

namespace UnrealEngine4;

/// <summary>
/// A flare that turns to whoever is looking and is only there from far off: what a mesh's far levels of detail
/// draw in place of the mesh, so that a small thing is seen from across a level. It grows by steps with the
/// distance, turns about the line of sight, and comes and goes.
/// </summary>
[Title( "Unreal Glint" ), Category( "Unreal" ), Icon( "flare" )]
public sealed class Glint : Component
{
	/// <summary>Its picture and colour.</summary>
	[Property] public Texture Texture { get; set; }
	[Property] public Color Tint { get; set; } = Color.White;

	/// <summary>How far off each of its sizes begins, nearest first, and how wide it is from there on.</summary>
	[Property] public List<float> Distances { get; set; } = [];
	[Property] public List<float> Sizes { get; set; } = [];

	/// <summary>Turns a second about the line of sight.</summary>
	[Property] public float Spin { get; set; }

	/// <summary>How often a second it comes and goes, how sharply, and the least it dims to.</summary>
	[Property] public float Pulse { get; set; }
	[Property] public float Sharpness { get; set; } = 1;
	[Property] public float Least { get; set; }

	SpriteRenderer sprite;

	protected override void OnEnabled()
	{
		if ( Texture is null || Sprite.FromTexture( Shaped( Texture ) ) is not { } picture ) return;
		var holder = new GameObject( GameObject, true, "Glint" ) { Flags = GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked };
		sprite = holder.AddComponent<SpriteRenderer>();
		sprite.Sprite = picture;
		sprite.Additive = true;
		sprite.Shadows = false;
		sprite.Billboard = SpriteRenderer.BillboardMode.Always;
		sprite.Enabled = false;
	}

	static readonly Dictionary<Texture, Texture> shaped = [];

	/// <summary>
	/// A flare's picture as it is added to what is behind it: its colours only where its alpha says it is. The
	/// picture's own colours run to its edges, where its alpha alone leaves them out.
	/// </summary>
	static Texture Shaped( Texture source )
	{
		lock ( shaped )
		{
			if ( shaped.TryGetValue( source, out var made ) && made.IsValid() ) return made;
			var pixels = source.GetPixels();
			var data = new byte[pixels.Length * 4];
			for ( int i = 0; i < pixels.Length; i++ )
			{
				var pixel = pixels[i];
				data[i * 4] = (byte)(pixel.r * pixel.a / 255);
				data[i * 4 + 1] = (byte)(pixel.g * pixel.a / 255);
				data[i * 4 + 2] = (byte)(pixel.b * pixel.a / 255);
				data[i * 4 + 3] = pixel.a;
			}

			// Its smaller copies are made from the shaped one: the picture's own carry the colours its alpha left out.
			var chain = new List<byte>( data );
			int levels = (int)Math.Log2( Math.Min( source.Width, source.Height ) ) + 1;
			var (above, width, height) = (data, source.Width, source.Height);
			for ( int level = 1; level < levels; level++ )
			{
				var (w, h) = (Math.Max( width / 2, 1 ), Math.Max( height / 2, 1 ));
				var below = new byte[w * h * 4];
				for ( int y = 0; y < h; y++ )
					for ( int x = 0; x < w; x++ )
						for ( int c = 0; c < 4; c++ )
						{
							int x1 = Math.Min( x * 2 + 1, width - 1 ), y1 = Math.Min( y * 2 + 1, height - 1 );
							below[(y * w + x) * 4 + c] = (byte)((above[(y * 2 * width + x * 2) * 4 + c] + above[(y * 2 * width + x1) * 4 + c] + above[(y1 * width + x * 2) * 4 + c] + above[(y1 * width + x1) * 4 + c] + 2) / 4);
						}
				chain.AddRange( below );
				(above, width, height) = (below, w, h);
			}
			return shaped[source] = Texture.Create( source.Width, source.Height, ImageFormat.RGBA8888 ).WithMips( levels ).WithData( chain.ToArray() ).Finish();
		}
	}

	protected override void OnDisabled()
	{
		if ( sprite.IsValid() ) sprite.GameObject.Destroy();
		sprite = null;
	}

	protected override void OnPreRender()
	{
		if ( !sprite.IsValid() || Scene.Camera is not { } camera ) return;
		float distance = (WorldPosition - camera.WorldPosition).Length;
		int step = -1;
		for ( int i = 0; i < Distances.Count && i < Sizes.Count; i++ )
			if ( distance >= Distances[i] ) step = i;
		sprite.Enabled = step >= 0;
		if ( step < 0 ) return;

		// Each has its own moment: a field of them does not blink as one.
		float phase = (WorldPosition.x + WorldPosition.y + WorldPosition.z) * 0.013f;
		float light = Pulse <= 0 ? 1 : Least + (1 - Least) * MathF.Pow( 0.5f + 0.5f * MathF.Sin( (Time.Now * Pulse + phase) * MathF.Tau ), MathF.Max( Sharpness, 0.01f ) );
		sprite.Size = Sizes[step];
		sprite.Color = new Color( Tint.r * light, Tint.g * light, Tint.b * light, 1 );
		// A sprite that faces the camera is turned about the line of sight by its roll.
		sprite.WorldRotation = Rotation.FromRoll( (Time.Now * Spin + phase) * 360 % 360 );
	}
}
