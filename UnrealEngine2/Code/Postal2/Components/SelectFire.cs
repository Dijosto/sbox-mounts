using Sandbox;

namespace UnrealEngine2.Postal2.Weapons;

public class SelectFire : Firearm
{
	[Property] public bool StartsAutomatic { get; set; }
	[Property] public Vector2 SwitchTimes { get; set; }
	[Property] public Vector2 DrawTimes { get; set; }
	[Property] public Vector2 ShotTimes { get; set; }
	[Property] public Vector2 ReloadTimes { get; set; }
	[Property] public Vector2 SpreadAngles { get; set; }
	[Sync, Change( nameof( OnModeChanged ) )] public bool Switched { get; private set; }
	bool Automatic => StartsAutomatic ^ Switched;
	bool switching;

	public override bool HasSecondaryAmmo() => true;
	public override bool CanSecondaryAttack() => NextPrimaryFire <= 0 && base.CanSecondaryAttack();
	public override bool CanReload() => NextPrimaryFire <= 0 && base.CanReload();
	public override Vector2 CurrentSpread => Vector2.One * (Automatic ? SpreadAngles.y : SpreadAngles.x) * SpreadScale;

	public override void SecondaryAttack()
	{
		SetNextFire( Automatic ? SwitchTimes.y : SwitchTimes.x );
		switching = true;
		WeaponModel?.Renderer?.Animation.Parameters.TryTrigger( "b_switch" );
	}

	protected override void Think()
	{
		base.Think();
		if ( !switching || NextPrimaryFire > 0 ) return;
		switching = false;
		Switched = !Switched;
	}

	protected override void OnHolstered()
	{
		switching = false;
		base.OnHolstered();
	}

	void OnModeChanged( bool before, bool after ) => ApplyMode();

	protected override void CreateViewModel()
	{
		base.CreateViewModel();
		ApplyMode();
	}

	internal void ApplyMode()
	{
		PrimaryAutomatic = Automatic;
		DeployTime = Automatic ? DrawTimes.y : DrawTimes.x;
		PrimaryDelay = Automatic ? ShotTimes.y : ShotTimes.x;
		ReloadTime = Automatic ? ReloadTimes.y : ReloadTimes.x;
		WeaponModel?.Renderer?.Animation.Parameters.TrySet( "automatic", Automatic );
	}
}
