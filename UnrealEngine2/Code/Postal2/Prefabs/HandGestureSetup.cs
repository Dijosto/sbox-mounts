using Sandbox;
using Sandbox.Animation;

namespace UnrealEngine2.Postal2.Weapons;

internal sealed record HandGestureSetup( string Model, float PrimarySpeed, float SecondarySpeed, float Variation, float DrawSpeed, bool HasCommandGestures ) : WeaponSetup
{
	public string[] Clips { get; } = HasCommandGestures ? ["pl_fuckyou", "pl_fuckyoutwice", "Point", "Stay"] : ["pl_fuckyou", "pl_fuckyoutwice"];
	public float Speed( string clip ) => clip is "Stay" or "pl_fuckyoutwice" ? SecondarySpeed : PrimarySpeed;

	public override Hands Create( GameObject root, string mount )
	{
		Clip Load( string name ) => Clip.Load( $"mount://{mount}/{Model}/{name}.anim" );
		var hands = root.AddComponent<Hands>();
		hands.UsesAmmo = false;
		hands.PrimaryAutomatic = hands.SecondaryAutomatic = false;
		hands.DeployTime = Load( "Load" ).Duration / DrawSpeed;
		Hands.Gesture Gesture( string name ) => new( name, Load( name ).Duration / Speed( name ), Variation / Speed( name ) );
		hands.SingleGesture = Gesture( "pl_fuckyou" );
		hands.DoubleGesture = Gesture( "pl_fuckyoutwice" );
		hands.MultiplayerPrimary = HasCommandGestures ? Gesture( "Point" ) : hands.SingleGesture;
		hands.MultiplayerSecondary = HasCommandGestures ? Gesture( "Stay" ) : hands.DoubleGesture;
		return hands;
	}
}
