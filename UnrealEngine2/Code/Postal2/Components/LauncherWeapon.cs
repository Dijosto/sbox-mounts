using Sandbox;
using System;

namespace UnrealEngine2.Postal2.Weapons;

public sealed class LauncherWeapon : Weapon
{
	[Property] public GameObject Projectile { get; set; }
	[Property] public SoundPointComponent FuelingSound { get; set; }
	[Sync( SyncFlags.FromHost )] bool fueling { get; set; }
	[Property] public Vector3 Offset { get; set; }
	[Property] public int InitialCost { get; set; }
	[Property] public float FuelRate { get; set; }
	[Property] public float ChargeModifier { get; set; }
	[Property] public float MaxCharge { get; set; }
	[Property] public float ReleaseDelay { get; set; }
	[Property] public GameObject Seeker { get; set; }
	[Property] public SoundEvent SeekerSound { get; set; }
	[Property] public int SeekerFuelMultiplier { get; set; }
	[Property] public float TraceDistance { get; set; }
	[Property] public GameObject TraditionalSeeker { get; set; }
	[Property] public SoundEvent TraditionalSound { get; set; }
	[Property] public SoundEvent ModernSound { get; set; }
	[Sync( SyncFlags.FromHost )] bool seeking { get; set; }
	[Property] public Texture Reticle { get; set; }
	[Property] public Color ReticleTint { get; set; }
	[Property] public float ReticleScale { get; set; }
	[Sync( SyncFlags.FromHost )] bool locked { get; set; }
	bool alternateCharge, traditional, secondaryDown;
	int taps;
	GameObject target;
	TimeSince lastLock;
	Vector3 projected;
	string heldInput;
	TimeSince started;
	int spent, initial;
	float charge;
	TimeUntil? release;
	TimeUntil nextCharge;
	Vector3 direction;

	public override bool CanPrimaryAttack() => heldInput is null && base.CanPrimaryAttack();
	public override bool CanSecondaryAttack() => heldInput is null && HasPrimaryAmmo() && base.CanSecondaryAttack();
	public override void PrimaryAttack() => Begin( false );
	public override void SecondaryAttack() => Begin( true );

	void Begin( bool alternate )
	{
		taps = 0;
		secondaryDown = false;
		heldInput = alternate ? "attack2" : "attack1";
		WeaponModel?.Renderer?.Animation.Parameters.TrySet( "charge_playback", Ammo1 > InitialCost ? 1f : 0f );
		WeaponModel?.Renderer?.Animation.Parameters.TryTrigger( alternate ? "b_attack2" : "b_attack" );
		StartFueling( alternate );
	}

	[Rpc.Host( NetFlags.OwnerOnly )]
	void StartFueling( bool alternate )
	{
		if ( !IsActive || spent > 0 || nextCharge > 0 || Ammo1 <= 0 ) return;
		initial = Math.Min( Ammo1, InitialCost );
		if ( !TakePrimaryAmmo( initial ) ) return;
		spent = initial;
		alternateCharge = alternate;
		seeking = false;
		target = null;
		charge = 0;
		started = 0;
		fueling = Ammo1 > 0;
	}

	protected override void Think()
	{
		if ( heldInput is null ) return;
		if ( Holder is PlayerController && Input.Down( heldInput ) )
		{
			if ( heldInput == "attack1" && seeking )
			{
				bool down = Input.Down( "attack2" );
				if ( secondaryDown && !down && ++taps == 2 )
				{
					taps = 0;
					SwitchSeeker();
				}
				secondaryDown = down;
			}
			return;
		}
		heldInput = null;
		WeaponModel?.Renderer?.Animation.Parameters.TryTrigger( "release_charge" );
		(WeaponModel as FirearmView)?.PlayMuzzleFlash();
		PostWeaponEvent( WeaponEvents.Attack );
		SetNextFire( PrimaryDelay );
		Release( AimRay.Forward );
	}

