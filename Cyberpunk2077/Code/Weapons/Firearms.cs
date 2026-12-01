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
