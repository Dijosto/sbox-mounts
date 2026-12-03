using Sandbox;

namespace UnrealEngine2.Postal2.Weapons;

public partial class Firearm
{
	[Property] public GameObject CatViewPrefab { get; set; }
	[Sync( SyncFlags.FromHost ), Change( nameof( OnCatChanged ) )] public bool CatAttached { get; private set; }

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
		if ( CatPickup.TakeOne( Inventory ) ) CatAttached = true;
	}

	private void OnCatChanged( bool previous, bool attached )
	{
		if ( !ViewModel.IsValid() ) return;
		DestroyViewModel();
		CreateViewModel();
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
