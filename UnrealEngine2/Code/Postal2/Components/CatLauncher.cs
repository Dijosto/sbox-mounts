using Sandbox;

namespace UnrealEngine2.Postal2.Weapons;

public sealed class CatLauncher : Weapon
{
	public enum FireMode : byte { Cat, BouncyCat, CatNado, Grenade, BouncyGrenade }

	[Sync( SyncFlags.FromHost )] public FireMode Mode { get; private set; }
	[Property] public SoundFile SwitchSound { get; set; }

	[Property] public GameObject Projectile { get; set; }
	[Property] public GameObject CatNado { get; set; }
	[Property] public Vector3 Offset { get; set; }
	[Property] public float SpeedVariation { get; set; }
	[Property] public float LaunchDelay { get; set; }
	TimeUntil? release;
	TimeUntil nextShot;

	public override void PrimaryAttack()
	{
		float extra = Game.Random.Float( 0, SpeedVariation );
		WeaponModel?.Renderer?.Animation.Parameters.TrySet( "fire_speed_extra", extra );
		SetNextFire( FireTweenDuration + PrimaryDelay / (1 + extra) );
		ShootEffects();
		BeginShot( extra );
	}

	[Rpc.Host( NetFlags.OwnerOnly )]
	void BeginShot( float extra )
	{
		if ( !IsActive || release.HasValue || nextShot > 0 || !float.IsFinite( extra ) || extra < 0 || extra > SpeedVariation ) return;
		release = FireTweenDuration + LaunchDelay / (1 + extra);
		nextShot = FireTweenDuration + PrimaryDelay / (1 + extra);
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( !Networking.IsHost || release is not { } delay || delay > 0 ) return;
		release = null;
		if ( !IsActive ) return;
		var aim = AimRay;
		var rotation = Rotation.LookAt( aim.Forward );
		var origin = aim.Position + rotation * Offset;
		var player = Holder as PlayerController;
		var center = player is null ? Attacker.WorldPosition : player.WorldTransform.PointToWorld( Vector3.Up * player.CurrentHeight * 0.5f );
		var hit = Scene.Trace.Ray( center, origin ).IgnoreGameObjectHierarchy( Attacker ).WithoutTags( "trigger" ).Run();
		if ( (hit.Hit || hit.StartedSolid) && (hit.Body is null || hit.Body.BodyType == PhysicsBodyType.Static) ) return;
		float radius = player?.BodyRadius ?? 0;
		var cat = (Mode == FireMode.CatNado ? CatNado : Projectile).Clone( origin + aim.Forward * radius + Vector3.Up * (radius * 0.5f), rotation );
		if ( Mode == FireMode.CatNado ) cat.GetComponent<DervishCat>().Launch();
		else cat.GetComponent<CatProjectile>().Launch( Attacker, player?.Velocity ?? Vector3.Zero, Mode );
		cat.NetworkSpawn();
	}

	protected override void OnHolstered()
	{
		release = null;
		base.OnHolstered();
	}

	public override void SecondaryAttack() => CycleMode();

	[Rpc.Host( NetFlags.OwnerOnly )]
	void CycleMode()
	{
		if ( !IsActive || nextShot > 0 ) return;
		Mode = Mode == FireMode.BouncyGrenade ? FireMode.Cat : Mode + 1;
		PlaySwitchSound();
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void PlaySwitchSound()
	{
		if ( Application.IsDedicatedServer || SwitchSound is null ) return;
		var sound = Sound.PlayFile( SwitchSound );
		if ( sound.IsValid() ) sound.Position = WorldPosition;
	}
}
