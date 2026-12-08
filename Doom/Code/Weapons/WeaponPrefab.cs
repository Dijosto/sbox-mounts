using Doom.Wad;

namespace Doom;

partial class ThingPrefabLoader
{
	private Weapon AddWeapon( GameObject go )
	{
		if ( type.Id is StarterWeapon.Pistol or StarterWeapon.Fist )
		{
			var starter = go.AddComponent<StarterWeapon>();
			bool pistol = type.Id == StarterWeapon.Pistol;
			Configure( starter, pistol ? "Pistol" : "Fist", pistol ? "pistol" : "punch", pistol ? 1 : 0,
				pistol ? "bullets" : null, pistol ? 14 : 17, pistol ? "DSPISTOL" : "DSPUNCH", 1 );
			if ( !pistol )
			{
				starter.Ballistics = new() { Range = 64 * Host.UnitScale, Radius = 0, Force = 0, Damage = 20, Pellets = 1 };
				starter.AttackDamageTags = ["melee", "blunt"];
			}
			starter.Frames = LoadFrames( pistol ? ["PISGA0", "PISGB0", "PISGC0", "PISFA0"] : ["PUNGA0", "PUNGB0", "PUNGC0", "PUNGD0"] );
			return starter;
		}
		if ( type.Id == 2003 )
		{
			var launcher = go.AddComponent<RocketLauncher>();
			Configure( launcher, "Rocket Launcher", "rpg", 4, "rockets", 20, "DSRLAUNC", 1 );
			launcher.PrimaryAutomatic = true;
			launcher.ProjectilePath = Host.ThingPrefab( stack, Projectile.Rocket.Id );
			launcher.Frames = LoadFrames( ["MISGA0", "MISGB0", "MISFA0", "MISFB0", "MISFC0", "MISFD0"] );
			return launcher;
		}
		if ( type.Id == 2004 && stack.Patch.ReadySprite( 5 ) == "FLMG" )
		{
			var burner = go.AddComponent<Incinerator>();
			Configure( burner, "Incinerator", "rifle", 5, "cells", 3, "DSINCFI1", 1 );
			burner.SecondSound = LoadSound( "DSINCFI2" );
			burner.PrimaryAutomatic = true;
			burner.ProjectilePath = Host.ThingPrefab( stack, Projectile.IncineratorFlame.Id );
			burner.Frames = LoadFrames( ["FLMGA0", "FLMFA0", "FLMFB0"] );
			return burner;
		}
		if ( type.Id == 2004 )
		{
			var plasma = go.AddComponent<PlasmaRifle>();
			Configure( plasma, "Plasma Rifle", "rifle", 5, "cells", 3, "DSPLASMA", 1 );
			plasma.PrimaryAutomatic = true;
			plasma.ProjectilePath = Host.ThingPrefab( stack, Projectile.Plasma.Id );
			plasma.Frames = LoadFrames( ["PLSGA0", "PLSGB0", "PLSFA0", "PLSFB0"] );
			return plasma;
		}
		if ( type.Id == 2006 && stack.Patch.ReadySprite( 6 ) == "HETG" )
		{
			var blade = go.AddComponent<CalamityBlade>();
			Configure( blade, "Calamity Blade", "rpg", 6, "cells", 20, "DSHETCHG", 1 );
			blade.PrimaryAutomatic = true;
			blade.ReleaseSound = LoadSound( "DSHETSHT" );
			blade.WavePath = Host.ThingPrefab( stack, Projectile.Heatwave.Id );
			blade.Frames = LoadFrames( ["HETGA0", "HETGB0", "HETGC0", "HETGD0", "HETFA0", "HETFB0", .. "ABCDEFGHIJKLMNOPQRST".Select( frame => $"HETC{frame}0" )] );
			return blade;
		}
		if ( type.Id == 2006 )
		{
			var bfg = go.AddComponent<Bfg9000>();
			Configure( bfg, "BFG9000", "rpg", 6, "cells", 40, "DSBFG", 1 );
			bfg.PrimaryAutomatic = true;
			bfg.ProjectilePath = Host.ThingPrefab( stack, Projectile.BfgBall.Id );
			bfg.Frames = LoadFrames( ["BFGGA0", "BFGGB0", "BFGFA0", "BFGFB0"] );
			return bfg;
		}
		if ( type.Id == 2005 )
		{
			var saw = go.AddComponent<Chainsaw>();
			Configure( saw, "Chainsaw", "holditem", 0, null, 8, "DSSAWFUL", 1 );
			saw.Ballistics = new() { Range = 64 * Host.UnitScale, Radius = 0, Force = 0, Damage = 20, Pellets = 1 };
			saw.AttackDamageTags = ["melee", "slash"];
			saw.StartSound = LoadSound( "DSSAWUP" );
			saw.IdleSound = LoadSound( "DSSAWIDL" );
			saw.ContactSound = LoadSound( "DSSAWHIT" );
			saw.Frames = LoadFrames( ["SAWGA0", "SAWGB0", "SAWGC0", "SAWGD0"] );
			return saw;
		}
		if ( type.Id == 2002 )
		{
			var chain = go.AddComponent<Chaingun>();
			Configure( chain, "Chaingun", "rifle", 3, "bullets", 8, "DSPISTOL", 1 );
			chain.Frames = LoadFrames( ["CHGGA0", "CHGGB0", "CHGFA0", "CHGFB0"] );
			return chain;
		}

		var weapon = go.AddComponent<Shotgun>();
		weapon.DoubleBarrel = type.Id == 82;
		Configure( weapon, weapon.DoubleBarrel ? "Super Shotgun" : "Shotgun", "shotgun", 2, "shells",
			weapon.DoubleBarrel ? 51 : 37, weapon.DoubleBarrel ? "DSDSHTGN" : "DSSHOTGN", weapon.DoubleBarrel ? 20 : 7 );
		if ( weapon.DoubleBarrel )
		{
			weapon.OpenSound = LoadSound( "DSDBOPN" );
			weapon.LoadSound = LoadSound( "DSDBLOAD" );
			weapon.CloseSound = LoadSound( "DSDBCLS" );
		}
		string[] names = weapon.DoubleBarrel
			? [.. "ABCDEFGHIJ".Select( frame => $"SHT2{frame}0" )]
			: [ "SHTGA0", "SHTGB0", "SHTGC0", "SHTGD0", "SHTFA0", "SHTFB0" ];
		weapon.Frames = LoadFrames( names );
		return weapon;
	}

