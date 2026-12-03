using Sandbox;
using System;

namespace UnrealEngine2.Postal2.Weapons;

public sealed partial class PetitionClipboard
{
	[Property] public GameObject HandPrefab { get; set; }
	[Property] public Vector3 HandOffset { get; set; }
	[Property] public Hands.Gesture Finger { get; set; }
	[Property] public SpeechLine Insult { get; set; }

	GameObject hand;
	TimeUntil handTime;

	public override bool CanSecondaryAttack() => NextSecondaryFire <= 0 && IsActive;

	public override void SecondaryAttack()
	{
		SetNextFire( Finger.Duration / (1 + Finger.SpeedVariation) );
		FlipOff();
	}

	[Rpc.Host( NetFlags.OwnerOnly )]
	void FlipOff()
	{
		if ( !IsActive || !IsHeld || stage != Stage.Idle || next > 0 ) return;
		float speed = 1 + Game.Random.Float( Finger.SpeedVariation );
		next = MathF.Max( Finger.Duration / speed, Insult.Duration + 0.5f );
		ShowFinger( speed );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void ShowFinger( float speed )
	{
		PlayAt( Insult.Sound, AimRay.Position );
		if ( IsProxy || !ViewModel.IsValid() ) return;
		hand?.Destroy();
		hand = HandPrefab.Clone( new CloneConfig { Parent = ViewModel, StartEnabled = false } );
		hand.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		hand.Tags.Add( "firstperson", "viewmodel" );
		hand.LocalTransform = new Transform( HandOffset - ViewOffset, Rotation.Identity, new Vector3( 1, -1, 1 ) );
		hand.Enabled = true;
		var parameters = hand.GetComponent<BaseWeaponModel>().Renderer.Animation.Parameters;
		if ( Finger.SpeedVariation > 0 ) parameters.TrySet( "gesture_speed", speed );
		parameters.TryTrigger( Finger.Clip );
		handTime = Finger.Duration / speed;
	}
}
