using Sandbox;

namespace UnrealEngine2.Postal2.Weapons;

public partial class Hands : Weapon
{
	public record struct Gesture( string Clip, float Duration, float SpeedVariation );
	[Property] public Gesture SingleGesture { get; set; }
	[Property] public Gesture DoubleGesture { get; set; }
	[Property] public Gesture MultiplayerPrimary { get; set; }
	[Property] public Gesture MultiplayerSecondary { get; set; }

	public override bool CanSecondaryAttack() => Networking.IsActive && base.CanSecondaryAttack();
	public override void PrimaryAttack()
	{
		Play( Networking.IsActive ? MultiplayerPrimary : Game.Random.Float() <= 0.05f ? DoubleGesture : SingleGesture );
		if ( Networking.IsActive ) PlaySignal( false );
	}
	public override void SecondaryAttack()
	{
		Play( MultiplayerSecondary );
		PlaySignal( true );
	}

	void Play( Gesture gesture )
	{
		float speed = 1 + Game.Random.Float( 0, gesture.SpeedVariation );
		SetNextFire( FireTweenDuration + gesture.Duration / speed );
		if ( WeaponModel?.Renderer is { } renderer )
		{
			if ( gesture.SpeedVariation > 0 ) renderer.Animation.Parameters.TrySet( "gesture_speed", speed );
			renderer.Animation.Parameters.TryTrigger( gesture.Clip );
		}
	}
}
