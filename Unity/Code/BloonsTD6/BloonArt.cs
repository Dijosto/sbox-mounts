using Sandbox;
using Sandbox.Mounting;
using System;
using System.Collections.Generic;

namespace Unity.BloonsTD6;

/// <summary>
/// The game's models of its bloons: one for each kind of each bloon, and for a ceramic or a blimp one more
/// for each step it is broken by.
/// </summary>
internal static class BloonArt
{
	const string Sprites = "Assets/Bloons/Graphics/Prefabs", Blimps = "Assets/Bloons/Graphics/PrefabsMoabs3D";

	static readonly Dictionary<string, Model> found = new( StringComparer.OrdinalIgnoreCase );
	static HashSet<string> models;

	/// <summary>
	/// The model of a bloon, by the game's name for it, at a step of damage. Null if the game has none.
	/// </summary>
	public static Model Find( string id, bool blimp, int state )
	{
		string key = $"{id}/{state}";
		if ( found.TryGetValue( key, out var model ) ) return model;

		// The game names the steps of its first two blimps differently from the rest.
		string[] names = blimp
			? state == 0 ? [$"{Blimps}/{id}3D"] : [$"{Blimps}/{id}DamageState3D{state}", $"{Blimps}/{id}Damage3D{state}"]
			: state == 0 ? [$"{Sprites}/{id}"] : [$"{Sprites}/{id}DamageState{state}"];
		foreach ( var name in names )
		{
			string path = $"mount://{BloonsTD6Mount.MountIdent}/{name}.prefab.vmdl";
			if ( !Exists( path ) ) continue;
			model = Model.Load( path );
			break;
		}
		// A bloon that doesn't break by steps looks whole throughout.
		if ( model is null && state > 0 ) model = Find( id, blimp, 0 );
		return found[key] = model;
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
