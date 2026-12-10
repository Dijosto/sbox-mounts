using Sandbox;

namespace UnrealEngine4.Spyro;

/// <summary>
/// Where a level begins. The game marks the spot its dragon flies in at, some way up in the air; this sets the
/// start down on the ground beneath it once the level's ground is there to be found.
/// </summary>
[Title( "Spyro Level Start" ), Category( "Spyro" ), Icon( "flight_land" )]
public sealed class LevelStart : Component
{
	TimeSince started;

	protected override void OnStart() => started = 0;

	protected override void OnFixedUpdate()
	{
		if ( IsProxy )
		{
			Enabled = false;
			return;
		}

		var from = WorldPosition;
		var ground = Scene.Trace.Ray( from + Vector3.Up * 16, from - Vector3.Up * 1000 ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "player", "npc", "trigger" ).Run();
		if ( ground.Hit && !ground.StartedSolid ) WorldPosition = ground.HitPosition;
		if ( ground.Hit || started > 5 ) Enabled = false;
	}
}
