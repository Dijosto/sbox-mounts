using Doom.LegacyOfRust;

namespace Doom;

partial class ThingPrefabLoader
{
	internal static System.Type WeaponReplacement( Wad.WadStack stack, int id ) => id switch
	{
		2004 when stack.Patch.ReadySprite( 5 ) == "FLMG" => typeof( Incinerator ),
		2006 when stack.Patch.ReadySprite( 6 ) == "HETG" => typeof( CalamityBlade ),
		_ => null
	};

	private Weapon AddLegacyWeapon( GameObject go )
	{
		var replacement = WeaponReplacement( stack, type.Id );
		if ( replacement == typeof( Incinerator ) )
		{
			var burner = go.AddComponent<Incinerator>();
			Configure( burner, "Incinerator", "rifle", 5, "cells", 3, "DSINCFI1", 1 );
			burner.SecondSound = LoadSound( "DSINCFI2" );
			burner.PrimaryAutomatic = true;
			burner.ProjectilePath = Host.ThingPrefab( stack, Projectiles.IncineratorFlame.Id );
			burner.Frames = LoadFrames( ["FLMGA0", "FLMFA0", "FLMFB0"] );
			return burner;
		}
		if ( replacement == typeof( CalamityBlade ) )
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
