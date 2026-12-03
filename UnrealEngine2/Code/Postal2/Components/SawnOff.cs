using Sandbox;

namespace UnrealEngine2.Postal2.Weapons;

public sealed class SawnOff : Firearm
{
	[Property] public int ShellsPerShot { get; set; }
	bool needsReload;

	public override bool HasPrimaryAmmo() => Ammo1 >= ShellsPerShot;
	public override bool CanPrimaryAttack() => !needsReload && base.CanPrimaryAttack();
	public override bool CanSecondaryAttack() => false;

	public override void PrimaryAttack()
	{
		if ( !TakePrimaryAmmo( ShellsPerShot ) ) return;
		SetFireAnimationSpeed();
		FireVolley( Ballistics.Pellets, CatAttached );
		if ( CatAttached ) FireCatShot( !HasPrimaryAmmo() );
		needsReload = HasPrimaryAmmo();
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( !needsReload || NextPrimaryFire > 0 ) return;
		needsReload = false;
		SetNextPrimaryFire( ReloadTime );
		PlayReload();
	}

	[Rpc.Broadcast( NetFlags.OwnerOnly )]
	void PlayReload() => OnReloadStarted();

	protected override void OnHolstered()
	{
		needsReload = false;
		base.OnHolstered();
	}
}