	[Rpc.Host( NetFlags.OwnerOnly )]
	void SwitchSeeker()
	{
		if ( !IsActive || !seeking || spent == 0 || release.HasValue ) return;
		traditional = !traditional;
		PlaySwitchSound( traditional );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void PlaySwitchSound( bool classic )
	{
		if ( !Application.IsDedicatedServer ) GameObject.PlaySound( classic ? TraditionalSound : ModernSound );
	}

	void Fuel()
	{
		if ( !fueling ) return;
		if ( Ammo1 <= 0 )
		{
			fueling = false;
			return;
		}
		float elapsed = Math.Min( started, MaxCharge );
		int cost = Math.Min( Ammo1, (int)(elapsed * FuelRate) - (spent - initial) );
		if ( cost > 0 && TakePrimaryAmmo( cost ) ) spent += cost;
		charge = Ammo1 > 0 ? elapsed : (spent - initial) / FuelRate;
		fueling = Ammo1 > 0 && elapsed < MaxCharge;
		if ( !alternateCharge && charge >= MaxCharge && Ammo1 > 0 )
		{
			seeking = true;
			PlaySeekerSound();
		}
	}

	[Rpc.Host( NetFlags.OwnerOnly )]
	void Release( Vector3 aim )
	{
		if ( !IsActive || spent == 0 || release.HasValue || !(aim.LengthSquared is > 0.99f and < 1.01f) ) return;
		Fuel();
		fueling = false;
		direction = aim;
		if ( seeking ) Track( aim );
		locked = false;
		nextCharge = PrimaryDelay;
		release = ReleaseDelay;
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( heldInput is not null && Ammo1 == 0 )
			WeaponModel?.Renderer?.Animation.Parameters.TrySet( "charge_playback", 0f );
		FuelingSound.Enabled = !Application.IsDedicatedServer && IsActive && fueling;
		if ( !Networking.IsHost || spent == 0 || !IsActive ) return;
		if ( release is not { } remaining )
		{
			Fuel();
			if ( seeking ) Track( AimRay.Forward );
			return;
		}
		if ( remaining > 0 ) return;
		var rotation = Rotation.LookAt( direction );
		var position = AimRay.Position + rotation * Offset;
		var center = Holder is PlayerController player ? player.WorldTransform.PointToWorld( Vector3.Up * player.CurrentHeight * 0.5f ) : Attacker.WorldPosition;
		var hit = Scene.Trace.Ray( center, position ).IgnoreGameObjectHierarchy( Attacker ).WithoutTags( "trigger" ).Run();
		if ( (hit.Hit || hit.StartedSolid) && (hit.Body is null || hit.Body.BodyType == PhysicsBodyType.Static) )
			Attacker.GetComponent<BaseInventoryComponent>()?.GiveAmmo( PrimaryAmmoType, spent );
		else
		{
			var prefab = seeking ? (traditional ? TraditionalSeeker : Seeker) : Projectile;
			var rocket = prefab.Clone( position, rotation );
			var flight = rocket.GetComponent<Rocket>();
			flight.Attacker = Attacker;
			if ( flight is SeekingRocket seeker ) seeker.Acquire( target, projected );
			flight.Launch( Holder is PlayerController owner ? owner.Velocity : Vector3.Zero, charge * ChargeModifier * (seeking ? SeekerFuelMultiplier : 1) );
			rocket.NetworkSpawn();
		}
		release = null;
		spent = 0;
		seeking = false;
	}

	void Track( Vector3 aim )
	{
		var hit = BulletTrace( new Ray( AimRay.Position, aim ), TraceDistance, 0 ).Run();
		projected = hit.EndPosition;
		if ( SeekingRocket.TargetFor( hit.GameObject, Attacker ) is { } pawn )
		{
			target = pawn;
			lastLock = 0;
		}
		else if ( lastLock > 1 ) target = null;
		locked = target.IsValid();
	}

	public override void DrawCrosshair( Painter painter, Vector2 center )
	{
		if ( Reticle is not { IsError: false } ) return;
		var size = new Vector2( Reticle.Width, Reticle.Height ) * ReticleScale;
		painter.Texture( Reticle, new Rect( center - size * 0.5f, size ), locked ? ReticleTint.WithAlpha( 1 ) : ReticleTint );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void PlaySeekerSound()
	{
		if ( !Application.IsDedicatedServer ) GameObject.PlaySound( SeekerSound );
	}

	protected override void OnHolstered()
	{
		heldInput = null;
		release = null;
		spent = 0;
		if ( Networking.IsHost ) locked = seeking = fueling = false;
		FuelingSound.Enabled = false;
		base.OnHolstered();
	}
}
