namespace Doom;

public sealed class KeyPickup : Component, Component.ITriggerListener
{
	[Property] public KeyColor Color { get; set; }
	[Property] public SoundEvent PickupSound { get; set; }

	void ITriggerListener.OnTriggerEnter( Collider other )
	{
		if ( !Networking.IsHost || !other.IsValid() || GameObject.IsDestroyed ) return;
		var player = other.GetComponentInParent<PlayerController>();
		if ( !player.IsValid() || !player.GameObject.GetOrAddComponent<KeyRing>().Collect( Color ) ) return;

		if ( PickupSound is not null ) MapAudio.Play( PickupSound, WorldPosition );
		if ( !Networking.IsActive ) GameObject.Destroy();
	}
}

public sealed class KeyRing : Component
{
	[Sync( SyncFlags.FromHost )] private int Colors { get; set; }

	internal bool Has( KeyColor color ) => (Colors & (1 << (int)color)) != 0;

	internal bool Collect( KeyColor color )
	{
		if ( color == KeyColor.None || Has( color ) ) return false;
		Colors |= 1 << (int)color;
		return true;
	}
}
