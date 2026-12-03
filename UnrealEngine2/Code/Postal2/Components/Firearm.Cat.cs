using Sandbox;

namespace UnrealEngine2.Postal2.Weapons;

public partial class Firearm
{
	[Property] public GameObject CatProjectilePrefab { get; set; }
	[Property] public GameObject CatViewPrefab { get; set; }
	[Property] public SoundFile CatFireSound { get; set; }
	[Property] public SoundFile CatAttachSound { get; set; }
	[Property] public int CatCapacity { get; set; }
	[Sync( SyncFlags.FromHost ), Change( nameof( OnCatChanged ) )] public int CatShotsLeft { get; private set; }
	public bool CatAttached => CatShotsLeft > 0;

	protected override void OnControl()
	{
		if ( CatViewPrefab.IsValid() && Input.Down( "use" ) && Input.Pressed( "reload" ) )
		{
			if ( NextPrimaryFire <= 0 && !IsReloading ) AttachCat();
			return;
		}
		base.OnControl();
	}

	[Rpc.Host( NetFlags.OwnerOnly )]
	private void AttachCat()
	{
		if ( CatAttached || !CatViewPrefab.IsValid() || !IsActive || IsReloading || !HasPrimaryAmmo() ) return;
		if ( CatCapacity <= 0 || !CatPickup.TakeOne( Inventory ) ) return;
		CatShotsLeft = CatCapacity;
		PlayCatAttachSound();
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	private void PlayCatAttachSound() => PlayEquipSound( CatAttachSound );

	protected virtual int AlternateCatShotCost => 1;

	[Rpc.Host( NetFlags.OwnerOnly )]
	protected void FireCatShot( bool alternate = false )
	{
		if ( !IsActive ) return;
		// A client can fire again before the final shot's detach has reached it.
		int cost = alternate && CatShotsLeft >= AlternateCatShotCost ? AlternateCatShotCost : 1;
		PlayCatShot( CatAttached ? CatCapacity - CatShotsLeft + cost : 0, alternate );
		if ( !CatAttached ) return;
		CatShotsLeft = HasPrimaryAmmo() || (UsesClips && Ammo1 > 0) ? CatShotsLeft - cost : 0;
		if ( CatAttached ) return;

		var aim = AimRay;
		var player = Holder as PlayerController;
		float radius = player?.BodyRadius ?? 0;
		var projectile = CatProjectilePrefab.Clone( aim.Project( 1.5f * radius ) + Vector3.Up * radius, Rotation.LookAt( aim.Forward ) );
		projectile.GetComponent<CatProjectile>().Launch( Attacker, player?.Velocity ?? Vector3.Zero, CatLauncher.FireMode.Cat );
		projectile.NetworkSpawn();
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	private void PlayCatShot( int shot, bool alternate )
	{
		PostWeaponEvent( WeaponEvents.Attack );
		if ( Application.IsDedicatedServer ) return;
		if ( alternate && WeaponModel is FirearmView view )
		{
			view.Cat?.Animation.Parameters.TryTrigger( "b_attack" );
			view.DoMuzzleEffect();
		}
		else WeaponModel?.OnAttack();
		if ( shot == 0 ) { PlayAttackSound(); return; }
		if ( CatFireSound is not null && Sound.PlayFile( CatFireSound, pitch: AttackSound.Pitch.Min + 0.03f * shot ) is { } sound && sound.IsValid() )
		{
			sound.Position = WorldPosition;
			sound.SpacialBlend = Network.IsOwner ? 0 : 1;
		}
	}

	private void OnCatChanged( int previous, int current )
	{
		if ( (previous > 0) == (current > 0) ) return;
		UpdateWorldCat();
		if ( !ViewModel.IsValid() ) return;
		DestroyViewModel();
		CreateViewModel();
	}

	protected override void CreateWorldModel()
	{
		base.CreateWorldModel();
		UpdateWorldCat();
	}

	void UpdateWorldCat()
	{
		if ( WorldModel.IsValid() && WorldModel.GetComponent<FirearmWorld>()?.Cat is { } cat && cat.IsValid() )
			cat.GameObject.Enabled = CatAttached;
	}

	protected override void CreateViewModel()
	{
		if ( !CatAttached ) { base.CreateViewModel(); return; }
		var normal = ViewModelPrefab;
		try
		{
			ViewModelPrefab = CatViewPrefab;
			base.CreateViewModel();
		}
		finally
		{
			ViewModelPrefab = normal;
		}
	}
}
