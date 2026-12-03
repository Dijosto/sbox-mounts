using Sandbox;

namespace UnrealEngine2.Postal2.Weapons;

public sealed class Fists : MeleeWeapon
{
	public record struct Punch( string Clip, float Duration, float Contact, float Variation, int Damage );

	[Property] public Punch[] Punches { get; set; }
	[Property] public SoundFile[] PunchSounds { get; set; }
	[Property] public float PlayerDamageScale { get; set; }
	bool right;

	public override void PrimaryAttack()
	{
		int index = (right ? 2 : 0) + Game.Random.Int( 0, 1 );
		right = !right;
		ThrowPunch( Punches[index] );
	}

	public override void SecondaryAttack() => ThrowPunch( Punches[4] );

	void ThrowPunch( Punch punch )
	{
		Damage = punch.Damage * (Owner.IsValid() ? PlayerDamageScale : 1);
		StartSwing( punch.Clip, punch.Duration, punch.Contact, Game.Random.Float( 0, punch.Variation ) );
	}

	protected override SoundFile GetBodySound( bool secondary ) => Game.Random.FromArray( PunchSounds );
}
