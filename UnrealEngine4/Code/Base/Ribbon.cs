using Sandbox;

namespace UnrealEngine4;

/// <summary>
/// A ribbon emitter of a particle system: a strip left behind whatever carries it, each stretch of it fading
/// through its life as the emitter's particles do.
/// </summary>
[Title( "Unreal Ribbon" ), Category( "Unreal" ), Icon( "gesture" )]
public sealed class Ribbon : Component
{
	/// <summary>How long a stretch of the ribbon lasts, and how far apart its points are laid.</summary>
	[Property] public float Lifetime { get; set; } = 1;
	[Property] public float Spacing { get; set; } = 8;
	[Property] public int Most { get; set; } = 64;

	/// <summary>How wide it is, and its colour from its newest stretch to its oldest.</summary>
	[Property] public float Width { get; set; } = 5;
	[Property] public Gradient Tint { get; set; } = global::Color.White;

	/// <summary>Its picture, laid along it once every so far, and whether it adds its light to what is behind.</summary>
	[Property] public Texture Texture { get; set; }
	[Property] public float TileLength { get; set; }
	[Property] public bool Additive { get; set; }

	Material material;
	TrailRenderer trail;

	protected override void OnEnabled()
	{
		material = Material.Load( "materials/default/default_line.vmat" )?.CreateCopy();
		if ( material is not null && Texture.IsValid() ) material.Set( "g_tColor", Texture );

		trail = AddComponent<TrailRenderer>();
		trail.Flags |= ComponentFlags.NotSaved | ComponentFlags.NotCloned;
		trail.LifeTime = Lifetime;
		trail.PointDistance = Spacing;
		trail.MaxPoints = Most;
		trail.Width = Width;
		trail.Color = Tint;
		trail.Opaque = false;
		trail.BlendMode = Additive ? BlendMode.Lighten : BlendMode.Normal;
		trail.Texturing = TrailTextureConfig.Default with { Material = material, WorldSpace = TileLength > 0, UnitsPerTexture = TileLength > 0 ? TileLength : 1 };
	}

	protected override void OnDisabled()
	{
		if ( trail.IsValid() ) trail.Destroy();
		trail = null;
		material = null;
	}
}
