using System;

namespace Doom;

/// <summary>
/// A health, armour or ammo pickup (P_TouchSpecialThing). Restores whatever damageable the player has,
/// with Doom's 100 mapped to its max health or armour, and tops up the inventory's reserve ammo, with
/// Doom's ammo scaled to each type's max.
/// </summary>
[Title( "Doom Pickup" )]
[Category( "Doom" )]
[Icon( "medical_services" )]
public sealed class DoomPickup : Component, Component.ITriggerListener
{
	/// <summary>Health given, in Doom points.</summary>
	[Property] public int Health { get; set; }

	/// <summary>Health stops at this, in Doom points (100, or 200 for bonuses and spheres).</summary>
	[Property] public int HealthLimit { get; set; } = 100;

	/// <summary>Armour given, in Doom points.</summary>
	[Property] public int Armour { get; set; }

	/// <summary>Armour stops at this, in Doom points.</summary>
	[Property] public int ArmourLimit { get; set; } = 200;

	/// <summary>Armour suits set armour to <see cref="Armour"/>, and are left alone by anyone who already has that much.</summary>
	[Property] public bool ArmourSuit { get; set; }

	/// <summary>Bonuses and spheres are taken even when they give nothing.</summary>
	[Property] public bool Always { get; set; }

	/// <summary>Ammo given, in Doom rounds: bullets, shells and rockets. Cells have no counterpart.</summary>
	[Property, Group( "Ammo" )] public int Bullets { get; set; }
	[Property, Group( "Ammo" )] public int Shells { get; set; }
	[Property, Group( "Ammo" )] public int Rockets { get; set; }

	[Property] public SoundEvent PickupSound { get; set; }

	/// <summary>The game's ammo type for each of Doom's, and Doom's max for it.</summary>
	[SkipHotload]
	private static readonly (string Resource, int DoomMax)[] AmmoTypes =
	[
		("ammo/9mm.ammo", 200),
		("ammo/shotgun.ammo", 50),
		("ammo/rocket.ammo", 50),
	];

	/// <summary>Sets up a pickup for a thing type. False for types that aren't health, armour or ammo.</summary>
	public bool Configure( int thingType )
	{
		(Bullets, Shells, Rockets) = thingType switch
		{
			2007 => (10, 0, 0), // clip
			2048 => (50, 0, 0), // box of bullets
			2008 => (0, 4, 0), // shells
			2049 => (0, 20, 0), // box of shells
			2010 => (0, 0, 1), // rocket
			2046 => (0, 0, 5), // box of rockets
			8 => (10, 4, 1), // backpack
			_ => (0, 0, 0)
		};

		(Health, HealthLimit, Armour, ArmourLimit, ArmourSuit, Always) = thingType switch
		{
			2011 => (10, 100, 0, 0, false, false), // stimpack
			2012 => (25, 100, 0, 0, false, false), // medikit
			2014 => (1, 200, 0, 0, false, true), // health bonus
			2013 => (100, 200, 0, 0, false, true), // soulsphere
			83 => (200, 200, 200, 200, true, true), // megasphere
			2015 => (0, 0, 1, 200, false, true), // armour bonus
			2018 => (0, 0, 100, 100, true, false), // green armour
			2019 => (0, 0, 200, 200, true, false), // blue armour
			8 => (0, 0, 0, 0, false, true), // backpack
			_ => (0, 0, 0, 0, false, false)
		};

		return Health > 0 || Armour > 0 || Bullets > 0 || Shells > 0 || Rockets > 0;
	}

	void ITriggerListener.OnTriggerEnter( Collider other )
	{
		if ( !Networking.IsHost || GameObject.IsDestroyed ) return;
		if ( !other.IsValid() || other.GetComponentInParent<PlayerController>( true ) is not { } player ) return;

		var target = player.GetComponents<IDamageable>().FirstOrDefault( d => d.MaxHealth > 0 );
		if ( target is not null && target.Health <= 0 ) return;

		var inventory = player.GetComponentInChildren<BaseInventoryComponent>( true );

		bool taken = Always;
		if ( target is not null ) taken |= Give( target );
		if ( inventory.IsValid() ) taken |= GiveAmmo( inventory );
		if ( !taken ) return;

		if ( PickupSound is not null )
			Sound.Play( PickupSound, WorldPosition );

		GameObject.Destroy();
	}

	private bool GiveAmmo( BaseInventoryComponent inventory )
	{
		bool taken = false;
		int[] amounts = [Bullets, Shells, Rockets];

		for ( int i = 0; i < amounts.Length; i++ )
		{
			if ( amounts[i] <= 0 ) continue;

			var (path, doomMax) = AmmoTypes[i];
			if ( ResourceLibrary.Get<BaseAmmoResource>( path ) is not { } type ) continue;

			int amount = Math.Max( 1, (int)MathF.Round( amounts[i] * (float)type.MaxReserve / doomMax ) );
			taken |= inventory.GiveAmmo( type, amount ) > 0;
		}

		return taken;
	}

	private bool Give( IDamageable target )
	{
		bool taken = false;

		float healthScale = target.MaxHealth / 100f;
		float healthLimit = HealthLimit * healthScale;
		if ( Health > 0 && target.Health < healthLimit )
		{
			target.Health = MathF.Min( healthLimit, target.Health + Health * healthScale );
			taken = true;
		}

		if ( Armour > 0 && target.MaxArmour > 0 )
		{
			float armourScale = target.MaxArmour / 100f;
			float amount = Armour * armourScale;
			float armourLimit = ArmourLimit * armourScale;

			if ( ArmourSuit && target.Armour < amount )
			{
				target.Armour = amount;
				taken = true;
			}
			else if ( !ArmourSuit && target.Armour < armourLimit )
			{
				target.Armour = MathF.Min( armourLimit, target.Armour + amount );
				taken = true;
			}
		}

		return taken;
	}
}
