using Sandbox;
using Sandbox.Npcs;
using Sandbox.Npcs.Schedules;
using System.Linq;

namespace UnrealEngine2.Postal2.Npcs;

public sealed partial class MountedPawn : BaseCombatWeapon.IEvents
{
	[Property] public string FarFirearm { get; set; }
	[Property] public string CloseFirearm { get; set; }
	[Property] public float WeaponChangeDistance { get; set; }
	[Property] public float FleeBelowHealth { get; set; }
	[Property] public float HolsterFrequency { get; set; }
	[Property] public bool DrawWeaponWhenIdle { get; set; }
	[Property] public bool Authority { get; set; }
	[Property] public bool FriendOfAuthority { get; set; }
	[Property] public bool Animal { get; set; }
	[Property] public bool Police { get; set; }
	GameObject opponent;
	GameObject warningTarget;
	BaseNpcInventory inventory;

	internal bool HasViolentWeapon => FarFirearm is not null || GetComponent<BaseNpcInventory>()?.Items.Any(
		item => item is BaseCombatWeapon && item is not Weapons.Weapon { Violent: false } ) == true;

	bool HasUsableWeapon => FarFirearm is not null || CarriedWeapon().IsValid();

	static bool CanFightWith( BaseCombatWeapon weapon ) => weapon is { UsableByNpcs: true }
		&& (weapon is Weapons.Firearm || weapon is Weapons.MeleeWeapon { PawnFiringMode: "SHOVEL1" or "BATON1" or "BASEBALLBAT1", Violent: true });

	BaseCombatWeapon CarriedWeapon()
	{
		if ( !inventory.IsValid() ) inventory = GetComponent<BaseNpcInventory>();
		if ( !inventory.IsValid() ) return null;
		if ( inventory.ActiveItem is BaseCombatWeapon active && CanFightWith( active ) ) return active;
		return inventory.Items.OfType<BaseCombatWeapon>().FirstOrDefault( CanFightWith );
	}

	internal Ray MeleeAim( Vector3 fireOffset )
	{
		var origin = EyePosition + WorldRotation * fireOffset;
		return new Ray( origin, opponent.IsValid() ? (CalculateAimPoint( opponent ) - origin).Normal : WorldRotation.Forward );
	}

	void TossWeapon()
	{
		if ( GetComponent<BaseNpcInventory>() is not { ActiveItem: BaseCombatWeapon weapon } items ) return;
		var path = weapon.GameObject.PrefabInstanceSource;
		items.Drop( weapon );
		if ( !weapon.IsValid() || weapon.Inventory.IsValid() ) return;

		var agent = GetComponent<NavMeshAgent>();
		weapon.WorldRotation = WorldRotation;
		weapon.WorldPosition = WorldPosition + Vector3.Up * (agent.Height * 0.5f + agent.Radius) + WorldRotation.Forward * (0.3f * agent.Radius);
		if ( weapon.GetComponent<Rigidbody>() is { } body )
			body.Velocity = (WorldRotation.Forward * 500 + Vector3.Up * 220) * Units.InchesPerUnit;

		// The loadout lazily creates its weapons. Remove this one so drawing again can't recreate it.
		if ( CloseFirearm == path ) CloseFirearm = null;
		if ( FarFirearm == path ) FarFirearm = CloseFirearm;
		WeaponChangeDistance = 0;
	}

	void DrawFirearm()
	{
		if ( FarFirearm is { } path ) EquipWeapon( path );
		else if ( CarriedWeapon() is { } carried && inventory.ActiveItem != carried ) inventory.Switch( carried );
	}

