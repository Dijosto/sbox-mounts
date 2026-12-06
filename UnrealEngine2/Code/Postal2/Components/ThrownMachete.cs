using Sandbox;
using Sandbox.Npcs;

namespace UnrealEngine2.Postal2.Weapons;

public sealed class ThrownMachete : Component
{
	public record struct FlightSettings( float Speed, float MaxSpeed, float Spin, float Radius, float FlightInterval, int Intervals, float SeekInterval,
		float ReturnAcceleration, float ReturnRatio, float MaxReturnRatio, float Height, int BounceLimit );
	[Property] public FlightSettings Flight { get; set; }
	public record struct HitSettings( float Damage, float MultiplayerDamage, float Momentum );
	[Property] public HitSettings Impact { get; set; }

	[Property] public GameObject BounceEffect { get; set; }
	[Property] public GameObject StickEffect { get; set; }
	[Property] public GameObject SmokeEffect { get; set; }
	[Property] public SoundFile WallSound { get; set; }

	[Property] public Vector2 AlertSize { get; set; }
	GameObject thrower, pickup, lastPawn, alert;
	internal Machete Weapon { get; set; }
	PlayerController player;
	Vector3 velocity, acceleration;
	float elapsed, seekTime, returnTime;
	int bounces;

	internal void Launch( GameObject owner, Vector3 direction, GameObject pickupPrefab )
	{
		thrower = owner;
		pickup = pickupPrefab;
		returnTime = 0.2f + Flight.Intervals * Flight.FlightInterval;
		player = owner.GetComponent<PlayerController>();
		float forwardSpeed = player.IsValid() ? System.MathF.Max( 0, Vector3.Dot( player.Velocity, direction ) ) : 0;
		velocity = direction * (Flight.Speed + 0.4f * forwardSpeed);
		WorldRotation = Rotation.LookAt( -velocity );
		if ( AlertSize.x <= 0 || AlertSize.y <= 0 ) return;

		alert = new GameObject( GameObject, false, "Projectile alert" ) { NetworkMode = NetworkMode.Never };
		alert.Tags.Add( "trigger" );
		alert.WorldRotation = Rotation.Identity;
		var trigger = alert.AddComponent<HullCollider>();
		trigger.IsTrigger = true;
		trigger.Type = HullCollider.PrimitiveType.Cylinder;
		trigger.Radius = AlertSize.x;
		trigger.Height = 2 * AlertSize.y;
		trigger.OnObjectTriggerEnter = other => other.GetComponentInParent<Npcs.MountedPawn>()?.NoticeSwing( thrower, WorldPosition, projectile: true );
		alert.Enabled = true;
	}

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost || thrower is null ) return;
		if ( !thrower.IsValid() ) { GameObject.Destroy(); return; }
		float dt = Time.Delta;
		if ( elapsed <= returnTime && elapsed + dt > returnTime ) lastPawn = null;
		elapsed += dt;
		float returning = elapsed - returnTime;
		if ( returning > 0 )
		{
			var target = player.IsValid() ? (thrower.WorldPosition + player.EyeTransform.Position) * 0.5f : thrower.WorldPosition;
			var offset = target - WorldPosition;
			if ( offset.LengthSquared < 2.25f * Flight.Radius * Flight.Radius )
			{
				if ( Weapon.IsValid() )
					Weapon.Catch();
				else if ( pickup.IsValid() )
					thrower.GetComponent<BaseInventoryComponent>()?.Pickup( pickup );
				GameObject.Destroy();
				return;
			}
			seekTime += dt;
			if ( seekTime >= Flight.SeekInterval )
			{
				seekTime -= Flight.SeekInterval;
				float ratio = System.MathF.Min( Flight.MaxReturnRatio, Flight.ReturnRatio + 0.1f * System.MathF.Floor( returning / (3 * Flight.FlightInterval) ) );
				acceleration = offset.Normal * Flight.ReturnAcceleration;
				velocity = Vector3.Lerp( velocity, offset.Normal * velocity.Length, ratio );
			}
		}
		velocity += acceleration * dt;
		if ( Flight.MaxSpeed > 0 ) velocity = velocity.ClampLength( Flight.MaxSpeed );
		var bounds = new Vector3( Flight.Radius, Flight.Radius, Flight.Height );
		var trace = Scene.Trace.Box( new BBox( -bounds, bounds ), WorldPosition, WorldPosition + velocity * dt )
			.IgnoreGameObjectHierarchy( thrower ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger" ).UseHitboxes();
		if ( lastPawn.IsValid() ) trace = trace.IgnoreGameObjectHierarchy( lastPawn );
		var hit = trace.Run();
		WorldPosition = hit.EndPosition;
		if ( hit.Hit )
		{
			var pawn = (Component)hit.GameObject.GetComponentInParent<BaseNpc>() ?? hit.GameObject.GetComponentInParent<PlayerController>();
			bool blocked = pawn is Npcs.MountedPawn defender && defender.BlocksMeleeFrom( WorldPosition );
			bool damageable = !blocked && hit.GameObject.GetComponentInParent<IDamageable>() is not null;
			lastPawn = pawn?.GameObject;
			if ( damageable )
				BaseCombatWeapon.ShootBullet( hit, Networking.IsActive ? Impact.MultiplayerDamage : Impact.Damage, Impact.Momentum, thrower, GameObject, ["melee", "slash"], hitboxTags: false );
			if ( pawn is not null && !blocked ) return;
			if ( !damageable && ++bounces >= Flight.BounceLimit )
			{
				PlayWallImpact( hit.HitPosition, hit.Normal, true, true );
				if ( pickup.IsValid() )
				{
					var item = pickup.Clone( WorldPosition );
					var toss = velocity.WithZ( System.MathF.Abs( velocity.z + Game.Random.Float( 0, 500 ) * Units.InchesPerUnit ) );
					item.GetComponent<Rigidbody>().Velocity = toss;
					item.NetworkSpawn();
				}
				if ( Weapon.IsValid() ) Weapon.Inventory?.Remove( Weapon );
				GameObject.Destroy();
				return;
			}
			if ( returning < 0 )
			{
				// Floors and ceilings leave one outbound flight interval. Walls start the return immediately.
				float nextInterval = 0.2f + (System.MathF.Max( 0, System.MathF.Floor( (elapsed - 0.2f) / Flight.FlightInterval ) ) + 1) * Flight.FlightInterval;
				returnTime = !damageable && System.MathF.Abs( hit.Normal.z ) > 0.5f ? System.MathF.Min( returnTime, nextInterval ) : elapsed;
			}
			PlayWallImpact( hit.HitPosition, hit.Normal, false, damageable );
			velocity = Vector3.Reflect( velocity, hit.Normal );
			WorldRotation = Rotation.LookAt( -velocity );
		}
		WorldRotation = Rotation.FromYaw( Flight.Spin * dt ) * WorldRotation;
		if ( alert.IsValid() ) alert.WorldRotation = Rotation.Identity;
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void PlayWallImpact( Vector3 position, Vector3 normal, bool landed, bool playSound )
	{
		if ( Application.IsDedicatedServer ) return;
		var rotation = Rotation.LookAt( normal );
		(landed ? StickEffect : BounceEffect)?.Clone( position, rotation );
		if ( landed ) SmokeEffect?.Clone( position, rotation );
		if ( playSound && WallSound is not null && Sound.PlayFile( WallSound, pitch: landed ? Game.Random.Float( 0.96f, 1.04f ) : 1 ) is { } sound && sound.IsValid() )
			sound.Position = position;
	}
}
