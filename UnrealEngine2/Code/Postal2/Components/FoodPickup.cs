using Sandbox;

namespace UnrealEngine2.Postal2;

public sealed class FoodPickup : BaseInventoryItem, Component.ICollisionListener
{
	[Property] public float NoticeRadius { get; set; }
	[Property] public bool CanBeKicked { get; set; }
	internal bool Tainted { get; set; }
	GameObject thrower;

	protected override bool OnDrop()
	{
		var owner = Inventory?.GameObject;
		var player = owner?.GetComponent<PlayerController>();
		if ( player.IsValid() ) WorldRotation = player.EyeTransform.Rotation;
		if ( !base.OnDrop() ) return false;
		CanBeKicked = true;
		thrower = player.IsValid() || owner?.GetComponent<Sandbox.Npcs.BaseNpc>().IsValid() == true ? owner : null;
		if ( player.IsValid() ) WorldPosition = player.EyeTransform.Position + player.EyeTransform.Rotation.Forward * player.BodyRadius;
		return true;
	}

	protected override void OnAdded( BaseInventoryComponent inventory ) => thrower = null;

	void ICollisionListener.OnCollisionStart( Collision collision ) => Npcs.MountedPawn.OnPickupCollision( this, collision, ref thrower );
}
