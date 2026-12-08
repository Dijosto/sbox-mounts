using Sandbox.Npcs;

namespace Doom;

public sealed class MonsterRifle : MonsterAttack
{
	public override void PrimaryAttack()
	{
		if ( Holder is Soldier soldier ) soldier.StartAttack( this );
	}


}

public class Soldier : Monster
{
	internal static bool IsSoldier( int id ) => id is 3004 or 9 or 65 or 84;
	[Property] public int FireFrameTics { get; set; }
	[Sync( SyncFlags.FromHost )] private TimeUntil FiringUntil { get; set; }

	[Sync( SyncFlags.FromHost )] private bool AlternateFlash { get; set; }

	internal virtual void StartAttack( MonsterRifle rifle )
	{
		AlternateFlash = FireFrameTics == 4 && FiringUntil > 0 && !AlternateFlash;
		FiringUntil = 2 * FireFrameTics / 35f;
		rifle.Fire();
	}

	internal override int Frame( int tic, bool moving )
	{
		if ( PainUntil > 0 ) return 6;
		if ( FiringUntil > 0 ) return !AlternateFlash && FiringUntil > FireFrameTics / 35f ? 5 : 4;
		return moving ? tic / 8 % 4 : tic / 10 % 2;
	}

	[Property] public string DropPath { get; set; }

	protected override void DropItem()
	{
		if ( DropPath is null || PrefabFile.Load( DropPath ) is not { } prefab ) return;
		var drop = GameObject.Clone( prefab, WorldTransform );
		if ( !drop.IsValid() ) return;
		if ( drop.GetComponent<AmmoPickup>() is { } ammo ) ammo.Amount /= 2;
		if ( drop.GetComponent<Weapon>() is { } weapon ) weapon.PickupAmmo /= 2;
		if ( Networking.IsActive ) drop.NetworkSpawn();
	}
}
