using Sandbox;

namespace UnrealEngine2.Postal2.Weapons;

public sealed class DualFirearm : Firearm
{
	internal bool Powered => Inventory?.GetComponent<CaffeinergyEffect>() is { Active: true };
	[Property] public float DualFireTime { get; set; }
	protected override float CurrentFireTime => DualFireTime > 0 && Powered ? DualFireTime : base.CurrentFireTime;
	bool firingLeft;
	TimeUntil nextHeldLeftShot;
	FirearmView leftView;

	protected override string PrimaryTrigger => Powered ? "attack2" : base.PrimaryTrigger;
	protected override bool WantsSecondaryAttack() => Powered && Input.Down( "attack1" )
		&& (nextHeldLeftShot <= 0 || Input.Pressed( "attack1" ));
	public override bool CanSecondaryAttack() => Powered && base.CanSecondaryAttack();
	public override bool HasSecondaryAmmo() => HasPrimaryAmmo();

	public override Ray AimRay => firingLeft && Holder is PlayerController player
		? new Ray( player.EyeTransform.PointToWorld( FireOffset.WithY( -FireOffset.y ) ), player.EyeTransform.Rotation.Forward )
		: base.AimRay;

	public override void SecondaryAttack()
	{
		if ( !Powered || !TakePrimaryAmmo() ) return;
		float extra = Game.Random.Float( 0, ShootSpeedVariation );
		if ( HeldFireClipTime > 0 ) nextHeldLeftShot = FireTweenDuration + HeldFireClipTime / (1 + extra);
		var clipTime = CurrentFireTime;
		SetNextSecondaryFire( clipTime > 0 ? FireTweenDuration + clipTime / (1 + extra) : PrimaryDelay );
		firingLeft = true;
		try { FireVolley( Ballistics.Pellets, suppressEvents: true ); }
		finally { firingLeft = false; }
		PlayLeftShot( extra );
	}

	[Rpc.Broadcast( NetFlags.OwnerOnly )]
	void PlayLeftShot( float extra )
	{
		PostWeaponEvent( WeaponEvents.Attack );
		PlayAttackSound();
		if ( !leftView.IsValid() ) return;
		leftView.Renderer.Animation.Parameters.TrySet( "fire_speed_extra", extra );
		leftView.OnAttack();
	}

	protected override void PlaceViewModel( CameraComponent camera, in CameraView view )
	{
		base.PlaceViewModel( camera, view );
		if ( !ViewModel.IsValid() ) return;
		if ( !Powered )
		{
			if ( leftView.IsValid() ) leftView.GameObject.Destroy();
			return;
		}
		if ( leftView.IsValid() ) return;
		var left = ViewModelPrefab.Clone( new CloneConfig { Parent = ViewModel, StartEnabled = false } );
		left.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		left.Tags.Add( "firstperson", "viewmodel" );
		left.LocalTransform = new Transform( Vector3.Zero.WithY( -2 * ViewOffset.y ), Rotation.Identity, new Vector3( 1, -1, 1 ) );
		left.Enabled = true;
		leftView = left.GetComponent<FirearmView>();
		leftView?.OnDeploy();
	}
}
