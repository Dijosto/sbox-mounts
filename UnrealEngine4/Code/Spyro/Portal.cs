using Sandbox;
using System.Linq;

namespace UnrealEngine4.Spyro;

/// <summary>
/// A way out of a level into another: a portal's arch, a whirlwind home. Whoever walks into it takes everyone
/// to the level it leads to, to arrive there at the portal that leads back.
/// </summary>
[Title( "Spyro Portal" ), Category( "Spyro" ), Icon( "door_front" )]
public sealed class Portal : Component, Component.ITriggerListener
{
	/// <summary>The scene of the level it leads to.</summary>
	[Property] public string Level { get; set; }

	/// <summary>The name of the place in that level to arrive at.</summary>
	[Property] public string Arrival { get; set; }

	/// <summary>Where whoever is on their way through a portal is to arrive, in the level being loaded.</summary>
	internal static string Arriving;

	/// <summary>When someone was last set down where they were bound for: they stand in the way back, and have not walked into it.</summary>
	internal static RealTimeSince Landed = 1000;

	// Someone set down in front of a portal has not walked into it.
	const float Settling = 3;

	TimeSince made;
	bool going;

	protected override void OnStart() => made = 0;

	void ITriggerListener.OnTriggerEnter( Collider other )
	{
		if ( !Networking.IsHost || going || made < Settling || Landed < Settling || string.IsNullOrEmpty( Level ) || !other.GameObject.Tags.Has( "player" ) ) return;
		var options = new SceneLoadOptions();
		if ( !options.SetScene( Level ) ) return;
		going = true;
		Going( Arrival );
		Game.ChangeScene( options );
	}

	[Rpc.Broadcast]
	void Going( string arrival ) => Arriving = arrival;
}

/// <summary>
/// A place to arrive at in a level, by name: where the portal that leads back out stands. A player who came
/// through a portal bound for it is set down here.
/// </summary>
[Title( "Spyro Arrival" ), Category( "Spyro" ), Icon( "flight_land" )]
public sealed class Arrival : Component
{
	/// <summary>The name portals elsewhere know the place by.</summary>
	[Property] public string Place { get; set; }

	// How long a level is given to put its player in before nobody is taken to be coming.
	const float Waiting = 30;

	TimeSince started;

	protected override void OnStart() => started = 0;

	protected override void OnUpdate()
	{
		if ( started > Waiting )
		{
			if ( Portal.Arriving == Place ) Portal.Arriving = null;
			Enabled = false;
			return;
		}
		if ( Portal.Arriving != Place ) return;

		var player = Scene.FindAllWithTag( "player" ).Select( part => part.Root ).FirstOrDefault( root => root.IsValid() && !root.IsProxy && root.Tags.Has( "player" ) );
		if ( !player.IsValid() ) return;

		// Down on the ground under the mark, facing the way the mark does.
		var at = WorldPosition;
		var ground = Scene.Trace.Ray( at + Vector3.Up * 32, at - Vector3.Up * 500 ).IgnoreGameObjectHierarchy( player ).WithoutTags( "player", "npc", "trigger" ).Run();
		if ( ground.Hit && !ground.StartedSolid ) at = ground.HitPosition;
		player.WorldPosition = at + Vector3.Up * 2;
		player.WorldRotation = Rotation.FromYaw( WorldRotation.Yaw() );
		player.Transform.ClearInterpolation();
		if ( player.GetComponent<Rigidbody>() is { } body ) body.Velocity = 0;
		if ( player.GetComponent<PlayerController>() is { } controller ) controller.EyeAngles = new Angles( 0, WorldRotation.Yaw(), 0 );
		Portal.Arriving = null;
		Portal.Landed = 0;
		Enabled = false;
	}
}
