using Sandbox;
using Sandbox.Npcs;

namespace UnrealEngine2.Postal2.Npcs;

public sealed class CowContact : Component, Component.ICollisionListener
{
	[Property] public bool IgnoresMilkBucket { get; set; }
	[Property] public float Duration { get; set; }

	void ICollisionListener.OnCollisionStart( Collision collision )
	{
		if ( !Networking.IsHost || collision.Other.IsTrigger ) return;
		var other = collision.Other.GameObject;
		var npc = other.GetComponentInParent<BaseNpc>();
		var player = other.GetComponentInParent<PlayerController>();
		var actor = npc?.GameObject ?? player?.GameObject;
		if ( actor is null && other.Tags.Has( "projectile" ) ) actor = other;
		if ( !actor.IsValid() ) return;
		if ( IgnoresMilkBucket && actor.GetComponentInChildren<BaseInventoryComponent>()?.ActiveItem is Weapons.Bucket ) return;
		var offset = (actor.WorldPosition - WorldPosition).WithZ( 0 ).Normal;
		var cow = GetComponent<MountedPawn>();
		if ( !actor.Tags.Has( "postal2_awcow" ) && Vector3.Dot( WorldRotation.Forward, offset ) < -0.5f )
		{
			cow.KickBehind( this );
			return;
		}

		// The controller keeps the requested velocity even when the collision stops the player.
		bool running = player.IsValid() ? Running( player.WishVelocity, player.WalkSpeed, player.RunSpeed )
			: npc?.Movement is { } move && Running( BaseNpc.GetVelocity( actor ), move.WalkSpeed, move.RunSpeed );
		if ( running ) cow.StartleWhileWalking();
	}

	static bool Running( Vector3 velocity, float walk, float run ) =>
		run > walk && velocity.WithZ( 0 ).Length > (walk + run) * 0.5f;
}
