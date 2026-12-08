using Doom.LegacyOfRust;

namespace Doom;

partial class ThingPrefabLoader
{
	private Weapon AddLegacyWeapon( GameObject go )
	{
		if ( type.Id == 2004 && stack.Patch.ReadySprite( 5 ) == "FLMG" )
		{
			var burner = go.AddComponent<Incinerator>();
			Configure( burner, "Incinerator", "rifle", 5, "cells", 3, "DSINCFI1", 1 );
			burner.SecondSound = LoadSound( "DSINCFI2" );
			burner.PrimaryAutomatic = true;
			burner.ProjectilePath = Host.ThingPrefab( stack, Projectiles.IncineratorFlame.Id );
			burner.Frames = LoadFrames( ["FLMGA0", "FLMFA0", "FLMFB0"] );
			return burner;
		}
		if ( type.Id == 2006 && stack.Patch.ReadySprite( 6 ) == "HETG" )
		{
			var blade = go.AddComponent<CalamityBlade>();
			Configure( blade, "Calamity Blade", "rpg", 6, "cells", 20, "DSHETCHG", 1 );
			blade.PrimaryAutomatic = true;
			blade.ReleaseSound = LoadSound( "DSHETSHT" );
			blade.WavePath = Host.ThingPrefab( stack, Projectiles.Heatwave.Id );
			blade.Frames = LoadFrames( ["HETGA0", "HETGB0", "HETGC0", "HETGD0", "HETFA0", "HETFB0", .. "ABCDEFGHIJKLMNOPQRST".Select( frame => $"HETC{frame}0" )] );
			return blade;
		}
		return null;
	}
}
