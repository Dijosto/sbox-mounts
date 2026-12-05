using Sandbox;
using System;
using System.Collections.Generic;

namespace Unity.BloonsTD6;

/// <summary>
/// What a monkey throws. It flies straight, or out in a curve and back, and hits the bloons it meets
/// until it has hit as many as it can.
/// </summary>
[Title( "Monkey Projectile" ), Category( "Bloons TD 6" ), Icon( "north_east" )]
public sealed class Projectile : Component
{
	// A projectile the game gives no time in the air flies a little past its monkey's range.
	const float PastRange = 1.15f;

	// The widest a returning projectile's curve can be narrower than the monkey's range.
	const float NarrowestCurve = 0.5f;

	// A picture this thin from front to back stands upright.
	const float Upright = 0.01f;

	MonkeyKind kind;
	GameModel.Tower stats;
	GameObject thrower;
	Vector3 heading, from, centre;
	float flown, reach, pierce, speed;
	readonly HashSet<Bloon> met = [];
	readonly List<Bloon> born = [];

	internal static void Throw( Monkey monkey, Vector3 from, Vector3 heading, Bloon target )
	{
		var kind = monkey.Definition;
		var model = Model.Load( $"mount://{BloonsTD6Mount.MountIdent}/{kind.ProjectileModel}" );
		var thrown = new GameObject( false, kind.Projectile ) { WorldPosition = from, NetworkMode = NetworkMode.Object };
		thrown.Flags |= GameObjectFlags.NotSaved;
		if ( model is not null && !model.IsError )
		{
			// Most are pictures lying flat, pointing the way they fly. One drawn upright is turned to the camera.
			var picture = new GameObject( thrown, true, "Model" );
			picture.AddComponent<ModelRenderer>().Model = model;
			if ( model.Bounds.Size.x < Upright ) picture.AddComponent<FaceCamera>();
		}

		var projectile = thrown.AddComponent<Projectile>();
		var stats = kind.Stats;
		projectile.kind = kind;
		projectile.stats = stats;
		projectile.thrower = monkey.GameObject;
		projectile.from = from;
		projectile.heading = heading;
		projectile.pierce = stats.Hit.Pierce;
		projectile.speed = kind.Speed * BloonsTD6Mount.Scale;
		float range = stats.Range * BloonsTD6Mount.Scale;
		projectile.reach = stats.Lifespan > 0 ? projectile.speed * stats.Lifespan : range * PastRange;
		if ( kind.Returns )
		{
			// Round a circle that leaves the monkey and passes through the bloon aimed at.
			float across = Math.Clamp( from.Distance( target.WorldPosition ), range * NarrowestCurve, range );
			projectile.centre = from + heading * (across / 2);
			projectile.reach = MathF.PI * across;
		}
		projectile.Face( heading );
		thrown.Enabled = true;
		thrown.NetworkSpawn( true, null );
	}

	void Face( Vector3 direction )
	{
		float turns = flown / speed * kind.Spin;
		WorldRotation = Rotation.LookAt( direction.WithZ( 0 ) ) * Rotation.FromYaw( turns * 360 );
	}

	protected override void OnUpdate()
	{
		if ( !Networking.IsHost || kind is null ) return;

		float step = speed * Time.Delta;
		float width = stats.Hit.Radius * BloonsTD6Mount.Scale;
		var before = WorldPosition;
		flown += step;
		Vector3 after, direction;
		if ( kind.Returns )
		{
			float radius = from.Distance( centre );
			var turned = Rotation.FromAxis( Vector3.Up, flown / radius * (180 / MathF.PI) );
			after = centre + turned * (from - centre);
			direction = (after - before).Normal;
		}
		else
		{
			after = before + heading * step;
			direction = heading;
		}
		WorldPosition = after;
		Face( direction );

		foreach ( var bloon in Scene.GetAll<Bloon>() )
		{
			if ( pierce <= 0 ) break;
			if ( met.Contains( bloon ) || !Passes( before, after, bloon.WorldPosition, bloon.Radius + width ) ) continue;
			if ( bloon.Stats is null || (bloon.IsCamo && !kind.SeesCamo) ) continue;
			if ( stats.Blast is not null )
			{
				Burst( after );
				break;
			}
			Hit( bloon, stats.Hit );
		}
		foreach ( var bloon in born ) met.Add( bloon );
		born.Clear();
		if ( pierce <= 0 || flown >= reach ) GameObject.Destroy();
	}

	void Hit( Bloon bloon, GameModel.Hit hit )
	{
		met.Add( bloon );
		pierce--;
		// What can't be hurt still stops a projectile that has nothing left.
		bloon.Hurt( hit.Damage, hit.CantPop, thrower, born );
	}

	void Burst( Vector3 at )
	{
		float radius = stats.Blast.Radius * BloonsTD6Mount.Scale;
		pierce = stats.Blast.Pierce;
		var caught = new List<Bloon>();
		foreach ( var bloon in Scene.GetAll<Bloon>() )
		{
			if ( bloon.WorldPosition.Distance( at ) <= radius + bloon.Radius ) caught.Add( bloon );
		}
		foreach ( var bloon in caught )
		{
			if ( pierce <= 0 ) break;
			if ( !bloon.IsCamo || kind.SeesCamo ) Hit( bloon, stats.Blast );
		}
		pierce = 0;
		Burst( at, radius );
	}

	[Rpc.Broadcast( NetFlags.HostOnly | NetFlags.Unreliable )]
	static void Burst( Vector3 at, float radius ) => Sounds.Play( Sounds.Explosion, at );

	/// <summary>
	/// Whether a step from one point to another comes within a radius of a centre.
	/// </summary>
	static bool Passes( Vector3 from, Vector3 to, Vector3 centre, float radius )
	{
		var step = to - from;
		float length = step.LengthSquared;
		float along = length > 0 ? Math.Clamp( Vector3.Dot( centre - from, step ) / length, 0, 1 ) : 0;
		return (from + step * along).DistanceSquared( centre ) <= radius * radius;
	}
}
