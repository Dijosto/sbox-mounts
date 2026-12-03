using Sandbox;
using Sandbox.Mounting;
using System.Linq;

namespace UnrealEngine2.Postal2.Weapons;

internal sealed partial class WeaponCatalog
{
	void RegisterFireExplosions( MountContext context, WeaponAssets assets, BaseFileSystem files )
	{
		const string starter = "FX/DynamicFireStarterRing";
		var settings = classes[starter];
		var ring = assets.RegisterLayer( context, starter, ReadEmitters( starter, files ).Single(), false, ring: true );
		var molotov = classes["FX/MolotovExplosion"];
		var ball = ReadEmitters( molotov.FireballEffect, files ).Single();
		var delayedBall = assets.RegisterLayer( context, $"{molotov.FireballEffect}/molotov", ball with { Delay = ball.Delay + Vector2.One * 0.4f }, false );
		var pillar = assets.RegisterSpriteEffect( context, molotov.PillarEffect );
		var height = classes[molotov.PillarEffect].BallHeight.Value * Units.InchesPerUnit;
		Register( context, "FX/MolotovExplosion", "effects/molotov_ground_fire.prefab" );
		Register( context, "FX/NapalmExplosion", "effects/napalm_ground_fire.prefab" );

		void Register( MountContext context, string effect, string ground )
		{
			var impact = classes[effect];
			var puddle = assets.RegisterLayer( context, impact.PuddleEffect, ReadEmitters( impact.PuddleEffect, files ).Single(), true, ring: true );
			context.Add( ResourceType.PrefabFile, ground, new GroundFirePrefab( ring, puddle, settings.UseRadius.Value * Units.InchesPerUnit,
				settings.GrowTime.Value, settings.CheckTime.Value, settings.PuddleTime.Value,
				Inherited( impact.PuddleEffect, e => e.FadeTime ).Value, Inherited( impact.PuddleEffect, e => e.WaitAfterFadeTime ).Value,
				assets.RegisterWeaponSound( context, Inherited( impact.PuddleEffect, e => e.LoopSound ), true ), Inherited( impact.PuddleEffect, e => e.ProjectileDamage ).Value ) );
			var glass = string.IsNullOrEmpty( impact.BreakEffect ) ? null : assets.RegisterSpriteEffect( context, impact.BreakEffect );
			context.Add( ResourceType.PrefabFile, $"effects/{effect}.prefab", new MolotovExplosionPrefab(
				Inherited( effect, e => e.BlastDamage ).Value, impact.BlastRadius.Value * Units.InchesPerUnit, impact.BlastAirSound,
				glass, pillar, delayedBall, height, ground ) { Burns = Inherited( effect, e => e.DamageType ) == "BaseFX/NapalmDamage" } );
		}
	}
}
