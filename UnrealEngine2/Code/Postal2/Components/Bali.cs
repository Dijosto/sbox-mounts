using Sandbox;

namespace UnrealEngine2.Postal2.Weapons;

public sealed class Bali : BloodMeleeWeapon
{
	[Property] public float AlternateDamage { get; set; }
	protected override void ApplyHit( SceneTraceResult hit ) =>
		ShootBullet( hit, Alternate ? AlternateDamage : Damage, 0, ["melee", "slash"], hitboxTags: false );
}
