using Sandbox;
using Sandbox.Animation;

namespace UnrealEngine2.Postal2.Weapons;

internal sealed record BeanBagSetup( string Mesh, float Scale, float Speed, float TossZ, Vector3 Acceleration, float Radius, float Lifetime,
	float Damage, float MultiplayerDamage, float Momentum, string BodySound, string WallSound, Vector3 Offset, string ImpactPath )
{
	public BeanBagLauncher Create( GameObject root, string mount, FirearmData data )
	{
		var launcher = root.AddComponent<BeanBagLauncher>();
		launcher.BagModel = Model.Load( $"{mount}/models/{Mesh}.vmdl" );
		launcher.BagScale = Scale;
		launcher.Speed = Speed * Units.InchesPerUnit;
		launcher.TossZ = TossZ * Units.InchesPerUnit;
		launcher.Acceleration = Acceleration.WithY( -Acceleration.y ) * Units.InchesPerUnit;
		launcher.Radius = Radius * Units.InchesPerUnit;
		launcher.Lifetime = Lifetime;
		launcher.ImpactDamage = Damage;
		launcher.MultiplayerDamage = MultiplayerDamage;
		launcher.ImpactForce = Momentum * Units.InchesPerUnit;
		launcher.BodySound = SoundFile.Load( $"{mount}/sounds/{BodySound}.vsnd" );
		launcher.WallSound = SoundFile.Load( $"{mount}/sounds/{WallSound}.vsnd" );
		launcher.ImpactPuff = GameObject.GetPrefab( $"{mount}/{ImpactPath}" );
		launcher.FireOffset = Offset.WithY( -Offset.y ) * Units.InchesPerUnit;
		var clip = Clip.Load( $"{mount}/{data.ViewModel}/Shoot1.anim" );
		launcher.ReleaseTime = Base.AnimationNotify.TimeOf( clip, "Notify_ThrowBag" ) / data.ShootSpeed;
		return launcher;
	}
}
