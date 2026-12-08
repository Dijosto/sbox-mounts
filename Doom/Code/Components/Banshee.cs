namespace Doom;

public sealed class Banshee : Monster
{
	[Property] public float UnitScale { get; set; }
	protected override float CorpseLifetime => 28f / 35;
	private TimeUntil nextCry;

	internal override int Frame( int tic, bool moving ) => PainUntil > 0 ? 3 : moving ? tic / 6 % 3 : tic / 10 % 2;

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( !Networking.IsHost || Health <= 0 ) return;
		if ( !Enemy.IsValid() ) nextCry = 36f / 35;
		else if ( nextCry <= 0 )
		{
			MapAudio.Play( AlertSound, WorldPosition );
			nextCry = 36f / 35;
		}
	}

	internal void Detonate()
	{
		if ( Health <= 0 ) return;
		var damage = Explosion( GameObject, 100 );
		RadiusDamage.ApplyDamage( new Sphere( WorldPosition, 8 * UnitScale ), damage, 0, ignore: GameObject );
		((IDamageable)this).OnDamage( damage );
	}

	protected override GameObject CreateRagdoll()
	{
		var corpse = base.CreateRagdoll();
		if ( Networking.IsHost && corpse.IsValid() ) _ = ExplodeOnDeath( corpse, UnitScale );
		return corpse;
	}

	private static async Task ExplodeOnDeath( GameObject corpse, float scale )
	{
		await GameTask.DelaySeconds( 4f / 35 );
		if ( corpse.IsValid() ) RadiusDamage.ApplyDamage( new Sphere( corpse.WorldPosition, 128 * scale ), Explosion( corpse, 128 ), 0 );
	}

	private static DamageInfo Explosion( GameObject source, float damage )
	{
		var hit = new DamageInfo { Attacker = source, Weapon = source, Damage = damage, Position = source.WorldPosition, Origin = source.WorldPosition };
		hit.Tags.Add( "explosion" );
		return hit;
	}
}

public sealed class BansheeAttack : MonsterAttack
{
	public override void PrimaryAttack()
	{
		if ( Networking.IsHost && Holder is Banshee banshee ) banshee.Detonate();
	}
}
