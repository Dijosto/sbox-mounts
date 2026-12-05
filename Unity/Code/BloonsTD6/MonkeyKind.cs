using System;
using System.Collections.Generic;

namespace Unity.BloonsTD6;

/// <summary>
/// One of the game's monkeys, as it is before any upgrade. How it attacks is read from the game.
/// <see cref="Stock"/> is what the game said when this was written, for a game whose model can't be read.
/// Distances are in the game's units, times in seconds.
/// </summary>
internal sealed record MonkeyKind( string Name, string Title, string Id, GameModel.Tower Stock )
{
	/// <summary>
	/// The model thrown, below the family's projectiles, or null for a shot that lands at once.
	/// </summary>
	public string Projectile { get; init; }
	public string ProjectileFamily { get; init; }

	/// <summary>
	/// Whether the projectile flies out in a curve and comes back, and how fast: the game flies it along
	/// a path the mount doesn't read.
	/// </summary>
	public bool Returns { get; init; }
	public float CurveSpeed { get; init; }

	/// <summary>
	/// How many are thrown at once and over what angle, where the game says so in a way the mount doesn't read.
	/// </summary>
	public (int Count, float Spread)? Fan { get; init; }

	/// <summary>
	/// Turns a second the projectile spins at.
	/// </summary>
	public float Spin { get; init; }

	public bool SeesCamo { get; init; }

	public GameModel.Tower Stats => BloonsTD6Mount.Game.Towers.GetValueOrDefault( Id ) ?? Stock;
	public int Count => Fan?.Count ?? Stats.Count;
	public float Spread => Fan?.Spread ?? Stats.Spread;
	public float Speed => Returns ? CurveSpeed : Stats.Speed;

	public string Model => $"Assets/Monkeys/{Id}/Graphics/{Id}.prefab.vmdl";
	public string ProjectileModel => Projectile is null ? null : $"Assets/Monkeys/{ProjectileFamily ?? Id}/Graphics/Projectiles/{Projectile}.prefab.vmdl";
	public string Prefab => BloonsTD6Mount.EntityPath( "npcs", Name );

	// What stops a sharp thing, and what stops a blast.
	const int Sharp = GameModel.Lead | GameModel.Frozen, Explosive = GameModel.Black;
	const float AnyRange = 9999999;

	static GameModel.Tower Throws( string id, float range, float interval, float speed, float lifespan, float pierce, float radius, int count = 1, float spread = 0, float damage = 1 ) =>
		new( id, range, interval, count, spread, speed, lifespan, new( damage, pierce, radius, Sharp ), null );

	public static readonly MonkeyKind[] All =
	[
		new( "dart_monkey", "Dart Monkey", "DartMonkey", Throws( "DartMonkey", 32, 0.95f, 300, 0.25f, 2, 2 ) ) { Projectile = "Dart" },
		new( "boomerang_monkey", "Boomerang Monkey", "BoomerangMonkey", Throws( "BoomerangMonkey", 43, 1.2f, 0, 0, 4, 5 ) ) { Projectile = "Boomerang", Returns = true, CurveSpeed = 300, Spin = 3 },
		new( "bomb_shooter", "Bomb Shooter", "BombShooter", new( "BombShooter", 40, 1.5f, 1, 0, 180, 0.6f, new( 0, 1, 4, 0 ), new( 1, 22, 12, Explosive ) ) ) { Projectile = "Bomb" },
		new( "tack_shooter", "Tack Shooter", "TackShooter", Throws( "TackShooter", 23, 1.12f, 160, 0.2f, 1, 0, 8, 360 ) ) { Projectile = "Tack" },
		new( "sniper_monkey", "Sniper Monkey", "SniperMonkey", Throws( "SniperMonkey", AnyRange, 1.59f, 0, 0, 1, 0, damage: 2 ) ),
		new( "ninja_monkey", "Ninja Monkey", "NinjaMonkey", Throws( "NinjaMonkey", 40, 0.62f, 300, 0.62f, 2, 3 ) ) { Projectile = "Shuriken", Spin = 3, SeesCamo = true },
		new( "druid", "Druid", "Druid", Throws( "Druid", 35, 1.1f, 340, 0.3f, 1, 0 ) ) { Projectile = "Thorn", Fan = (5, 25) },
		new( "engineer_monkey", "Engineer Monkey", "EngineerMonkey", Throws( "EngineerMonkey", 40, 0.7f, 375, 0.24f, 3, 2 ) ) { Projectile = "Nail" },
		new( "super_monkey", "Super Monkey", "SuperMonkey", Throws( "SuperMonkey", 50, 0.045f, 250, 0.6f, 1, 2 ) ) { Projectile = "Dart", ProjectileFamily = "DartMonkey" }
	];

	static readonly Dictionary<string, MonkeyKind> byName = new( StringComparer.OrdinalIgnoreCase );

	public static MonkeyKind Find( string name )
	{
		if ( byName.Count == 0 )
		{
			foreach ( var kind in All ) byName[kind.Name] = kind;
		}
		return name is null ? null : byName.GetValueOrDefault( name );
	}
}
