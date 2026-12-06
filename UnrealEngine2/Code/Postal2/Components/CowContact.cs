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
		var actor = other.GetComponentInParent<BaseNpc>()?.GameObject ?? other.GetComponentInParent<PlayerController>()?.GameObject;
		if ( actor is null && other.Tags.Has( "projectile" ) ) actor = other;
		if ( !actor.IsValid() || actor.Tags.Has( "postal2_awcow" ) ) return;
		if ( IgnoresMilkBucket && actor.GetComponentInChildren<BaseInventoryComponent>()?.ActiveItem is Weapons.Bucket ) return;
		var offset = (actor.WorldPosition - WorldPosition).WithZ( 0 ).Normal;
		if ( Vector3.Dot( WorldRotation.Forward, offset ) < -0.5f ) GetComponent<MountedPawn>().KickBehind( this );
	}
}
