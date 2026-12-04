namespace Doom;

/// <summary>
/// A key card or skull key. Touching it puts a copy in the player's inventory, where locked doors and
/// switches look for it. The key itself stays put, as in co-op (P_TouchSpecialThing), so a player
/// who dies and loses theirs can pick it up again. Never equipped.
/// </summary>
[Title( "Doom Keycard" )]
[Category( "Doom" )]
[Icon( "key" )]
public sealed class DoomKeycard : BaseInventoryItem, Component.ITriggerListener
{
	[Property] public DoomKey Key { get; set; }
	[Property] public SoundEvent PickupSound { get; set; }

	/// <summary>The key a thing type gives, or None.</summary>
	public static DoomKey KeyFor( int thingType ) => thingType switch
	{
		5 or 40 => DoomKey.Blue,
		6 or 39 => DoomKey.Yellow,
		13 or 38 => DoomKey.Red,
		_ => DoomKey.None
	};

	/// <summary>Does <paramref name="holder"/> carry a card or skull key of this colour?</summary>
	public static bool Has( GameObject holder, DoomKey key )
	{
		if ( key == DoomKey.None ) return true;
		return InventoryOf( holder )?.Items.OfType<DoomKeycard>().Any( k => k.Key == key ) ?? false;
	}

	private static BaseInventoryComponent InventoryOf( GameObject holder )
	{
		if ( !holder.IsValid() ) return null;
		var player = holder.GetComponentInParent<PlayerController>( true );
		var root = player.IsValid() ? player.GameObject : holder;
		return root.GetComponentInChildren<BaseInventoryComponent>( true );
	}

	public override bool ShouldAvoid => true;

	protected override bool OnCanSwitchTo() => false;

	protected override bool OnAdding( BaseInventoryComponent inventory )
		=> !inventory.Items.OfType<DoomKeycard>().Any( k => k != this && k.Key == Key && k.DisplayName == DisplayName );

	protected override void OnAdded( BaseInventoryComponent inventory )
	{
		if ( PickupSound is not null )
			Sound.Play( PickupSound, inventory.WorldPosition );
	}

	void ITriggerListener.OnTriggerEnter( Collider other )
	{
		if ( !Networking.IsHost || Inventory is not null ) return;
		if ( !other.IsValid() || other.GetComponentInParent<PlayerController>( true ) is not { } player ) return;

		var inventory = InventoryOf( player.GameObject );
		if ( inventory.IsValid() && CanPickup( inventory ) && OnAdding( inventory ) )
			inventory.Pickup( GameObject );
	}
}
