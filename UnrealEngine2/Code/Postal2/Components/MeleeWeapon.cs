using Sandbox;
using Sandbox.Npcs;
using System.Collections.Generic;

namespace UnrealEngine2.Postal2.Weapons;

public class MeleeWeapon : Weapon
{
	public record struct SwingAnimation( string Trigger, float Duration, float Contact, float Variation );
	[Property] public SwingAnimation[] PrimarySwings { get; set; }
	[Property] public SwingAnimation[] SecondarySwings { get; set; }
	[Property] public float TraceDeviation { get; set; }
	[Property] public float PlayerRange { get; set; }
	[Property] public float NpcRange { get; set; }
	[Property] public float Damage { get; set; }
	[Property] public float? MultiplayerDamage { get; set; }
	[Property] public float PrimaryContact { get; set; }
	[Property] public float SecondaryContact { get; set; }
	[Property] public float SpeedVariation { get; set; }
	public record struct WallEffects( GameObject Smoke, GameObject Dirt, GameObject Sparks, bool SoundAtContact, float SparkChance = 0.15f );
	[Property] public WallEffects WallImpact { get; set; }
	[Property] public bool CuttingAlternate { get; set; }
	[Property] public SoundFile ImpactSound { get; set; }
	[Property] public SoundFile BodySound { get; set; }
	[Property] public SoundFile AlternateBodySound { get; set; }
	[Property] public SoundEvent AlternateSwingSound { get; set; }

	TimeUntil? contact;
	protected bool Alternate { get; private set; }

	public override void PrimaryAttack() => Swing( false );
	public override void SecondaryAttack() => Swing( true );

	void Swing( bool secondary )
	{
		Alternate = secondary;
		if ( (secondary ? SecondarySwings : PrimarySwings) is { Length: > 0 } swings )
		{
			var swing = PickSwing( swings );
			StartSwing( swing.Trigger, swing.Duration, swing.Contact, Game.Random.Float( 0, swing.Variation ) );
			return;
		}
		float extra = secondary ? 0 : Game.Random.Float( 0, SpeedVariation );
		StartSwing( secondary ? "b_attack2" : "b_attack", secondary ? SecondaryDelay : PrimaryDelay, secondary ? SecondaryContact : PrimaryContact, extra );
	}

	protected virtual SwingAnimation PickSwing( SwingAnimation[] swings ) => Game.Random.FromArray( swings );

	protected void StartSwing( string trigger, float duration, float hitTime, float extra, float tween = 0 )
	{
		SetNextFire( tween + duration / (1 + extra) );
		contact = tween + hitTime / (1 + extra);
		PlaySwing( trigger, extra, Alternate );
	}

	[Rpc.Broadcast( NetFlags.OwnerOnly )]
	protected void PlaySwing( string trigger, float extra, bool secondary )
	{
		PostWeaponEvent( WeaponEvents.Attack );
		if ( Application.IsDedicatedServer ) return;
		if ( WeaponModel?.Renderer is { } renderer )
		{
			renderer.Animation.Parameters.TrySet( "fire_speed_extra", extra );
			renderer.Animation.Parameters.TryTrigger( trigger );
		}
		var sound = secondary ? AlternateSwingSound ?? AttackSound : AttackSound;
		if ( sound is not null && GameObject.PlaySound( sound ) is { } handle && handle.IsValid() && Network.IsOwner )
			handle.SpacialBlend = 0;
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( contact is not { } time || time > 0 ) return;
		contact = null;
		if ( !IsHeld ) return;
		Strike();
	}

