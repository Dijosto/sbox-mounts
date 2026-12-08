using System;
using Doom.Wad;
using Thing = Doom.Wad.Thing;

namespace Doom;

/// <summary>
/// Things: player starts, teleport destinations, and everything else as a sprite playing its
/// spawn animation. A thing standing in a movable sector rides its floor (or ceiling, if it hangs).
/// </summary>
partial class MapLoader
{
	/// <summary>Skill whose things are spawned. Default is Hurt Me Plenty, the game's default.</summary>
	protected virtual ThingFlags Skill => ThingFlags.Medium;

	/// <summary>Whether a thing appears. Default follows vanilla single player: its skill, and not multiplayer-only.</summary>
	protected virtual bool ShouldSpawn( Thing thing, ThingType type )
	{
		if ( type.Category is ThingCategory.PlayerStart or ThingCategory.DeathmatchStart ) return true;

		if ( type.Category == ThingCategory.Monster && type.Id is not (72 or 88) && !Monster.Supports( type.Id )
			|| type.Category == ThingCategory.Powerup && !SupplyPickup.HandlesPowerup( type.Id )
			|| type.Category == ThingCategory.Weapon && !Weapon.IsPickup( type.Id )
			|| type.Category == ThingCategory.Ammo && type.Id != 8 && AmmoPools.Pickup( type.Id ).Amount == 0 )
			return false;

		if ( (thing.Flags & ThingFlags.MultiplayerOnly) != 0 ) return false;
		return (thing.Flags & Skill) != 0;
	}

	private void SpawnThings()
	{
		var table = Host.ThingTable;
		var parent = new GameObject( true, "Things" ) { Parent = Root };

		List<GameObject> targets = [];
		List<SpawnShooter> shooters = [];
		foreach ( var thing in Map.Things )
		{
			if ( !table.TryGetValue( thing.Type, out var type ) )
				continue;

			if ( !ShouldSpawn( thing, type ) || SpawnThing( thing, type, parent ) is not { } go ) continue;
			if ( type.Id == 87 ) targets.Add( go );
			if ( type.Id == 89 && go.GetComponent<SpawnShooter>() is { } shooter ) shooters.Add( shooter );
		}
		foreach ( var shooter in shooters ) shooter.Targets = targets.ToArray();
	}

	/// <summary>
	/// Places an instance of the thing type's mounted prefab, then sets what depends on where it
	/// stands: riding a movable plane, the sector's light, a teleport destination's tag.
	/// </summary>
	protected virtual GameObject SpawnThing( Thing thing, ThingType type, GameObject parent )
	{
		if ( Host.ThingPrefab( Wads, type.Id ) is not { } path ) return null;

		var prefab = PrefabFile.Load( path );
		if ( prefab is null ) return null;

		int sector = SectorAt( thing.X, thing.Y );
		bool hanging = (type.Flags & ThingTypeFlags.Hanging) != 0;
		bool moving = sector >= 0 && _dynamic[sector];

		if ( moving )
			parent = hanging ? _ceilingObjects[sector] : _floorObjects[sector];

		float z = sector < 0 ? 0 : hanging ? _sectors[sector].CeilingHeight - type.Height : _sectors[sector].FloorHeight;
		var go = GameObject.Clone( prefab, Transform.Zero, parent );
		if ( !go.IsValid() ) return null;

		// Clone treats a transform as local to the parent, and movable planes sit away from the origin,
		// so place the thing in world space once it's parented.
		go.WorldPosition = World( thing.X, thing.Y, z );
		go.WorldRotation = Rotation.FromYaw( thing.Angle );
		if ( go.GetComponent<BossBrain>() is { } brain )
		{
			brain.DestinationMap = ExitDestination( false );
			if ( brain.DestinationMap is null ) brain.EndPicture = EndPicturePath();
		}
		bool endsEpisode = (Map.Name, type.Id) is ("E2M8", 16) or ("E3M8", 7);
		if ( (endsEpisode || type.Id == LowerFloorBoss || Map.Name == "MAP07" && type.Id == 68) && go.GetComponent<FloorBoss>() is { } boss )
		{
			boss.BossFloor = Root.GetOrAddComponent<BossFloor>();
			boss.BossFloor.LowerTagAction = LowerTagAction;
			if ( endsEpisode )
			{
				boss.BossFloor.ScrollEnding = Map.Name == "E3M8" && Wads.Info( Map.Name )?.EndPicture is null;
				if ( boss.BossFloor.ScrollEnding ) boss.BossFloor.TitleSound = LoadSound( "DSPISTOL" );
				boss.BossFloor.DestinationMap = ExitDestination( false );
				if ( boss.BossFloor.DestinationMap is null ) boss.BossFloor.EndPicture = EndPicturePath();
			}
		}

		if ( sector >= 0 && go.Components.TryGet<TeleportDestination>( out var destination ) )
		{
			destination.FogPath = Host.ThingPrefab( Wads, TeleportDestination.Fog.Id );
			destination.FogOffset = 20 * _scale;
			destination.TeleportSound = LoadSound( "DSTELEPT" );
			destination.MonstersTelefrag = Map.Name == "MAP30";
			go.Tags.Add( TeleportDestination.TagFor( _sectors[sector].Tag ) );
		}

		// Things on a moving floor or ceiling need a collider that can follow it.
		if ( moving && go.Components.TryGet<BoxCollider>( out var collider ) )
			collider.Static = false;

		// Full bright frames ignore sector light. Others take the sector's light step, darkened
		// the same way the world shader darkens walls.
		if ( sector >= 0 && (type.Flags & ThingTypeFlags.Bright) == 0 && go.Components.TryGet<SpriteRenderer>( out var renderer ) )
		{
			float light = MathF.Floor( _lights[sector].Max / 16f ) * 16f / 255f;
			SectorTint.Set( renderer, new Color( light * light, light * light, light * light, 1f ) );
		}
		return go;
	}
}
