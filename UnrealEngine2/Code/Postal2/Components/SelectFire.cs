using Sandbox;

namespace UnrealEngine2.Postal2.Weapons;

public class SelectFire : Firearm
{
	public enum FireMode { Semi, Burst, Auto }
	[Property] public Vector3 SwitchTimes { get; set; }
	[Property] public Vector3 DrawTimes { get; set; }
	[Property] public Vector3 ShotTimes { get; set; }
	[Property] public Vector3 ReloadTimes { get; set; }
	[Property] public Vector3 SpreadAngles { get; set; }
	[Property, Sync, Change( nameof( OnModeChanged ) )] public FireMode Mode { get; set; }
	protected virtual FireMode NextMode => Mode == FireMode.Semi ? FireMode.Auto : FireMode.Semi;
	bool switching;

	public override bool HasSecondaryAmmo() => true;
	public override bool CanSecondaryAttack() => NextPrimaryFire <= 0 && base.CanSecondaryAttack();
	public override bool CanReload() => NextPrimaryFire <= 0 && base.CanReload();
	public override Vector2 CurrentSpread => Vector2.One * SpreadAngles[(int)Mode] * SpreadScale;

	public override void SecondaryAttack()
	{
		SetNextFire( SwitchTimes[(int)Mode] );
		switching = true;
		WeaponModel?.Renderer?.Animation.Parameters.TryTrigger( "b_switch" );
	}

	protected override void Think()
	{
		base.Think();
		if ( !switching || NextPrimaryFire > 0 ) return;
		switching = false;
		Mode = NextMode;
	}

	protected override void OnHolstered()
	{
		switching = false;
		base.OnHolstered();
	}

	void OnModeChanged( FireMode before, FireMode after ) => ApplyMode();

	protected override void CreateViewModel()
	{
		base.CreateViewModel();
		ApplyMode();
	}

	internal virtual void ApplyMode()
	{
		PrimaryAutomatic = Mode == FireMode.Auto;
		DeployTime = DrawTimes[(int)Mode];
		PrimaryDelay = ShotTimes[(int)Mode];
		ReloadTime = ReloadTimes[(int)Mode];
		WeaponModel?.Renderer?.Animation.Parameters.TrySet( "automatic", Mode == FireMode.Auto );
	}
}
