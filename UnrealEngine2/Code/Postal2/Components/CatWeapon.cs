using Sandbox;

namespace UnrealEngine2.Postal2.Weapons;

public abstract class CatWeapon : Weapon
{
	[Property] public GameObject CatViewPrefab { get; set; }
	[Property] public string CatAttachSoundPath { get; set; }
	[Property] public int CatCapacity { get; set; }
	[Sync( SyncFlags.FromHost ), Change( nameof( OnCatChanged ) )] public int CatShotsLeft { get; protected set; }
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
	private void PlayCatAttachSound() => PlayHolderSound( CatAttachSoundPath );

	protected virtual void OnCatChanged( int previous, int current )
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
