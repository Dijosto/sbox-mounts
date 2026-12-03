using Sandbox;
using Sandbox.Mounting;
using System.Linq;

namespace UnrealEngine2.Postal2.Weapons;

internal sealed partial class WeaponCatalog
{
	LauncherSetup RegisterLauncher( MountContext context, WeaponAssets assets, BaseFileSystem files, string mesh, string graph, string ammoPath, string visuals, float idleSpeed, float drawSpeed )
	{
		const string key = "Inventory/LauncherWeapon";
		var rocket = classes["Inventory/LauncherProjectile"];
		var unit = Units.InchesPerUnit;
		var flight = new Rocket.FlightSettings( rocket.ProjectileSpeed.Value * unit, rocket.TossZ.Value * unit,
			rocket.BlastOffSpeed.Value * unit, rocket.Thrust.Value * unit, rocket.ProjectileMaxSpeed.Value * unit,
			rocket.Acceleration.Value * unit, rocket.DefaultFuel.Value, rocket.FallTime.Value );
		const string effect = "FX/RocketExplosion";
		var blast = assets.RegisterExplosion( context, effect, 2, 0 );
		const string projectile = "entities/projectiles/Inventory/LauncherProjectile.prefab";
		var puff = ReadEmitters( "FX/RocketSmokePuff", files ).Single();
		string RocketPuff( MountContext context, string name, float scale ) => assets.RegisterLayer( context, $"FX/RocketSmokePuff/{name}", puff with
		{
			Size = puff.Size * scale, Life = puff.Life * scale,
			Velocity = new( puff.Velocity.Mins * scale, puff.Velocity.Maxs * scale )
		}, false );
		const string seekerClass = "Inventory/LauncherSeekingProjectile";
		const string seekerPath = "entities/projectiles/Inventory/LauncherSeekingProjectile.prefab";
		const string traditionalPath = "entities/projectiles/Inventory/LauncherSeekingProjectileTrad.prefab";
		var ejectSound = assets.RegisterWeaponSound( context, rocket.StartSound );
		var motorSound = assets.RegisterWeaponSound( context, rocket.FlightSound, true );
		var smoke = assets.RegisterSpriteEffect( context, "FX/RocketTrail", true );
		var fire = assets.RegisterSpriteEffect( context, "FX/RocketFire", true );
		var eject = RocketPuff( context, "eject", 0.3f );
		var burnout = RocketPuff( context, "burnout", 1.3f );
		context.Add( ResourceType.PrefabFile, projectile, new RocketPrefab( rocket.Model, rocket.ProjectileRadius.Value * unit, flight, blast,
			ejectSound, motorSound, smoke, fire, eject, burnout ) );
		var bounceSmoke = RocketPuff( context, "bounce", 1 );
		var sparks = assets.RegisterSpriteEffect( context, "FX/SparkHitProjectile" );
		var bounceSound = assets.RegisterWeaponSound( context, rocket.BounceSound );
		RegisterSeeker( context, seekerClass, seekerPath );
		RegisterSeeker( context, seekerClass + "Trad", traditionalPath );

		void RegisterSeeker( MountContext mount, string key, string path )
		{
			var seeker = classes[key];
			mount.Add( ResourceType.PrefabFile, path, new RocketPrefab( rocket.Model, Inherited( key, e => e.ProjectileRadius ).Value * unit,
				flight with { Boost = Inherited( key, e => e.BlastOffSpeed ).Value * unit, Thrust = Inherited( key, e => e.Thrust ).Value * unit, MaxSpeed = seeker.ProjectileMaxSpeed.Value * unit },
				blast, ejectSound, motorSound, smoke, fire, eject, burnout, Inherited( key, e => e.Skins ),
				new( seeker.SeekRadius.Value * unit, seeker.SeekInterval.Value, seeker.SeekTurn.Value, seeker.SeekThrust.Value * unit, seeker.SeekGravity.Value * unit ),
				new( seeker.BounceLimit.Value, seeker.Rebound.Value, seeker.MinimumBounceSpeed.Value * unit, seeker.BounceInterval.Value,
					seeker.RecoveryDamping ?? 0, (seeker.JumpSpeed ?? 0) * unit ), bounceSmoke, sparks, bounceSound ) );
		}
		var setup = new LauncherSetup( mesh, projectile, ammoPath, Inherited( visuals, e => e.AmmoGiveCount ) ?? 0,
			(int)classes[key].InitialFuel.Value, classes[key].FuelRate.Value, classes[key].ChargeModifier.Value,
			drawSpeed, Inherited( key, e => e.ChargeSpeed ).Value, Inherited( key, e => e.PrimarySpeed ).Value, Inherited( key, e => e.FireOffset ).Value,
			assets.RegisterWeaponSound( context, classes[key].StartSound ), seekerPath, traditionalPath,
			assets.RegisterWeaponSound( context, classes[key].TraditionalSound ), assets.RegisterWeaponSound( context, classes[key].ModernSound ),
			assets.RegisterWeaponSound( context, classes[key].SeekerSound ), classes[key].SeekerFuelMultiplier.Value, Inherited( key, e => e.TraceDistance ).Value, ReadReticle( files ) );
		context.Add( ResourceType.AnimationGraph, graph, new LauncherGraph( mesh, idleSpeed, drawSpeed,
			Inherited( key, e => e.ChargeSpeed ).Value, Inherited( key, e => e.PrimarySpeed ).Value ) );
		return setup;
	}
}
