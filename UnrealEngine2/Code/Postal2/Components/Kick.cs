using Sandbox;

namespace UnrealEngine2.Postal2.Weapons;

public sealed class Kick : MeleeWeapon
{
	[Property] public float Momentum { get; set; }
	[Property] public float DisplayFov { get; set; }

	bool kicking;
	protected override float ViewFov( float aspect ) => DisplayFov;
	public override bool CanSecondaryAttack() => false;

	public override void PrimaryAttack()
	{
		kicking = true;
		base.PrimaryAttack();
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		kicking &= NextPrimaryFire > 0;
		if ( ViewModel.IsValid() ) ViewModel.GetComponent<BaseWeaponModel>().Renderer.RenderOptions.Overlay = kicking;
	}

	protected override void ApplyHit( SceneTraceResult hit )
	{
		float scale = Owner is { IsOnGround: false } ? 2 : Owner is { IsDucking: true } ? 1f / 3 : 1;
		ShootBullet( hit, Damage * scale, Momentum * scale, ["melee", "blunt"], hitboxTags: false );
	}

	protected override void OnHolstered()
	{
		kicking = false;
		base.OnHolstered();
	}
}
