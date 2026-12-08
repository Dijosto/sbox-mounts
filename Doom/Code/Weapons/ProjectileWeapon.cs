namespace Doom;

public abstract class ProjectileWeapon : Weapon
{
	protected virtual int AmmoCost => 1;
	[Property] public string ProjectilePath { get; set; }

	[Rpc.Host( NetFlags.OwnerOnly )]
	protected void Launch( Vector3 direction )
	{
		if ( !IsActive || !Attacker.IsValid() || ProjectilePath is null || !(direction.LengthSquared is > 0.99f and < 1.01f) ) return;
		if ( HasPrimaryAmmo() && TakePrimaryAmmo( AmmoCost ) ) Projectile.Launch( ProjectilePath, Attacker, new Ray( AimRay.Position, direction ) );
	}
}
