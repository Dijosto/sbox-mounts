using Sandbox;
using Sandbox.Mounting;

namespace UnrealEngine2.Postal2.Weapons;

internal sealed partial class WeaponCatalog
{
	void RegisterPlagueExplosion( MountContext context, WeaponAssets assets )
	{
		const string effect = "FX/PlagueExplosion";
		var settings = classes[effect];
		var layers = new[] { assets.RegisterSpriteEffect( context, "FX/ChemBase" ), assets.RegisterSpriteEffect( context, "FX/ChemPillar" ) };
		context.Add( ResourceType.PrefabFile, $"effects/{effect}.prefab", new PlagueExplosionPrefab( Inherited( effect, e => e.BlastDelay ).Value,
			settings.BlastDamage.Value, settings.BlastRadius.Value * Units.InchesPerUnit, settings.BlastForce.Value * Units.InchesPerUnit,
			settings.GasDamage.Value, settings.GasRadius.Value * Units.InchesPerUnit, layers, settings.BlastAirSound ) );
	}
}
