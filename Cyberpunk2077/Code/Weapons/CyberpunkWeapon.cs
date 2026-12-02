namespace Cyberpunk2077;

/// <summary>
/// A Cyberpunk 2077 firearm in the sandbox. It shoots like the sandbox's own weapons, aims down its sights while
/// attack2 is held, and is drawn in first person with the game's arms, weapon and clips (<see cref="WeaponModelBuilder"/>),
/// played by <see cref="CyberpunkWeaponView"/>.
/// </summary>
[Hide]
public abstract class CyberpunkWeapon : BaseCombatWeapon
{
	/// <summary>
	/// How much aiming narrows the view, and the spread of shots.
	/// </summary>
	const float AimFieldOfViewScale = 0.8f;
	const float AimSpreadScale = 0.2f;

	/// <summary>
	/// Seconds the view takes to narrow or widen.
	/// </summary>
	const float AimTime = 0.2f;

	float _aimBlend;
	readonly ViewModelMotion _motion = new();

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

	/// <summary>
	/// Whether the holder is aiming down the sights. Only known to the holder, who fires the shots.
	/// </summary>
	public bool IsAiming { get; private set; }

	public override Vector2 CurrentSpread => base.CurrentSpread * (IsAiming ? AimSpreadScale : 1);

	/// <summary>
	/// Where the weapon's sounds come from: the muzzle, or the listener when it's the local player's in first person.
	/// </summary>
	Vector3? SoundPosition => !IsProxy && Owner is { ThirdPerson: false } ? null : GetMuzzleTransform().Position;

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

	// attack2 aims rather than attacking
	protected override bool WantsSecondaryAttack() => false;

	protected override void Think()
	{
		base.Think();
		IsAiming = Input.Down( "attack2" ) && !IsReloading;
	}

	protected override void OnHolstered()
	{
		base.OnHolstered();
		IsAiming = false;
		_aimBlend = 0;
	}

	protected override void ModifyCamera( CameraComponent camera, ref CameraView view )
	{
		base.ModifyCamera( camera, ref view );

		_aimBlend = _aimBlend.Approach( IsAiming && Owner is { ThirdPerson: false } ? 1 : 0, Time.Delta / AimTime );
		view.FieldOfView *= MathX.Lerp( 1, AimFieldOfViewScale, Sandbox.Utility.Easing.EaseInOut( _aimBlend ) );
	}

	protected override void PlaceViewModel( CameraComponent camera, in CameraView view )
	{
		base.PlaceViewModel( camera, in view );

		if ( ViewModel.IsValid() && Owner is { } owner )
			ViewModel.WorldTransform = ViewModel.WorldTransform.ToWorld( _motion.Offset( owner, view.Rotation, _aimBlend ) );
	}

	// Gone by the time the sights are halfway up
	public override void DrawCrosshair( Painter painter, Vector2 center ) =>
		WeaponCrosshair.Draw( painter, center, SpreadBloom, 1 - Math.Clamp( _aimBlend * 2, 0, 1 ) );

	public override void DryFire()
	{
		base.DryFire();
		WeaponSounds.Play( Definition.Sound( "dry_fire" ), SoundPosition );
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

		var renderer = go.AddComponent<SkinnedModelRenderer>();
		renderer.Model = model;
		var weaponModel = go.AddComponent<BaseWeaponModel>();
		weaponModel.Renderer = renderer;

		go.Enabled = true;
		FireFromMuzzle( weaponModel );
		WorldModel = go;
	}

	/// <summary>
	/// Have a weapon model's shots and flashes come from its muzzle attachment. The weapons have no bone for their
	/// ejection port, so they don't throw brass, which would come out of the model's origin.
	/// </summary>
	internal static void FireFromMuzzle( BaseWeaponModel weaponModel )
	{
		weaponModel.EjectBrass = null;
		weaponModel.Renderer.CreateAttachments = true;
		weaponModel.MuzzleGameObject = weaponModel.Renderer.GetAttachmentObject( WeaponModelBuilder.MuzzleAttachment );
	}

	protected override void OnShootEffects( ShotEffect shot )
	{
		base.OnShootEffects( shot );
		if ( !shot.NoEvents ) WeaponSounds.Play( Definition.Sound( "fire_single" ), SoundPosition );
	}
}
