using Sandbox;
using System.Linq;

namespace UnrealEngine2.Postal2;

public sealed class CatPickup : BaseInventoryItem
{
	[Sync( SyncFlags.FromHost )] public int Count { get; private set; } = 1;

	public override bool ShouldAvoid => true;
	protected override bool OnCanSwitchTo() => false;

	protected override bool OnAdding( BaseInventoryComponent inventory )
	{
		if ( Inventory is not null ) return Inventory != inventory;
		var stack = inventory.Items.OfType<CatPickup>().FirstOrDefault();
		if ( stack is null ) return true;
		stack.Count += Count;
		GameObject.Destroy();
		return false;
	}
}
