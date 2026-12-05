using Sandbox;

namespace Unity.BloonsTD6;

/// <summary>
/// Turns one of the game's pictures to whoever looks at it. The game is seen from above, and draws its bloons
/// as pictures lying under the camera.
/// </summary>
[Title( "Face Camera" ), Category( "Bloons TD 6" ), Icon( "visibility" )]
public sealed class FaceCamera : Component
{
	protected override void OnPreRender()
	{
		if ( !Scene.Camera.IsValid() ) return;
		var toCamera = Scene.Camera.WorldPosition - WorldPosition;
		if ( !toCamera.IsNearZeroLength ) WorldRotation = Rotation.LookAt( toCamera );
	}
}
