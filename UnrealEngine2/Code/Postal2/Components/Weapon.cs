using Sandbox;

namespace UnrealEngine2.Postal2.Weapons;

public abstract class Weapon : BaseCombatWeapon
{
	public record struct SpeechLine( SoundFile Sound, float Duration );
	internal const float FireTweenDuration = 0.05f;
	[Property] public bool CanDrop { get; set; } = true;
	[Property] public Vector3 ViewOffset { get; set; }
	[Property] public SoundFile SelectSound { get; set; }
	[Property] public SoundFile HolsterSound { get; set; }
	[Property] public ModelRenderer PickupRenderer { get; set; }

	// A proxy's third-person camera belongs to the local viewer. Use the remote holder's eyes.
	public override Ray AimRay => Holder is PlayerController { IsProxy: true } player ? player.EyeTransform.ForwardRay : base.AimRay;

	[Property] public int? MultiplayerPickupAmmo { get; set; }

	protected override bool OnAdding( BaseInventoryComponent inventory )
	{
		if ( Networking.IsActive && !UsesClips && PrimaryAmmoType is not null && MultiplayerPickupAmmo is int count )
			StartingAmmo = count;
		return base.OnAdding( inventory );
	}

	protected override void OnAdded( BaseInventoryComponent inventory )
	{
		if ( UsesAmmo && PrimaryAmmoType is not null && inventory.GetAmmo( PrimaryAmmoType ) != int.MaxValue )
		{
			// A fresh pickup contributes its loose rounds even when another weapon has stocked this pool.
			inventory.GiveAmmo( PrimaryAmmoType, StartingAmmo );
			StartingAmmo = 0;
			MultiplayerPickupAmmo = null;
		}
		base.OnAdded( inventory );
	}

	protected Vector3 HolderCenter => Holder is PlayerController player
		? player.WorldTransform.PointToWorld( Vector3.Up * (player.CurrentHeight * 0.5f) )
		: Attacker.WorldPosition;

	protected bool HasProjectileClearance( Vector3 position )
	{
		var trace = Scene.Trace.Ray( position, HolderCenter ).IgnoreGameObjectHierarchy( Attacker ).WithoutTags( "trigger" ).Run();
		return !(trace.Hit || trace.StartedSolid) || trace.Body is { BodyType: not PhysicsBodyType.Static };
	}

	protected float StartTimedShot( float speedVariation )
	{
		float extra = Game.Random.Float( 0, speedVariation );
		WeaponModel?.Renderer?.Animation.Parameters.TrySet( "fire_speed_extra", extra );
		SetNextFire( FireTweenDuration + PrimaryDelay / (1 + extra) );
		ShootEffects();
		return extra;
	}

	internal static bool IsFlesh( Surface surface ) => surface is not null &&
		(surface.ResourcePath == "surfaces/flesh.surface" || surface.BaseSurface == "surfaces/flesh.surface" || surface.HasTag( "flesh" ));

	protected SceneTraceResult TraceWithDeviation( Ray ray, float reach, float deviation )
	{
		var direction = ray.Forward * reach;
		if ( deviation > 0 )
		{
			// The weapon varies the trace endpoint independently along each view axis.
			var aim = Rotation.LookAt( ray.Forward );
			direction += aim.Right * Game.Random.Float( -deviation, deviation ) + aim.Up * Game.Random.Float( -deviation, deviation );
		}
		return BulletTrace( new Ray( ray.Position, direction.Normal ), direction.Length, 0 ).Run();
	}

	protected virtual float ViewFov( float aspect ) => aspect <= 1.8f ? 23 * aspect + 36.333333f : 139.666666f - 99.555555f / aspect;

	protected override void PlaceViewModel( CameraComponent camera, in CameraView view )
	{
		base.PlaceViewModel( camera, view );
		if ( !ViewModel.IsValid() ) return;

		var rect = camera.ScreenRect;
		float aspect = rect.Height > 0 ? rect.Width / rect.Height : Screen.Aspect;
		// POSTAL 2 draws the weapon with a separate horizontal FOV that varies with aspect ratio.
		float fov = ViewFov( aspect );
		float tangent = System.MathF.Tan( (view.FieldOfView * 0.5f).DegreeToRadian() );
		if ( camera.FovAxis == CameraComponent.Axis.Vertical ) tangent *= aspect;
		float stretch = tangent / System.MathF.Tan( (fov * 0.5f).DegreeToRadian() );
		var scale = new Vector3( 1, stretch, stretch );
		var offset = ViewOffset;
		if ( aspect > 1.8f ) offset.z -= 2 * Units.InchesPerUnit;
		ViewModel.WorldScale = scale;
		ViewModel.WorldPosition += view.Rotation * (offset * scale);
	}

	protected override bool OnDrop() => CanDrop && base.OnDrop();

	protected override void OnEquipped()
	{
		PlayHolderSound( SelectSound );
		base.OnEquipped();
	}

	protected override void OnHolstered()
	{
		PlayHolderSound( HolsterSound );
		base.OnHolstered();
	}

	protected void PlayHolderSound( SoundFile sample )
	{
		if ( Application.IsDedicatedServer || sample is null ) return;
		var handle = Sound.PlayFile( sample );
		if ( handle.IsValid() ) handle.Position = Holder?.GameObject.WorldPosition ?? WorldPosition;
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( PickupRenderer.IsValid() ) PickupRenderer.Enabled = !IsHeld;
	}
}
