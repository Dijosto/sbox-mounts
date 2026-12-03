using Sandbox;

namespace UnrealEngine2.Postal2.Weapons;

public class Firearm : Weapon
{
	[Property] public Vector3 FireOffset { get; set; }
	public override Ray AimRay
	{
		get
		{
			if ( Holder is not PlayerController player ) return base.AimRay;
			var eye = player.EyeTransform;
			return new Ray( eye.Position + eye.Rotation * FireOffset, eye.Rotation.Forward );
		}
	}

	[Property] public float? SinglePlayerSpread { get; set; }
	public override Vector2 CurrentSpread => !Networking.IsActive && SinglePlayerSpread is { } spread
		? (Vector2.One * spread + Ballistics.SpreadGrowth * SpreadBloom) * SpreadScale : base.CurrentSpread;

	[Property] public float ShootSpeedVariation { get; set; }

	[Property] public bool WaitForFireAnimation { get; set; }

	protected override void OnShootImpact( in ShotEffect shot )
	{
		if ( shot.Hit && PrimaryAmmoType is BulletAmmo ammo && shot.HitObject.IsValid() )
		{
			var target = shot.HitObject;
			var prop = target.GetComponentInParent<Prop>();
			if ( prop is { IsStatic: false } )
			{
				ammo.HitProp( shot.HitPosition, shot.Normal );
				return;
			}
			if ( prop is { IsStatic: true } || target.IsStatic || target.GetComponentInParent<Collider>() is { Static: true } )
			{
				ammo.HitWall( shot.HitPosition, shot.Normal );
				return;
			}
		}
		base.OnShootImpact( shot );
	}

	public override void PrimaryAttack()
	{
		if ( IsHeld && !TakePrimaryAmmo() ) return;
		SetFireAnimationSpeed();
		FireVolley( Ballistics.Pellets );
	}

	protected void FireVolley( int pellets, bool suppressEvents = false )
	{
		var shot = Ballistics;
		var hits = ShootBullets( pellets, CurrentSpread, shot.Range, shot.Radius, shot.Damage, shot.Force );
		var volley = new ShotEffect[hits.Length];
		for ( int i = 0; i < hits.Length; i++ )
		{
			var hit = hits[i];
			volley[i] = new( hit.EndPosition, hit.Hit, hit.Normal, hit.GameObject, hit.Surface, hit.StartPosition, NoEvents: suppressEvents || i > 0 );
		}
		TimeSinceShoot = 0;
		ShootEffects( volley );
	}

	protected float SetFireAnimationSpeed()
	{
		if ( ShootSpeedVariation <= 0 ) return 1;
		float extra = Game.Random.Float( 0, ShootSpeedVariation );
		if ( WaitForFireAnimation ) SetNextPrimaryFire( PrimaryDelay / (1 + extra) );
		if ( ViewModel.IsValid() && WeaponModel?.Renderer is { } renderer )
			renderer.Animation.Parameters.TrySet( "fire_speed_extra", extra );
		return 1 + extra;
	}
}
