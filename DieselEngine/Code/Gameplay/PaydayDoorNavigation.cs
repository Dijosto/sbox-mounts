using Sandbox.Npcs.Layers;
using NativeDoor = Sandbox.Mapping.Door;

namespace Diesel;

/// <summary>
/// Opens doors encountered along the NPC's route. Mounted doors opt into the
/// shared IPressable contract with "npc_door": a BaseNpc source requests opening,
/// never toggling. Ordinary buttons and other pressables are not candidates.
/// </summary>
[Hide]
public sealed class PaydayDoorNavigation : NavigationLayer
{
	[Property] public bool OpensDoors { get; set; } = true;
	TimeUntil nextDoorCheck;

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( !Networking.IsHost || !OpensDoors || !Npc.IsValid() || !Npc.Active || Npc.Health <= 0
			|| !Agent.IsValid() || !Agent.IsNavigating || IsTraversingLink || Npc.IsAirborne || nextDoorCheck > 0 ) return;
		var velocity = Agent.WishVelocity.WithZ( 0 );
		if ( velocity.IsNearlyZero() ) return;
		nextDoorCheck = .2f;
		var center = WorldPosition + Vector3.Up * (Agent.Height * .5f);
		var hit = Scene.Trace.Ray( center, center + velocity.Normal * (Agent.Radius + 32) )
			.Radius( Math.Max( 1, Agent.Radius * .5f ) )
			.IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger" ).Run();
		for ( var target = hit.GameObject; target.IsValid(); target = target.Parent )
		{
			if ( target.GetComponent<NativeDoor>() is { } native )
			{
				if ( native.IsUsable && !native.IsLocked && native.State != NativeDoor.DoorState.Open )
				{
					native.Open( Npc.GameObject );
					HoldMovement( .15f );
				}
				return;
			}
			if ( !target.Tags.Has( "npc_door" ) ) continue;
			var pressable = target.GetComponent<IPressable>();
			var request = new IPressable.Event( Npc );
			if ( pressable is not null && pressable.CanPress( request ) && pressable.Press( request ) )
				HoldMovement( .15f );
			return;
		}
	}
}
