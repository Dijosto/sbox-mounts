using Sandbox;
using System;

namespace Unity.BloonsTD6;

/// <summary>
/// Turns one of the game's pictures made of effects to whoever looks at it, as the game turns them to its camera:
/// the picture's up is the view's up, rolled as far as it is told.
/// </summary>
[Title( "Face View" ), Category( "Bloons TD 6" ), Icon( "visibility" )]
public sealed class FaceView : Component
{
	/// <summary>
	/// How far it is rolled about the way it is looked at, in degrees.
	/// </summary>
	public Func<float> Roll { get; set; }

	protected override void OnPreRender()
	{
		if ( !Scene.Camera.IsValid() ) return;
		WorldRotation = Scene.Camera.WorldRotation * Rotation.FromAxis( Vector3.Forward, -(Roll?.Invoke() ?? 0) );
	}
}
