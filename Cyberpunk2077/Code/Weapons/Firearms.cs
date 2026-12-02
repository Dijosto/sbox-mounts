namespace Cyberpunk2077;

/// <summary>
/// Constitutional Arms Unity: a semi-automatic power pistol.
/// </summary>
[Title( "Unity" ), Category( "Cyberpunk 2077" )]
public sealed class UnityPistol : CyberpunkWeapon
{
	internal override WeaponDefinition Definition => WeaponCatalog.Unity;
	internal override float PartialReloadTime => 2.0f;
	internal override float EmptyReloadTime => 2.67f;

	internal override void Configure()
	{
		HoldType = "pistol";
		PrimaryAutomatic = false;
		PrimaryDelay = 0.28f;
		ClipMaxSize = 12;
		DeployTime = 0.63f;
		Ballistics = new() { Damage = 25, Range = 8192, Radius = 0 };
	}
}

/// <summary>
/// Militech M251s Ajax: an automatic power assault rifle.
/// </summary>
[Title( "Ajax" ), Category( "Cyberpunk 2077" )]
public sealed class AjaxRifle : CyberpunkWeapon
{
	internal override WeaponDefinition Definition => WeaponCatalog.Ajax;
	internal override float PartialReloadTime => 2.83f;
	internal override float EmptyReloadTime => 3.73f;

	internal override void Configure()
	{
		HoldType = "rifle";
		PrimaryAutomatic = true;
		PrimaryDelay = 0.13f;
		ClipMaxSize = 30;
		DeployTime = 0.83f;
		Ballistics = new() { Damage = 14, Range = 8192, Radius = 0 };
	}
}

/// <summary>
/// Militech M-10AF Lexington: an automatic power pistol.
/// </summary>
[Title( "Lexington" ), Category( "Cyberpunk 2077" )]
public sealed class LexingtonPistol : CyberpunkWeapon
{
	internal override WeaponDefinition Definition => WeaponCatalog.Lexington;
	internal override float PartialReloadTime => 2.3f;
	internal override float EmptyReloadTime => 2.63f;

	internal override void Configure()
	{
		HoldType = "pistol";
		PrimaryAutomatic = true;
		PrimaryDelay = 0.11f;
		ClipMaxSize = 15;
		DeployTime = 0.67f;
		Ballistics = new() { Damage = 9, Range = 8192, Radius = 0 };
	}
}

/// <summary>
/// Nokota D5 Copperhead: an automatic power assault rifle.
/// </summary>
[Title( "Copperhead" ), Category( "Cyberpunk 2077" )]
public sealed class CopperheadRifle : CyberpunkWeapon
{
	internal override WeaponDefinition Definition => WeaponCatalog.Copperhead;
	internal override float PartialReloadTime => 3.0f;
	internal override float EmptyReloadTime => 3.5f;

	internal override void Configure()
	{
		HoldType = "rifle";
		PrimaryAutomatic = true;
		PrimaryDelay = 0.1f;
		ClipMaxSize = 30;
		DeployTime = 0.83f;
		Ballistics = new() { Damage = 13, Range = 8192, Radius = 0 };
	}
}

/// <summary>
/// Malorian Arms Overture: a heavy power revolver.
/// </summary>
[Title( "Overture" ), Category( "Cyberpunk 2077" )]
public sealed class OvertureRevolver : CyberpunkWeapon
{
	internal override WeaponDefinition Definition => WeaponCatalog.Overture;
	internal override float PartialReloadTime => 2.97f;
	internal override float EmptyReloadTime => 2.97f;

	internal override void Configure()
	{
		HoldType = "pistol";
		PrimaryAutomatic = false;
		PrimaryDelay = 0.6f;
		ClipMaxSize = 6;
		DeployTime = 0.93f;
		Ballistics = new() { Damage = 55, Range = 8192, Radius = 0 };
	}
}