	BaseSchedule SelectGunfight()
	{
		if ( pendingSideStep is { } step )
		{
			pendingSideStep = null;
			if ( IsLiveTarget( step.Target ) && step.Target == opponent ) return step;
		}
		if ( opponent is null )
		{
			warningTarget = null;
			return null;
		}
		if ( !inventory.IsValid() ) inventory = GetComponent<BaseNpcInventory>();
		if ( !IsLiveTarget( opponent ) )
		{
			inventory?.Switch( null, allowHolster: true );
			opponent = null;
			return null;
		}

		var active = inventory?.ActiveItem as BaseCombatWeapon;
		float threshold = WeaponChangeDistance;
		if ( active.IsValid() ) threshold *= active.GameObject.PrefabInstanceSource == CloseFirearm ? 1.2f : 0.8f;
		var path = WorldPosition.Distance( opponent.WorldPosition ) < threshold ? CloseFirearm : FarFirearm;
		if ( path is null )
		{
			active = CarriedWeapon();
			if ( !active.IsValid() )
			{
				danger = opponent;
				opponent = null;
				return null;
			}
			if ( active != inventory.ActiveItem ) inventory.Switch( active );
		}
		else if ( !active.IsValid() || active.GameObject.PrefabInstanceSource != path )
		{
			active = EquipWeapon( path );
			if ( !active.IsValid() ) return null;
		}
		if ( ActiveSchedule is WarnPeopleSchedule warning && warning.Target == opponent ) return warning;
		if ( warningTarget != opponent )
		{
			if ( SafeDistance > 0 ) GetComponent<CarriedAccessories>()?.Drop();
			warningTarget = opponent;
			if ( active is Weapons.Weapon && WarnPeople > 0 && Game.Random.Float() < WarnPeople && WarnBystanders() is { } shout ) return shout;
		}
		var engage = GetSchedule<CombatEngageSchedule>();
		if ( ActiveSchedule != engage )
		{
			if ( ActiveSchedule is ClearShotSchedule moving ) return moving;
			var clearShot = !Stationary && active is Weapons.Firearm ? CheckLineOfFire() : null;
			ReportDrawnWeapon();
			if ( clearShot is not null ) return clearShot;
		}
		engage.Target = opponent;
		engage.Weapon = active;
		engage.EngageSpeed = Movement.RunSpeed;
		return engage;
	}

	BaseCombatWeapon EquipWeapon( string path )
	{
		if ( path is null ) return null;
		if ( !inventory.IsValid() ) inventory = GetComponent<BaseNpcInventory>();
		var item = inventory.Items.FirstOrDefault( i => i.GameObject.PrefabInstanceSource == path ) ?? inventory.Pickup( path );
		if ( item is not BaseCombatWeapon weapon ) return null;
		if ( inventory.ActiveItem != weapon ) inventory.Switch( weapon );
		return weapon;
	}

	public override Relationship GetRelationship( GameObject other )
	{
		if ( other.IsValid() && other == opponent ) return new( Disposition.Hostile );
		if ( Zombie && CanHunt( other ) ) return new( Disposition.Hostile );
		if ( PlayerIsEnemy && SafeDistance > 0 && !Stationary && other.IsValid() && other.GetComponent<PlayerController>().IsValid() )
		{
			if ( !HasViolentWeapon ) return new( Disposition.Fearful );
			if ( WorldPosition.DistanceSquared( other.WorldPosition ) < RecognitionRange * RecognitionRange ) return new( Disposition.Hostile );
		}
		const float searchRadius = 512 * Units.InchesPerUnit;
		if ( other.IsValid() && HatesGang( other ) && WorldPosition.DistanceSquared( other.WorldPosition ) < searchRadius * searchRadius )
			return new( Disposition.Hostile );
		if ( Cat.IsValid() && other.IsValid() && CatchableCat.IsRunner( other ) ) return new( Disposition.Fearful );
		return base.GetRelationship( other );
	}

	void UpdateWeaponPose( BaseInventoryItem previous, BaseInventoryItem current )
	{
		if ( !Renderer.IsValid() ) return;
		var parameters = Renderer.Animation.Parameters;
		var weapon = current as BaseCombatWeapon;
		bool armed = weapon.IsValid() && weapon is not Weapons.Weapon { Violent: false }
			&& (FarFirearm is not null || CanFightWith( weapon ));
		if ( armed ) parameters.TrySet( "gun_style", weapon switch
		{
			Weapons.MeleeWeapon { PawnFiringMode: "SHOVEL1" } => 2f,
			Weapons.MeleeWeapon { PawnFiringMode: "BATON1" } => 3f,
			Weapons.MeleeWeapon { PawnFiringMode: "BASEBALLBAT1" } => 4f,
			_ => weapon.HoldType == WeaponHolds.Pistol ? 0f : 1f
		} );
		parameters.TrySet( "gun_weight", armed ? 1f : 0f );
	}

	void BaseCombatWeapon.IEvents.OnWeaponEvent( BaseCombatWeapon weapon, string name )
	{
		if ( !Renderer.IsValid() || (FarFirearm is null && !CanFightWith( weapon )) ) return;
		var parameters = Renderer.Animation.Parameters;
		if ( name == WeaponEvents.Deploy ) parameters.TryTrigger( "gun_draw" );
		if ( name == WeaponEvents.Attack && Animation.IsValid() && Animation.IsGrounded && (weapon is Weapons.MeleeWeapon || Animation.MoveVelocity.WithZ( 0 ).LengthSquared < 1) )
			parameters.TryTrigger( "gun_fire" );
		if ( name == WeaponEvents.Reload ) parameters.TryTrigger( "gun_reload" );
	}
}
