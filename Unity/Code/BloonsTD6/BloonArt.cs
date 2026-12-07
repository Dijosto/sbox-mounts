using Sandbox;
using Sandbox.Mounting;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Unity.BloonsTD6;

/// <summary>
/// The game's models of its bloons: one for each kind of each bloon, and for a ceramic or a blimp one more
/// for each step it is broken by.
/// </summary>
internal static class BloonArt
{
	const string Sprites = "Assets/Bloons/Graphics/Prefabs", Blimps = "Assets/Bloons/Graphics/PrefabsMoabs3D", Bosses = "Assets/BossBloons";

	static readonly Dictionary<string, Model> found = new( StringComparer.OrdinalIgnoreCase );
	static HashSet<string> models;

	/// <summary>
	/// The model of a bloon, by the game's name for it, at a step of damage. Null if the game has none.
	/// </summary>
	public static Model Find( string id, bool blimp, int state )
	{
		string key = $"{id}/{state}";
		if ( found.TryGetValue( key, out var model ) ) return model;

		// The game names the steps of its first two blimps differently from the rest, and of its bosses' bloons
		// differently again. Some of those are flat, though the game counts them blimps.
		string[] blimps = state == 0 ? [$"{Blimps}/{id}3D"] : [$"{Blimps}/{id}DamageState3D{state}", $"{Blimps}/{id}Damage3D{state}"];
		string[] sprites = state == 0 ? [$"{Sprites}/{id}"] : [$"{Sprites}/{id}DamageState{state}", $"{Sprites}/{id}DS{state}"];
		foreach ( var name in blimp ? blimps.Concat( sprites ) : sprites.Concat( blimps ) )
		{
			string path = $"mount://{BloonsTD6Mount.MountIdent}/{name}.prefab.vmdl";
			if ( !Exists( path ) ) continue;
			model = Model.Load( path );
			break;
		}
		// A bloon that breaks by fewer steps stays at its last; one that doesn't looks whole throughout.
		if ( model is null && state > 0 ) model = Find( id, blimp, state - 1 );
		return found[key] = model;
	}

	/// <summary>
	/// The model of a boss at a tier, or of one of its parts (a Diamondback's head, middle and tail).
	/// </summary>
	public static Model Boss( string boss, bool elite, int tier, string part = "" )
	{
		string key = $"boss {boss}{elite}{tier}{part}";
		if ( found.TryGetValue( key, out var model ) ) return model;
		// One of them is misspelt in the game's files.
		string[] names = [$"{boss}{(elite ? "Elite" : "Standard")}{part}Lvl{tier}", $"{(boss == "Phayze" ? "Phaze" : boss)}{(elite ? "Elite" : "Standard")}{part}Lvl{tier}"];
		foreach ( var name in names )
		{
			string path = $"mount://{BloonsTD6Mount.MountIdent}/{Bosses}/{boss}/Prefabs/{name}.prefab.vmdl";
			if ( !Exists( path ) ) continue;
			model = Model.Load( path );
			break;
		}
		return found[key] = model;
	}

	/// <summary>
	/// A model of the game's by its path, if the game has it.
	/// </summary>
	public static Model Named( string name )
	{
		string path = $"mount://{BloonsTD6Mount.MountIdent}/{name}.prefab.vmdl";
		if ( found.TryGetValue( path, out var model ) ) return model;
		return found[path] = Exists( path ) ? Model.Load( path ) : null;
	}

	static bool Exists( string path )
	{
		if ( models is null )
		{
			models = new( StringComparer.OrdinalIgnoreCase );
			if ( Directory.Get( BloonsTD6Mount.MountIdent ) is { } mount )
			{
				foreach ( var resource in mount.Resources )
				{
					if ( resource.Type == ResourceType.Model ) models.Add( resource.Path );
				}
			}
		}
		return models.Contains( path );
	}

	public static void Clear()
	{
		found.Clear();
		models = null;
	}
}