	private void Configure( Weapon weapon, string title, string hold, int slot, string ammo, int tics, string sound, int pellets )
	{
		weapon.DisplayName = title;
		weapon.HoldType = hold;
		weapon.PreferredSlot = slot;
		weapon.UsesClips = false;
		weapon.UsesAmmo = ammo is not null;
		if ( ammo is not null )
		{
			var pool = stack.Ammo.First( pool => pool.Name == ammo );
			weapon.PrimaryAmmoType = GameResource.Load<BaseAmmoResource>( Host.Url( pool.Path ) );
			weapon.PickupAmmo = type.Id == StarterWeapon.Pistol ? stack.Patch.InitialBullets : (int)System.Math.Min( int.MaxValue, 2L * pool.Clip );
		}
		weapon.ThingId = type.Id;
		if ( Weapon.IsPickup( type.Id ) ) weapon.PickupSound = LoadSound( "DSWPNUP" );
		weapon.PrimaryDelay = tics / 35f;
		weapon.FireSound = LoadSound( sound );
		weapon.Ballistics = new() { Range = 2048 * Host.UnitScale, Radius = 0, Force = 0, Pellets = pellets, Damage = 15 };
	}

	private Weapon.Frame[] LoadFrames( string[] names ) =>
		names.Select( name =>
		{
			foreach ( var wad in stack.Wads )
				if ( wad.Sprites.Get( name ) is { } patch )
					return new Weapon.Frame( Host.Url( GameMount.SpritePath( wad.Name, name ), "vtex" ), new Vector2( patch.LeftOffset, patch.TopOffset ) );
			return default;
		} ).ToArray();
}
