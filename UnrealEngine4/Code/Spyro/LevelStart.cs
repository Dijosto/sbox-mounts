using Sandbox;
using System.Linq;

namespace UnrealEngine4.Spyro;

/// <summary>
/// Where a level begins. The game marks the spot its dragon flies in at, some way up in the air; this sets the
/// start down on the ground beneath it once the level's ground is there to be found.
/// </summary>
[Title( "Spyro Level Start" ), Category( "Spyro" ), Icon( "flight_land" )]
public sealed class LevelStart : Component
{
	TimeSince started;

	// The ways ground is looked for, from the way the start faces round to behind it.
	static readonly float[] Turns = [0, 30, -30, 60, -60, 90, -90, 135, -135, 180];

	SceneTraceResult Below( Vector3 from ) => Scene.Trace.Ray( from + Vector3.Up * 16, from - Vector3.Up * 1500 ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "player", "npc", "trigger" ).Run();

	// Where the game marked the start, and whether the ground for it has been found.
	Vector3 marked;
	bool settled;

	// How long a player put in at the mark, over open air, is waited for.
	const float Waiting = 30;

	protected override void OnStart()
	{
		started = 0;
		marked = WorldPosition;
	}

	protected override void OnFixedUpdate()
	{
		if ( IsProxy )
		{
			Enabled = false;
			return;
		}

		if ( !settled )
		{
			// Straight down first; a dragon that flies in over open air is set down where the ground it is
			// headed for begins, a little way in from its edge.
			SceneTraceResult ground = default;
			for ( int out_ = 0; out_ <= 500 && !ground.Hit; out_ += 25 )
			{
				foreach ( float turn in Turns )
				{
					var way = (WorldRotation * Rotation.FromYaw( turn )).Forward.WithZ( 0 ).Normal;
					ground = Below( marked + way * out_ );
					if ( !ground.Hit ) continue;
					if ( out_ > 0 && Below( marked + way * (out_ + 40) ) is { Hit: true } inner ) ground = inner;
					break;
				}
			}
			if ( ground.Hit && !ground.StartedSolid ) WorldPosition = ground.HitPosition;
			settled = ground.Hit;
			if ( !settled && started > 5 ) Enabled = false;
			return;
		}

		// A start with ground beneath it needs no more: whoever is put in at it lands there.
		if ( WorldPosition.WithZ( 0 ).Distance( marked.WithZ( 0 ) ) < 20 || started > Waiting )
		{
			Enabled = false;
			return;
		}

		// One put in at the mark before the ground was found is falling past it: they are set down with the start.
		var player = Scene.FindAllWithTag( "player" ).Select( part => part.Root ).FirstOrDefault( root => root.IsValid() && !root.IsProxy && root.Tags.Has( "player" ) );
		if ( !player.IsValid() || player.WorldPosition.WithZ( 0 ).Distance( marked.WithZ( 0 ) ) > 40 ) return;
		player.WorldPosition = WorldPosition + Vector3.Up * 2;
		player.Transform.ClearInterpolation();
		if ( player.GetComponent<Rigidbody>() is { } body ) body.Velocity = 0;
		Enabled = false;
	}
}
