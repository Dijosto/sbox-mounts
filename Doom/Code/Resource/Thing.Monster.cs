using Sandbox.Npcs;
using Sandbox.Npcs.Layers;

namespace Doom;

partial class ThingPrefabLoader
{
	private SoundEvent[] LoadSounds( params string[] names ) => names.Select( LoadSound ).OfType<SoundEvent>().ToArray();

	private void AddMonster( GameObject go, float scale )
	{
		go.NetworkMode = NetworkMode.Object;
		go.AddComponent<Rigidbody>().Locking = new() { Pitch = true, Roll = true };
		MovementLayer movement;
		if ( Monster.Flies( type.Id ) )
		{
			FlyingLayer flight = type.Id == 3006 ? go.AddComponent<LostSoulFlight>() : go.AddComponent<FlyingLayer>();
			flight.HoverHeight = 0;
			movement = flight;
		}
		else
		{
			var agent = go.AddComponent<NavMeshAgent>();
			agent.Radius = type.Radius * scale;
			agent.Height = type.Height * scale;
			movement = go.AddComponent<NavigationLayer>();
		}
		bool demon = type.Id is 3002 or 58;
		movement.WalkSpeed = movement.RunSpeed = type.Id switch
		{
			64 => 15 / 2f,
			3006 => 8 / 6f,
			3008 => 8 / 2f,
			3010 => 10 / 2f,
			3002 or 58 or 66 => 10 / 2f,
			7 or 68 or 3007 or 3009 => 12 / 3f,
			16 or 3012 or 3013 or 3014 => 16 / 3f,
			3011 or 3001 or 3003 or 3005 or 69 or 71 or 84 => 8 / 3f,
			_ => 8 / 4f
		} * (35 * scale);
		float sightRange = 2048 * scale;
		var senses = go.AddComponent<SensesLayer>();
		senses.FieldOfView = 180;
		senses.SightRange = sightRange;
		go.AddComponent<BaseNpcInventory>();
		Monster monster = type.Id switch
		{
			64 => go.AddComponent<ArchVile>(),
			66 => go.AddComponent<Revenant>(),
			7 => go.AddComponent<SpiderMastermind>(),
			16 => go.AddComponent<Cyberdemon>(),
			3012 or 3013 or 3014 => go.AddComponent<Tyrant>(),
			67 => go.AddComponent<Mancubus>(),
			68 => go.AddComponent<Arachnotron>(),
			3009 => go.AddComponent<Mindweaver>(),
			71 => go.AddComponent<PainElemental>(),
			3006 => go.AddComponent<LostSoul>(),
			3005 => go.AddComponent<Cacodemon>(),
			3007 => go.AddComponent<Ghoul>(),
			3008 => go.AddComponent<Banshee>(),
			3010 => go.AddComponent<Shocktrooper>(),
			3011 => go.AddComponent<Vassago>(),
			3001 => go.AddComponent<Imp>(),
			3003 or 69 => go.AddComponent<Baron>(),
			3002 or 58 => go.AddComponent<Demon>(),
			84 => go.AddComponent<WolfensteinSoldier>(),
			_ => go.AddComponent<Soldier>()
		};
		if ( Corpse.RaiseSequence( type.Id ).Frames is not null ) monster.RaisePrefab = Host.ThingPrefab( stack, type.Id );
		if ( monster is FloorBoss boss ) boss.ActorId = type.Id;
		monster.MaxHealth = monster.Health = type.Health;
		monster.EyeHeight = type.Height * scale * 0.75f;
		if ( monster is ArchVile vile )
		{
			monster.DisplayName = "Arch-vile";
			vile.RaiseSound = LoadSound( "DSSLOP" );
			vile.Reach = 50 * scale;
			monster.PainChance = 10;
			monster.AlertSounds = LoadSounds( "DSVILSIT" );
			monster.PainSound = LoadSound( "DSVIPAIN" );
			monster.DeathSound = LoadSound( "DSVILDTH" );
			var attack = new GameObject( go, true, "Fire attack" ).AddComponent<FlameAttack>();
			attack.FirePath = Host.ThingPrefab( stack, FlameAttack.Flame.Id );
			attack.UnitScale = scale;
			attack.AttackSound = LoadSound( "DSVILATK" );
			attack.IgniteSound = LoadSound( "DSFLAMST" );
			attack.CrackleSound = LoadSound( "DSFLAME" );
			attack.BlastSound = LoadSound( "DSBAREXP" );
			attack.UsesAmmo = attack.UsesClips = false;
			attack.PrimaryDelay = 94f / 35;
			attack.Npc = new() { MaxRange = 896 * scale, BurstMin = 1, BurstMax = 1, RestMin = 0, RestMax = 0 };
			monster.Weapon = attack;
			return;
		}
		if ( monster is Banshee banshee )
		{
			banshee.DisplayName = "Banshee";
			banshee.UnitScale = scale;
			banshee.PainChance = 64;
			banshee.AlertSounds = LoadSounds( "DSBANACT" );
			banshee.PainSound = LoadSound( "DSBANPAI" );
			banshee.DeathSound = LoadSound( "DSBANDTH" );
			var attack = new GameObject( go, true, "Detonate" ).AddComponent<BansheeAttack>();
			attack.UsesAmmo = attack.UsesClips = false;
			attack.Npc = new() { MaxRange = 64 * scale, BurstMin = 1, BurstMax = 1, RestMin = 0, RestMax = 0 };
			banshee.Weapon = attack;
			return;
		}
		if ( monster is PainElemental elemental )
		{
			elemental.DisplayName = "Pain Elemental";
			elemental.PainChance = 128;
			elemental.AlertSounds = LoadSounds( "DSPESIT" );
			elemental.PainSound = LoadSound( "DSPEPAIN" );
			elemental.DeathSound = LoadSound( "DSPEDTH" );
			elemental.SoulPath = Host.ThingPrefab( stack, 3006 );
			elemental.UnitScale = scale;
			var spit = new GameObject( go, true, "Lost Soul attack" ).AddComponent<SoulAttack>();
			spit.UsesAmmo = spit.UsesClips = false;
			spit.PrimaryDelay = 15f / 35;
			spit.Npc = new() { MaxRange = sightRange, BurstMin = 1, BurstMax = 1, RestMin = 0, RestMax = 0 };
			elemental.Weapon = spit;
			return;
		}
		if ( monster is LostSoul soul )
		{
			soul.DisplayName = "Lost Soul";
			soul.PainChance = 256;
			soul.PainSound = LoadSound( "DSDMPAIN" );
			soul.DeathSound = LoadSound( "DSFIRXPL" );
			soul.ChargeSound = LoadSound( "DSSKLATK" );
			soul.ChargeSpeed = 20 * 35 * scale;
			var charge = new GameObject( go, true, "Charge" ).AddComponent<SkullCharge>();
			charge.UsesAmmo = charge.UsesClips = false;
			charge.PrimaryDelay = 10f / 35;
			charge.Npc = new() { MaxRange = sightRange, BurstMin = 1, BurstMax = 1, RestMin = 0, RestMax = 0 };
			soul.Weapon = charge;
			return;
		}
		if ( monster is Revenant )
		{
			monster.DisplayName = "Revenant";
			monster.PainChance = 100;
			monster.AlertSounds = LoadSounds( "DSSKESIT" );
			monster.PainSound = LoadSound( "DSPOPAIN" );
			monster.DeathSound = LoadSound( "DSSKEDTH" );
			var attack = new GameObject( go, true, "Fist and launcher" ).AddComponent<RevenantAttack>();
			attack.ProjectilePath = Host.ThingPrefab( stack, Projectile.Tracer.Id );
			attack.MuzzleHeight = 48 * scale;
			attack.SwingSound = LoadSound( "DSSKESWG" );
			attack.ContactSound = LoadSound( "DSSKEPCH" );
			attack.UsesAmmo = attack.UsesClips = false;
			attack.PrimaryDelay = 30f / 35;
			attack.Ballistics = new() { Range = 64 * scale, Radius = 0, Force = 0, Pellets = 1 };
			attack.Npc = new() { MaxRange = sightRange, BurstMin = 1, BurstMax = 1, RestMin = 0, RestMax = 0 };
			monster.Weapon = attack;
			return;
		}
		if ( monster is Spider )
		{
			bool chaingun = monster is SpiderMastermind or Mindweaver;
			var (title, alert, death) = monster switch
			{
				Mindweaver => ("Mindweaver", "DSCSPSIT", "DSCSPDTH"),
				SpiderMastermind => ("Spider Mastermind", "DSSPISIT", "DSSPIDTH"),
				_ => ("Arachnotron", "DSBSPSIT", "DSBSPDTH")
			};
			monster.DisplayName = title;
			monster.PainChance = chaingun ? 40 : 128;
			monster.AlertSounds = LoadSounds( alert );
			monster.PainSound = LoadSound( "DSDMPAIN" );
			monster.DeathSound = LoadSound( death );
			var gunMount = new GameObject( go, true, chaingun ? "Chaingun" : "Plasma gun" );
			var cannon = gunMount.AddComponent<SpiderGun>();
			cannon.MuzzleHeight = (chaingun ? type.Height / 2f + 8 : 32) * scale;
			if ( chaingun )
			{
				cannon.Ballistics = new() { Range = sightRange, Radius = 0, Force = 0, Pellets = 3 };
				cannon.AttackSound = LoadSound( "DSSHOTGN" );
			}
			else cannon.ProjectilePath = Host.ThingPrefab( stack, Projectile.ArachnotronPlasma.Id );
			cannon.UsesAmmo = cannon.UsesClips = false;
			cannon.PrimaryDelay = 9f / 35;
			cannon.Npc = new() { MaxRange = sightRange, BurstMin = 20, BurstMax = 20, RestMin = 0, RestMax = 0 };
			monster.Weapon = cannon;
			return;
		}
		if ( monster is Mancubus or RocketBoss or Shocktrooper )
		{
			var (title, alert, pain, death, chance, weaponName, shot, tics) = monster switch
			{
				Shocktrooper => ("Shocktrooper", null, "DSPPOPAI", "DSPPODTH", 30, "Plasma rifle", Projectile.Plasma, 28),
				Tyrant => ("Tyrant", "DSTYRSIT", "DSDMPAIN", "DSTYRDTH", 20, "Rocket launcher", Projectile.Rocket, 66),
				Cyberdemon => ("Cyberdemon", "DSCYBSIT", "DSDMPAIN", "DSCYBDTH", 20, "Rocket launcher", Projectile.Rocket, 66),
				_ => ("Mancubus", "DSMANSIT", "DSMNPAIN", "DSMANDTH", 80, "Cannons", Projectile.MancubusBall, 80)
			};
			monster.DisplayName = title;
			monster.PainChance = chance;
			if ( alert is not null ) monster.AlertSounds = LoadSounds( alert );
			monster.PainSound = LoadSound( pain );
			monster.DeathSound = LoadSound( death );
			var mount = new GameObject( go, true, weaponName );
			VolleyAttack cannons = monster switch
			{
				Shocktrooper => mount.AddComponent<ShocktrooperRifle>(),
				RocketBoss => mount.AddComponent<CyberdemonLauncher>(),
				_ => mount.AddComponent<MancubusCannons>()
			};
			cannons.MuzzleHeight = 32 * scale;
			cannons.ProjectilePath = Host.ThingPrefab( stack, shot.Id );
			if ( monster is Mancubus ) cannons.AttackSound = LoadSound( "DSMANATK" );
			cannons.UsesAmmo = cannons.UsesClips = false;
			cannons.PrimaryDelay = tics / 35f;
			cannons.Npc = new() { MaxRange = sightRange, BurstMin = 1, BurstMax = 1, RestMin = 0, RestMax = 0 };
			monster.Weapon = cannons;
			return;
		}
		if ( monster is Beast )
		{
			var (title, pain, sight, death, step) = type.Id switch
			{
				3005 => ("Cacodemon", 128, "DSCACSIT", "DSCACDTH", 10),
				3011 => ("Vassago", 100, "DSVASSIT", "DSVASDTH", 0),
				3007 => ("Ghoul", 128, "DSGHLSIT", "DSGHLDTH", 0),
				3001 => ("Imp", 200, "DSBGSIT1", "DSBGDTH1", 3),
				3003 => ("Baron of Hell", 50, "DSBRSSIT", "DSBRSDTH", 10),
				69 => ("Hell Knight", 50, "DSKNTSIT", "DSKNTDTH", 10),
				_ => (type.Id == 58 ? "Spectre" : "Demon", 180, "DSSGTSIT", "DSSGTDTH", 4)
			};
			monster.DisplayName = title;
			monster.PainChance = pain;
			monster.AlertSounds = monster is Imp ? LoadSounds( sight, "DSBGSIT2" ) : LoadSounds( sight );
			monster.PainSound = LoadSound( monster switch { Vassago => "DSVASPAI", Ghoul => "DSGHLPAI", Imp => "DSPOPAIN", _ => "DSDMPAIN" } );
			monster.DeathSound = LoadSound( death );
			var attack = new GameObject( go, true, monster switch { Vassago => "Flame", Ghoul => "Fireball", Demon => "Bite", Cacodemon => "Bite and fireball", _ => "Claw and fireball" } ).AddComponent<BeastAttack>();
			attack.UsesAmmo = attack.UsesClips = false;
			attack.PrimaryDelay = (monster switch { Cacodemon => 15, Ghoul => 16, Imp => 22, _ => 24 }) / 35f;
			if ( monster is Vassago ) attack.AttackSound = LoadSound( "DSVASATK" );
			if ( demon ) attack.AttackSound = LoadSound( "DSSGTATK" );
			else
			{
				var shot = monster switch { Vassago => Projectile.VassagoFlame, Baron => Projectile.BaronShot, Cacodemon => Projectile.CacodemonBall, Ghoul => Projectile.GhoulBall, _ => Projectile.ImpShot };
				attack.ProjectilePath = Host.ThingPrefab( stack, shot.Id );
				if ( monster is Imp or Baron ) attack.ClawSound = LoadSound( "DSCLAW" );
			}
			attack.DamageStep = step;
			attack.DamageRolls = monster switch { Vassago or Ghoul => 0, Demon => 10, Cacodemon => 6, _ => 8 };
			attack.StrikeTic = monster switch { Ghoul => 8, Cacodemon => 10, _ => 16 };
			attack.MuzzleHeight = (monster is Ghoul ? 24 : 32) * scale;
			attack.AttackDamageTags = ["melee", "slash"];
			attack.Ballistics = new() { Range = 64 * scale, Damage = step * attack.DamageRolls, Pellets = 1, Force = 0 };
			attack.Npc = new() { MaxRange = demon ? attack.Ballistics.Range : sightRange, BurstMin = 1, BurstMax = 1, RestMin = 0, RestMax = 0 };
			monster.Weapon = attack;
			return;
		}

		var npc = (Soldier)monster;
		var (name, drop, delay, frameTics) = type.Id switch
		{
			84 => ("Wolfenstein SS", 2007, 35, 4),
			9 => ("Shotgun Guy", 2001, 30, 10),
			65 => ("Chaingunner", 2002, 4, 4),
			_ => ("Zombieman", 2007, 26, 8)
		};
		npc.DisplayName = name;
		npc.PainChance = type.Id == 3004 ? 200 : 170;
		npc.FireFrameTics = frameTics;
		npc.DropPath = Host.ThingPrefab( stack, drop );
		npc.PainSound = LoadSound( "DSPOPAIN" );
		npc.DeathSound = LoadSound( type.Id switch { 84 => "DSSSDTH", 3004 => "DSPODTH1", _ => "DSPODTH2" } );

		npc.AlertSounds = npc is WolfensteinSoldier ? LoadSounds( "DSSSSIT" ) : LoadSounds( "DSPOSIT1", "DSPOSIT2", "DSPOSIT3" );

		var gun = new GameObject( go, true, "Rifle" ).AddComponent<MonsterRifle>();
		gun.UsesAmmo = gun.UsesClips = false;
		gun.PrimaryDelay = delay / 35f;
		gun.AttackSound = LoadSound( type.Id == 3004 ? "DSPISTOL" : "DSSHOTGN" );
		gun.Ballistics = new() { Range = sightRange, Radius = 0, Force = 0, Pellets = type.Id == 9 ? 3 : 1 };
		gun.Npc = type.Id == 65
			? new() { BurstMin = 2, BurstMax = 2, RestMin = 1f / 35, RestMax = 1f / 35, MaxRange = gun.Ballistics.Range }
			: new() { BurstMin = 1, BurstMax = 1, MaxRange = gun.Ballistics.Range };
		npc.Weapon = gun;
	}
}
