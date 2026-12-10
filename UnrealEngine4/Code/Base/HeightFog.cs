using Sandbox;
using System;

namespace UnrealEngine4;

/// <summary>
/// Unreal's height fog: thickest at the height it is set at and thinning upward, halved each time the eye
/// climbs as far as its falloff says. Seen from the eye's height it is fog of one thickness, set here each frame.
/// </summary>
[Title( "Unreal Height Fog" ), Category( "Unreal" ), Icon( "foggy" )]
public sealed class HeightFog : Component
{
	[Property] public Fog Fog { get; set; }

	/// <summary>How thick the fog is at its own height: the halvings of light a unit of distance through it costs.</summary>
	[Property] public float Density { get; set; }

	/// <summary>How many times the fog halves for each unit of height above it.</summary>
	[Property] public float Falloff { get; set; }

	protected override void OnPreRender()
	{
		if ( !Fog.IsValid() || Scene.Camera is not { } camera ) return;

		// Below its own height Unreal's fog goes on thickening; past a point that is only a wall of colour.
		float climbed = Math.Clamp( (camera.WorldPosition.z - WorldPosition.z) * Falloff, -4, 40 );
		float thick = Density * MathF.Pow( 2, -climbed );

		// The engine's fog is set by the distance over which all but a third of the light is lost.
		Fog.AttenuationDistance = 1 / MathF.Max( thick * MathF.Log( 2 ), 1e-9f );
	}
}
