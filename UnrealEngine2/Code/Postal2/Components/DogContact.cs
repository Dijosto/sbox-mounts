using Sandbox;

namespace UnrealEngine2.Postal2.Npcs;

public sealed class DogContact : Component, Component.ICollisionListener
{
	void ICollisionListener.OnCollisionStart( Collision collision )
	{
		if ( !Networking.IsHost || collision.Other.IsTrigger ) return;
		var dog = GetComponent<MountedPawn>();
		if ( !dog.IsValid() || dog.Health <= 0 ) return;
		dog.PounceContact( collision.Other.GameObject, collision.Contact.Point );
		if ( collision.Other.GameObject.GetComponentInParent<DeadBodyMarker>() is { } body )
			dog.ReactToKickedBody( body.Kicker );
		else if ( collision.Other.GameObject.GetComponentInParent<PlayerController>() is { } player )
			dog.DogBumped( player.GameObject, player.BodyHeight );
		else if ( collision.Other.GameObject.GetComponentInParent<MountedPawn>() is { Animal: false, Health: > 0 } person && person.GetComponent<Collider>() is { } hull )
			dog.DogBumped( person.GameObject, hull.GetWorldBounds().Size.z );
	}
}
