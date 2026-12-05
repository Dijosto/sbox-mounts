using System;
using System.Collections.Generic;

namespace Unity.BloonsTD6;

/// <summary>
/// What a hit is made of: some bloons shrug off some kinds.
/// </summary>
public enum DamageKinds
{
	Normal,
	Sharp,
	Explosion
}

/// <summary>
/// One of the game's bloons. Speeds are in the game's units a second, health in layers.
/// </summary>
internal sealed record BloonKind( string Name, string Title, string Model, float Speed, float Health, params string[] Children )
{
	public bool Lead { get; init; }
	public bool Black { get; init; }
	public bool Camo { get; init; }

	/// <summary>
	/// The MOAB class: a model with a nose, and damage past its health is lost, not passed to what it lets out.
	/// </summary>
	public bool Blimp { get; init; }

	public string Prefab => BloonsTD6Mount.EntityPath( "npcs", Name );

	public bool Resists( DamageKinds damage ) => damage switch
	{
		DamageKinds.Sharp => Lead,
		DamageKinds.Explosion => Black,
		_ => false
	};

	const string Sprites = "Assets/Bloons/Graphics/Prefabs", Blimps = "Assets/Bloons/Graphics/PrefabsMoabs3D";

	public static readonly BloonKind[] All =
	[
		new( "red_bloon", "Red Bloon", $"{Sprites}/Red", 25, 1 ),
		new( "blue_bloon", "Blue Bloon", $"{Sprites}/Blue", 35, 1, "red_bloon" ),
		new( "green_bloon", "Green Bloon", $"{Sprites}/Green", 45, 1, "blue_bloon" ),
		new( "yellow_bloon", "Yellow Bloon", $"{Sprites}/Yellow", 80, 1, "green_bloon" ),
		new( "pink_bloon", "Pink Bloon", $"{Sprites}/Pink", 87.5f, 1, "yellow_bloon" ),
		new( "black_bloon", "Black Bloon", $"{Sprites}/Black", 45, 1, "pink_bloon", "pink_bloon" ) { Black = true },
		new( "white_bloon", "White Bloon", $"{Sprites}/White", 50, 1, "pink_bloon", "pink_bloon" ),
		new( "purple_bloon", "Purple Bloon", $"{Sprites}/Purple", 75, 1, "pink_bloon", "pink_bloon" ),
		new( "lead_bloon", "Lead Bloon", $"{Sprites}/Lead", 25, 1, "black_bloon", "black_bloon" ) { Lead = true },
		new( "zebra_bloon", "Zebra Bloon", $"{Sprites}/Zebra", 45, 1, "black_bloon", "white_bloon" ) { Black = true },
		new( "rainbow_bloon", "Rainbow Bloon", $"{Sprites}/Rainbow", 55, 1, "zebra_bloon", "zebra_bloon" ),
		new( "ceramic_bloon", "Ceramic Bloon", $"{Sprites}/Ceramic", 62.5f, 10, "rainbow_bloon", "rainbow_bloon" ),
		new( "moab", "MOAB", $"{Blimps}/Moab3D", 25, 200, "ceramic_bloon", "ceramic_bloon", "ceramic_bloon", "ceramic_bloon" ) { Blimp = true },
		new( "bfb", "BFB", $"{Blimps}/Bfb3D", 6.25f, 700, "moab", "moab", "moab", "moab" ) { Blimp = true },
		new( "zomg", "ZOMG", $"{Blimps}/Zomg3D", 4.5f, 4000, "bfb", "bfb", "bfb", "bfb" ) { Blimp = true },
		new( "ddt", "DDT", $"{Blimps}/Ddt3D", 66, 400, "ceramic_bloon", "ceramic_bloon", "ceramic_bloon", "ceramic_bloon" ) { Blimp = true, Lead = true, Black = true, Camo = true },
		new( "bad", "BAD", $"{Blimps}/Bad3D", 4.5f, 20000, "zomg", "zomg", "ddt", "ddt", "ddt" ) { Blimp = true }
	];

	static readonly Dictionary<string, BloonKind> byName = new( StringComparer.OrdinalIgnoreCase );

	public static BloonKind Find( string name )
	{
		if ( byName.Count == 0 )
		{
			foreach ( var kind in All ) byName[kind.Name] = kind;
		}
		return name is null ? null : byName.GetValueOrDefault( name );
	}

	/// <summary>
	/// What is left of a bloon after a hit: itself with less health, or what it lets out, hit by the damage
	/// left over in turn.
	/// </summary>
	public void Hit( float health, float damage, DamageKinds kind, List<(BloonKind Kind, float Health)> left )
	{
		if ( Resists( kind ) || damage < health )
		{
			left.Add( (this, Resists( kind ) ? health : health - damage) );
			return;
		}
		float over = Blimp ? 0 : damage - health;
		foreach ( var name in Children )
		{
			var child = Find( name );
			child.Hit( child.Health, over, kind, left );
		}
	}
}
