using System;

namespace Doom;

/// <summary>
/// A health or armour pickup (P_TouchSpecialThing). Restores whatever damageable the player has,
/// with Doom's 100 mapped to its max health or armour.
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

	[Property] public SoundEvent PickupSound { get; set; }

	/// <summary>Sets up a pickup for a thing type. False for types that aren't health or armour.</summary>
	public bool Configure( int thingType )
	{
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
			_ => (0, 0, 0, 0, false, false)
		};

		return Health > 0 || Armour > 0;
	}

	void ITriggerListener.OnTriggerEnter( Collider other )
	{
		if ( !Networking.IsHost || GameObject.IsDestroyed ) return;
		if ( !other.IsValid() || other.GetComponentInParent<PlayerController>( true ) is not { } player ) return;

		var target = player.GetComponents<IDamageable>().FirstOrDefault( d => d.MaxHealth > 0 );
		if ( target is null || target.Health <= 0 || !Give( target ) ) return;

		if ( PickupSound is not null )
			Sound.Play( PickupSound, WorldPosition );

		GameObject.Destroy();
	}

	private bool Give( IDamageable target )
	{
		bool taken = Always;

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