	protected virtual void Strike()
	{
		var ray = AimRay;
		float reach = Owner.IsValid() ? PlayerRange : NpcRange;
		var direction = ray.Forward * reach;
		if ( TraceDeviation > 0 )
		{
			// The stock swing varies the trace endpoint independently along each view axis.
			var aim = Rotation.LookAt( ray.Forward );
			direction += aim.Right * Game.Random.Float( -TraceDeviation, TraceDeviation ) + aim.Up * Game.Random.Float( -TraceDeviation, TraceDeviation );
		}
		var direct = BulletTrace( new Ray( ray.Position, direction.Normal ), direction.Length, 0 ).Run();
		var struck = new HashSet<Component>();
		if ( direct.Hit )
		{
			if ( ImpactTarget( direct.GameObject ) is { } target ) struck.Add( target );
			Hit( direct );
		}

		// The swing also covers a sphere halfway along the direct trace.
		var sweep = new Sphere( ray.Project( reach * 0.5f ), reach * 0.5f );
		foreach ( var obj in Scene.FindInPhysics( sweep ) )
		{
			if ( !obj.IsValid() || ImpactTarget( obj ) is not { } target || struck.Contains( target ) || target.GameObject == Attacker ) continue;
			if ( target is Prop { IsStatic: true } || target is BaseNpc npc && npc.GetDisposition( Attacker ) == Disposition.Friendly ) continue;
			// Unreal tests the actor's center, even when its collision extends into the swing.
			var point = target.GameObject.GetComponent<Collider>()?.GetWorldBounds().Center ?? target.WorldPosition;
			if ( point.DistanceSquared( sweep.Center ) >= sweep.Radius * sweep.Radius ) continue;
			var offset = point - ray.Position;
			var side = BulletTrace( new Ray( ray.Position, offset.Normal ), offset.Length + 1, 0 ).Run();
			if ( !side.Hit || ImpactTarget( side.GameObject ) != target ) continue;
			struck.Add( target );
			Hit( side );
		}
	}

	static Component ImpactTarget( GameObject obj ) => obj?.GetComponentInParent<IDamageable>() as Component ?? obj?.GetComponentInParent<Rigidbody>();

	protected virtual void Hit( SceneTraceResult hit )
	{
		var npc = hit.GameObject?.GetComponentInParent<BaseNpc>();
		bool pawn = npc.IsValid() || hit.GameObject?.GetComponentInParent<PlayerController>() is not null;
		ApplyHit( hit );
		if ( !pawn ) PlayImpact( Impact.Solid, hit.HitPosition, hit.Normal );
		else if ( Alternate ) PlayImpact( Impact.AlternateBody, BodyImpactPosition( hit ) );
		else if ( !CuttingAlternate || npc is not null && (!npc.IsValid() || npc.Health <= 0) ) PlayImpact( Impact.Body, BodyImpactPosition( hit ) );
	}

	protected virtual void ApplyHit( SceneTraceResult hit ) => ShootBullet( hit, Networking.IsActive ? MultiplayerDamage ?? Damage : Damage, 0, Alternate && CuttingAlternate ? ["melee", "slash"] : ["melee", "blunt"], hitboxTags: false );

	enum Impact : byte { Solid, Body, AlternateBody }

	void PlayImpact( Impact impact, Vector3 position, Vector3 normal = default )
	{
		bool wall = impact == Impact.Solid && WallImpact.Smoke.IsValid();
		PresentImpact( (byte)impact, position, normal, wall && Game.Random.Float() < 0.3f, wall && Game.Random.Float() < WallImpact.SparkChance );
	}

	[Rpc.Broadcast( NetFlags.OwnerOnly )]
	void PresentImpact( byte kind, Vector3 position, Vector3 normal, bool dirt, bool sparks )
	{
		if ( Application.IsDedicatedServer ) return;
		if ( (Impact)kind == Impact.Solid )
		{
			if ( WallImpact.Smoke.IsValid() )
			{
				var rotation = Rotation.LookAt( normal );
				WallImpact.Smoke.Clone( position, rotation );
				if ( dirt ) WallImpact.Dirt.Clone( position, rotation );
				if ( sparks ) WallImpact.Sparks.Clone( position, rotation );
				if ( Networking.IsActive || !WallImpact.SoundAtContact ) position = WorldPosition;
			}
			else if ( !CuttingAlternate ) position = WorldPosition;
		}
		var sound = (Impact)kind switch { Impact.Solid => ImpactSound, Impact.Body => GetBodySound( false ), Impact.AlternateBody => GetBodySound( true ), _ => null };
		if ( sound is null ) return;
		var handle = Sound.PlayFile( sound, 1, Game.Random.Float( 0.96f, 1.04f ) );
		if ( handle.IsValid() ) handle.Position = position;
	}

	protected virtual SoundFile GetBodySound( bool secondary ) => secondary ? AlternateBodySound : BodySound;
	protected virtual Vector3 BodyImpactPosition( SceneTraceResult hit ) => WorldPosition;

	protected override void OnHolstered()
	{
		contact = null;
		base.OnHolstered();
	}
}
