using Sandbox;
using System;
using System.Collections.Generic;
using System.Linq;

namespace UnrealEngine4.Spyro;

/// <summary>
/// A whirlwind: a column of air that carries whoever steps into it up to its top, and lets them go there to
/// glide off. Stepping back in from outside is carried up again.
/// </summary>
[Title( "Spyro Whirlwind" ), Category( "Spyro" ), Icon( "cyclone" )]
public sealed class Whirlwind : Component
{
	/// <summary>How far up it carries, from where it stands.</summary>
	[Property] public float Height { get; set; } = 120;

	/// <summary>How far out from its middle it reaches.</summary>
	[Property] public float Radius { get; set; } = 24;

	/// <summary>How long the way up takes, in seconds.</summary>
	[Property] public float Duration { get; set; } = 1;

	// How far under its foot and over its top someone still counts as in it.
	const float Under = 16, Over = 48;

	// Those it has carried to the top and let go, until they leave it.
	readonly HashSet<GameObject> carried = [];

	protected override void OnFixedUpdate()
	{
		carried.RemoveWhere( gone => !gone.IsValid() );
		foreach ( var player in Scene.FindAllWithTag( "player" ).Select( part => part.Root ).Distinct() )
		{
			// Each player's own machine moves that player.
			if ( !player.IsValid() || player.IsProxy ) continue;
			var from = player.WorldPosition - WorldPosition;

			// In it as soon as their body touches the column, as the game's own overlap has it.
			var controller = player.GetComponent<PlayerController>();
			float reach = Radius + (controller.IsValid() ? controller.BodyRadius : 0);
			if ( from.WithZ( 0 ).Length > reach || from.z < -Under || from.z > Height + Over )
			{
				carried.Remove( player );
				continue;
			}
			if ( carried.Contains( player ) ) continue;
			if ( from.z >= Height )
			{
				carried.Add( player );
				continue;
			}

			float rise = Height / MathF.Max( Duration, 0.1f );
			controller?.PreventGrounding( 0.2f );
			var body = controller.IsValid() ? controller.Body : player.GetComponent<Rigidbody>();
			if ( body.IsValid() ) body.Velocity = body.Velocity.WithZ( rise );
			else player.WorldPosition += Vector3.Up * rise * Time.Delta;
		}
	}
}
