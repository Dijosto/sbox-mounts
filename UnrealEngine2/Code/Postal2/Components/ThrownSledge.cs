using Sandbox;

namespace UnrealEngine2.Postal2.Weapons;

public sealed class ThrownSledge : ThrownMeleeWeapon
{
	protected override void OnImpact( SceneTraceResult hit )
	{
		bool hitActor = hit.GameObject.GetComponentInParent<IDamageable>() is not null;
		if ( !hitActor && System.MathF.Abs( hit.Normal.z ) < 0.5f && System.MathF.Abs( Vector3.Dot( velocity.Normal, hit.Normal ) ) < 0.4f )
		{
			PlayImpact( hit.HitPosition, hit.Normal, true, false, bounceSound, Game.Random.Float( 0.96f, 1.04f ) );
			velocity = Vector3.Reflect( velocity, hit.Normal );
			return;
		}
		// Multiplayer uses the wall sample for actor hits too.
		bool body = hitActor && !Networking.IsActive;
		PlayImpact( hit.HitPosition, hit.Normal, !body, !hitActor || body, body ? bodySound : wallSound, Game.Random.Float( 0.96f, 1.04f ) );
		BaseCombatWeapon.ShootBullet( hit, damage, momentum, shooter, GameObject, ["melee", "blunt"], hitboxTags: false );
		if ( hitActor )
		{
			AddBlood( hit );
			velocity *= -0.5f;
			velocity.z += Game.Random.Float( 0, 100 ) * Units.InchesPerUnit;
		}
		// The stock pickup takes half the remaining velocity, with a sideways scatter and upward toss.
		var launch = velocity * 0.5f;
		launch += new Vector3( launch.y, -launch.x, 0 ) * Game.Random.Float( -1, 1 );
		launch.z = System.MathF.Abs( launch.z + Game.Random.Float( 0, 800 ) * Units.InchesPerUnit );
		Drop( launch );
	}
}
