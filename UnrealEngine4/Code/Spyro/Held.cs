using Sandbox;

namespace UnrealEngine4.Spyro;

/// <summary>
/// Something an enemy holds: a staff, a lance, a shield, a barrel. It stays on the bone it is held by, where and
/// turned as its holder's blueprint sets it there.
/// </summary>
public sealed class Held : Component
{
	/// <summary>The body whose bone holds it.</summary>
	[Property] public SkinnedModelRenderer Body { get; set; }

	/// <summary>The bone it is held by.</summary>
	[Property] public string Bone { get; set; }

	/// <summary>Where on the bone it sits, how it is turned there, and its size beside the body's.</summary>
	[Property] public Vector3 Place { get; set; }
	[Property] public Rotation Turn { get; set; } = Rotation.Identity;
	[Property] public Vector3 Size { get; set; } = Vector3.One;

	protected override void OnPreRender()
	{
		if ( !Body.IsValid() || !Body.TryGetBoneTransform( Bone, out var bone ) ) return;
		WorldTransform = new Transform( bone.PointToWorld( Place ), bone.Rotation * Turn, bone.Scale * Size );
	}
}
