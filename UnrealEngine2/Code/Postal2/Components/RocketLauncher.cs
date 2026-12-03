using Sandbox;

namespace UnrealEngine2.Postal2.Weapons;

public abstract class RocketLauncher : Weapon
{
	[Property] public Vector3 Offset { get; set; }

	[Property] public SoundFile SeekerSound { get; set; }
	[Property] public float TraceDistance { get; set; }
	[Property] public Texture Reticle { get; set; }
	[Property] public Color ReticleTint { get; set; }
	[Property] public float ReticleScale { get; set; }
	[Sync( SyncFlags.FromHost )] protected bool ShowLock { get; set; }

	GameObject target;
	Vector3 projected;
	TimeSince lastLock;

	[Rpc.Broadcast( NetFlags.HostOnly )]
	protected void PlaySeekerSound()
	{
		if ( Application.IsDedicatedServer || SeekerSound is null ) return;
		var handle = Sound.PlayFile( SeekerSound );
		if ( handle.IsValid() ) handle.Position = Attacker.WorldPosition;
	}

	protected void ClearTarget()
	{
		target = null;
		ShowLock = false;
	}

	protected override void OnHolstered()
	{
		if ( Networking.IsHost ) ClearTarget();
		base.OnHolstered();
	}
	protected void Track( Vector3 aim )
	{
		var hit = BulletTrace( new Ray( AimRay.Position, aim ), TraceDistance, 0 ).Run();
		projected = hit.EndPosition;
		if ( SeekingRocket.TargetFor( hit.GameObject, Attacker ) is { } pawn )
		{
			target = pawn;
			lastLock = 0;
		}
		else if ( lastLock > 1 ) target = null;
		ShowLock = target.IsValid();
	}

	public override void DrawCrosshair( Painter painter, Vector2 center )
	{
		if ( Reticle is not { IsError: false } ) return;
		var size = new Vector2( Reticle.Width, Reticle.Height ) * ReticleScale;
		painter.Texture( Reticle, new Rect( center - size * 0.5f, size ), ShowLock ? ReticleTint.WithAlpha( 1 ) : ReticleTint );
	}

	protected bool LaunchRocket( GameObject prefab, Vector3 direction, float charge )
	{
		var rotation = Rotation.LookAt( direction );
		var position = AimRay.Position + rotation * Offset;
		var center = Holder is PlayerController player ? player.WorldTransform.PointToWorld( Vector3.Up * player.CurrentHeight * 0.5f ) : Attacker.WorldPosition;
		var hit = Scene.Trace.Ray( center, position ).IgnoreGameObjectHierarchy( Attacker ).WithoutTags( "trigger" ).Run();
		if ( (hit.Hit || hit.StartedSolid) && (hit.Body is null || hit.Body.BodyType == PhysicsBodyType.Static) ) return false;

		var rocket = prefab.Clone( position, rotation );
		var flight = rocket.GetComponent<Rocket>();
		flight.Attacker = Attacker;
		if ( flight is SeekingRocket seeker ) seeker.Acquire( target, projected );
		flight.Launch( Holder is PlayerController owner ? owner.Velocity : Vector3.Zero, charge );
		rocket.NetworkSpawn();
		return true;
	}
}
