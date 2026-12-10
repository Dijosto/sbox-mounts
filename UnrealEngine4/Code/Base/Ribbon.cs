using Sandbox;
using System;

namespace UnrealEngine4;

/// <summary>
/// A ribbon emitter of a particle system: a strip left behind whatever carries it, each stretch of it fading
/// through its life as the emitter's particles do.
/// </summary>
[Title( "Unreal Ribbon" ), Category( "Unreal" ), Icon( "gesture" )]
public sealed class Ribbon : Component, Component.ITemporaryEffect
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

	/// <summary>How long the emitter lays ribbon; for ever at nought.</summary>
	[Property] public float Duration { get; set; }

	/// <summary>
	/// Whether it is the trail of something swung: no strip behind its emitter, but one stretched between two
	/// places on the body that swings it, for as long as the swing's animation says.
	/// </summary>
	[Property] public bool Swung { get; set; }

	Material material;
	TrailRenderer trail;
	SkinnedModelRenderer body;
	string nearBone, farBone;
	Vector3 nearOffset, farOffset;
	float swing, age;
	Vector3 last, facing;
	bool faced;

	// How little the middle of a swing moves between frames before its direction is not to be trusted.
	const float Still = 0.25f;

	public bool IsActive => Swung ? body is not null && age < swing + Lifetime : Duration <= 0 || age < Duration + Lifetime;

	/// <summary>
	/// Stretches the trail between two bones of a body, each end a little way off its bone, for a while.
	/// </summary>
	public void Swing( SkinnedModelRenderer swinger, string near, Vector3 nearPlace, string far, Vector3 farPlace, float length )
	{
		body = swinger;
		nearBone = near;
		farBone = far;
		nearOffset = nearPlace;
		farOffset = farPlace;
		swing = length;
		age = 0;
		faced = false;
		Follow();
		last = WorldPosition;
	}

	// The strip's middle rides between the two ends, as wide as they are apart, lying in the plane the swing sweeps.
	bool Follow()
	{
		if ( !body.IsValid() || !body.TryGetBoneTransform( nearBone, out var near ) || !body.TryGetBoneTransform( farBone, out var far ) ) return false;
		var from = near.PointToWorld( nearOffset );
		var to = far.PointToWorld( farOffset );
		var blade = to - from;
		var middle = (from + to) * 0.5f;
		var moved = middle - last;
		if ( trail.IsValid() ) trail.Width = MathF.Max( blade.Length, 0.1f );
		WorldPosition = middle;

		// Which way the strip faces is kept from one point to the next: a blade all but still says nothing of it,
		// and a facing turned over would cross the strip's edges.
		if ( moved.Length < Still || blade.Length < 0.0001f ) return true;
		var flat = Vector3.Cross( blade, moved );
		if ( flat.Length > 0.0001f )
		{
			flat = flat.Normal;
			if ( faced && Vector3.Dot( flat, facing ) < 0 ) flat = -flat;
			facing = flat;
			faced = true;
			WorldRotation = Rotation.LookAt( blade.Normal, flat );
		}
		last = middle;
		return true;
	}

	protected override void OnUpdate()
	{
		age += Time.Delta;
		if ( !trail.IsValid() ) return;
		if ( Swung ) trail.Emitting = body is not null && age < swing && Follow();
		else if ( Duration > 0 && age >= Duration ) trail.Emitting = false;
	}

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
		age = 0;
		if ( Swung )
		{
			trail.Emitting = false;
			trail.Face = SceneLineObject.FaceMode.Normal;
		}
		trail.Texturing = TrailTextureConfig.Default with { Material = material, WorldSpace = TileLength > 0, UnitsPerTexture = TileLength > 0 ? TileLength : 1 };
	}

	protected override void OnDisabled()
	{
		if ( trail.IsValid() ) trail.Destroy();
		trail = null;
		material = null;
	}
}
