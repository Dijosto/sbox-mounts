namespace Cyberpunk2077;

/// <summary>
/// A Cyberpunk 2077 firearm in the sandbox. It shoots like the sandbox's own weapons, and is drawn in first person with
/// the game's arms, weapon and clips (<see cref="WeaponModelBuilder"/>), played by <see cref="CyberpunkWeaponView"/>.
/// </summary>
[Hide]
public abstract class CyberpunkWeapon : BaseCombatWeapon
{
	internal abstract WeaponDefinition Definition { get; }

	/// <summary>
	/// Seconds a reload takes with rounds left in the magazine, and with it empty; the length of the game's clips.
	/// </summary>
	internal abstract float PartialReloadTime { get; }
	internal abstract float EmptyReloadTime { get; }

	/// <summary>
	/// Fire rate, magazine, damage and how it's held.
	/// </summary>
	internal abstract void Configure();

	/// <summary>
	/// Whether the next deploy is the first since this weapon was picked up, which plays the longer first draw.
	/// </summary>
	internal bool FirstDeploy { get; set; } = true;

	internal void Setup()
	{
		DisplayName = Definition.Title;
		UsesAmmo = true;
		UsesClips = true;
		Configure();
		ReloadTime = PartialReloadTime;
	}

	protected override async Task OnLoad()
	{
		await base.OnLoad();

		// Clients need the game's models for weapons the host spawned
		if ( !Networking.IsHost ) await Sandbox.Mounting.Directory.Mount( GameMount.MountIdent );
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();

		// The pickup's own model, while it's lying around
		if ( GetComponent<SkinnedModelRenderer>( true ) is { } loose ) loose.Enabled = !IsHeld;

		// An empty magazine takes the longer reload; the time is read when a reload starts
		if ( !IsReloading ) ReloadTime = Clip1 == 0 ? EmptyReloadTime : PartialReloadTime;
	}

	protected override void CreateViewModel()
	{
		if ( ViewModel.IsValid() || IsProxy || Holder is not PlayerController ) return;
		if ( Model.Load( WeaponDefinition.MountPath( Definition.ViewModelPath, "vmdl" ) ) is not { IsError: false } model ) return;

		var go = new GameObject( GameObject, false, DisplayName );
		go.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved | GameObjectFlags.Absolute;
		go.Tags.Add( "firstperson", "viewmodel" );

		var renderer = go.AddComponent<SkinnedModelRenderer>();
		renderer.Model = model;
		renderer.UseAnimGraph = false;
		renderer.RenderType = ModelRenderer.ShadowRenderType.Off;
		renderer.RenderOptions.Game = false;
		renderer.RenderOptions.Overlay = true;

		var view = go.AddComponent<CyberpunkWeaponView>();
		view.Renderer = renderer;
		view.Weapon = this;

		go.Enabled = true;
		ViewModel = go;
	}

	protected override void CreateWorldModel()
	{
		DestroyWorldModel();
		if ( !HolderRenderer.IsValid() ) return;
		if ( Model.Load( WeaponDefinition.MountPath( Definition.WorldModelPath, "vmdl" ) ) is not { IsError: false } model ) return;

		// The model has its grip at the origin and points down +X, as hold bones expect
		var go = new GameObject( HolderRenderer.GetBoneObject( HoldBone ) ?? GameObject, false, DisplayName );
		go.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
		go.AddComponent<SkinnedModelRenderer>().Model = model;
		go.Enabled = true;
		WorldModel = go;
	}

	protected override void OnShootEffects( ShotEffect shot )
	{
		base.OnShootEffects( shot );
		if ( !shot.NoEvents ) WeaponSounds.Play( Definition.FireSound, GetMuzzleTransform().Position );
	}
}
