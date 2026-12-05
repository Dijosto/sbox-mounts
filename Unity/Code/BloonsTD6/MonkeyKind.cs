using System;
using System.Collections.Generic;

namespace Unity.BloonsTD6;

/// <summary>
/// One of the game's monkeys, as it is before any upgrade. Distances are in the game's units, times in seconds.
/// </summary>
internal sealed record MonkeyKind( string Name, string Title, string Family, float Range, float Interval )
{
	/// <summary>
	/// The model thrown, below the family's projectiles, or null for a shot that lands at once.
	/// </summary>
	public string Projectile { get; init; }
	public string ProjectileFamily { get; init; }

	public float Speed { get; init; } = 300;
	public float Damage { get; init; } = 1;
	public int Pierce { get; init; } = 1;
	public DamageKinds Kind { get; init; } = DamageKinds.Sharp;

	/// <summary>
	/// How many are thrown at once, across how many degrees.
	/// </summary>
	public int Count { get; init; } = 1;
	public float Spread { get; init; }

	/// <summary>
	/// How far a projectile flies, when that isn't a little past the monkey's range.
	/// </summary>
	public float Reach { get; init; }

	/// <summary>
	/// The radius of the blast a projectile goes off with, if it does.
	/// </summary>
	public float Blast { get; init; }

	/// <summary>
	/// Whether the projectile flies out in a curve and comes back.
	/// </summary>
	public bool Returns { get; init; }

	/// <summary>
	/// Turns a second the projectile spins at.
	/// </summary>
	public float Spin { get; init; }

	public bool SeesCamo { get; init; }

	public string Model => $"Assets/Monkeys/{Family}/Graphics/{Family}.prefab.vmdl";
	public string ProjectileModel => Projectile is null ? null : $"Assets/Monkeys/{ProjectileFamily ?? Family}/Graphics/Projectiles/{Projectile}.prefab.vmdl";
	public string Prefab => BloonsTD6Mount.EntityPath( "npcs", Name );

	public static readonly MonkeyKind[] All =
	[
		new( "dart_monkey", "Dart Monkey", "DartMonkey", 32, 0.95f ) { Projectile = "Dart", Pierce = 2 },
		new( "boomerang_monkey", "Boomerang Monkey", "BoomerangMonkey", 43, 1.2f ) { Projectile = "Boomerang", Pierce = 4, Returns = true, Spin = 3 },
		new( "bomb_shooter", "Bomb Shooter", "BombShooter", 40, 1.5f ) { Projectile = "Bomb", Pierce = 22, Blast = 18, Kind = DamageKinds.Explosion },
		new( "tack_shooter", "Tack Shooter", "TackShooter", 23, 1.4f ) { Projectile = "Tack", Count = 8, Spread = 360, Reach = 23 },
		new( "sniper_monkey", "Sniper Monkey", "SniperMonkey", float.MaxValue, 1.59f ) { Damage = 2 },
		new( "ninja_monkey", "Ninja Monkey", "NinjaMonkey", 40, 0.7f ) { Projectile = "Shuriken", Pierce = 2, Spin = 3, SeesCamo = true },
		new( "druid", "Druid", "Druid", 35, 1.1f ) { Projectile = "Thorn", Count = 5, Spread = 60 },
		new( "engineer_monkey", "Engineer Monkey", "EngineerMonkey", 40, 0.7f ) { Projectile = "Nail", Pierce = 3 },
		new( "super_monkey", "Super Monkey", "SuperMonkey", 50, 0.045f ) { Projectile = "Dart", ProjectileFamily = "DartMonkey" }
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
