using Sandbox;
using System;

namespace UnrealEngine2.Postal2.Weapons;

public sealed partial class BoxLauncher : PlayerController.IEvents
{
	[Property] public SoundEvent SwitchSound { get; set; }
	[Sync( SyncFlags.FromHost )] bool cameraMode { get; set; }
	[Sync( SyncFlags.FromHost )] LaunchedBox controlled { get; set; }
	[Sync] internal Vector2 Steering { get; private set; }

	public override bool CanSecondaryAttack() => !controlled.IsValid() && base.CanSecondaryAttack();
	public override void SecondaryAttack() => SwitchMode();

	[Rpc.Host( NetFlags.OwnerOnly )]
	void SwitchMode()
	{
		if ( !IsActive || controlled.IsValid() || release.HasValue ) return;
		cameraMode = !cameraMode;
		PlaySwitch();
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void PlaySwitch()
	{
		if ( !Application.IsDedicatedServer ) GameObject.PlaySound( SwitchSound );
	}

	void PlayerController.IEvents.PreInput()
	{
		if ( IsProxy || !IsActive || !controlled.IsValid() ) return;
		var move = Input.AnalogMove;
		Steering = new( Math.Sign( move.y ), -Math.Sign( move.x ) );
		Input.AnalogMove = default;
		if ( Input.Pressed( "jump" ) )
		{
			Input.ReleaseAction( "jump" );
			Steering = default;
			ExitCamera();
		}
		else if ( Input.Pressed( "use" ) )
		{
			Input.ReleaseAction( "use" );
			ActivateBox();
		}
	}

	[Rpc.Host( NetFlags.OwnerOnly )]
	void ActivateBox()
	{
		if ( IsActive && controlled.IsValid() ) controlled.BlowUp();
	}

	[Rpc.Host( NetFlags.OwnerOnly )]
	void ExitCamera() => StopControl();

	void StopControl()
	{
		if ( controlled.IsValid() ) controlled.GameObject.Destroy();
		controlled = null;
	}

	protected override void ModifyCamera( CameraComponent camera, ref CameraView view )
	{
		if ( !controlled.IsValid() ) return;
		var focus = controlled.WorldPosition + Vector3.Up * controlled.Radius;
		view.Position = Scene.Trace.Ray( focus, focus - view.Rotation.Forward * (15 * controlled.Radius) )
			.IgnoreGameObjectHierarchy( controlled.GameObject ).WithoutTags( "trigger" ).Run().EndPosition;
	}
}
