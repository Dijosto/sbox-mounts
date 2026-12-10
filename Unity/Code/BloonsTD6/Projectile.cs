using Sandbox;
using Unity.Base;
using Sandbox.Npcs;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Unity.BloonsTD6;

/// <summary>
/// What a monkey lets go, doing what the game's model says it does: it flies straight, or after its target,
/// or out in a curve and back, or is thrown to a place to lie there. It hits the bloons it meets until it
/// has hit as many as it can, and may make other projectiles as it does or when it is spent.
/// </summary>
[Title( "Monkey Projectile" ), Category( "Bloons TD 6" ), Icon( "north_east" )]
public sealed class Projectile : Component
{
	// A projectile the game gives no time in the air flies a little past its monkey's range, or this far
	// in the game's units if a monkey didn't throw it.
	const float PastRange = 1.15f, NoRange = 40;

	// The widest a returning projectile's curve can be narrower than the monkey's range, and how fast it
	// goes round, in the game's units a second: the game flies it along a path the mount doesn't read.
	const float NarrowestCurve = 0.5f, CurveSpeed = 300;

	// How fast a thrown thing crosses the ground where the game gives it no time, in the game's units
	// a second, and how high it rises for how far it goes.
	const float ThrowSpeed = 300, ThrowRise = 0.25f;

	// A face that leans no more than this from upright is a wall to bounce off.
	const float Steep = 0.7f;

	// A picture this thin from front to back stands upright.
	const float Upright = 0.01f;

	// A projectile can make another, which can make another: never this many deep.
	const int Deepest = 5;

	enum Flight { Straight, Curve, Thrown, Lying }

	/// <summary>
	/// The GUID of what it looks like now: a model, or an effect that plays for as long as it lasts.
	/// </summary>
	[Sync( SyncFlags.FromHost )] public string Art { get; set; }

	/// <summary>
	/// How much of it shows, from 1 down to 0 as it fades out at the end of its life.
	/// </summary>
	[Sync( SyncFlags.FromHost )] public float Showing { get; set; } = 1;

	/// <summary>
	/// How high above its path it is drawn now.
	/// </summary>
	[Sync( SyncFlags.FromHost )] public float Lift { get; set; }

	string dressed;
	float shown = 1;
	GameObject picture;

	GameModel.Projectile model;
	GameObject thrower;
	Bloon target;
	Flight flight;
	Vector3 heading, from, centre, goal;
	float flown, reach, pierce, speed, range, turned;
	// How far it goes the way it was aimed, up or down, before it goes on level.
	float levels = float.MaxValue;
	TimeSince made;
	int depth;
	// What a bloon trap has taken so far, and when it shuts once full.
	float eaten;
	TimeUntil? shuts;

	/// <summary>
	/// How many of what a tower threw, by name, are still out.
	/// </summary>
	internal static int Out( Scene scene, GameObject thrower, string id ) => scene.GetAll<Projectile>().Count( p => p.thrower == thrower && p.model?.Id == id );
	readonly HashSet<Bloon> met = [];
	// How many times it has gone on to another bloon, how long since it last let another projectile go, and whether it has.
	int bounced;
	float pulsed, forgot, refreshed, full;
	bool pulsedOnce;
	readonly HashSet<BaseNpc> wounded = [];
	readonly List<Bloon> born = [];

	/// <summary>
	/// The way one of the projectiles an emission lets go at once heads, given the way it is aimed.
	/// </summary>
	bool reflected;

	/// <summary>
	/// Turns it back the way it came, slower, as the Vortex does: only once.
	/// </summary>
	internal void Reflect( float damper )
	{
		if ( reflected || !Networking.IsHost ) return;
		reflected = true;
		heading = -heading;
		goal = WorldPosition + (WorldPosition - goal);
		target = null;
		flight = flight == Flight.Curve ? Flight.Straight : flight;
		speed *= damper > 0 ? damper : 1;
	}

	internal static Vector3 Heading( GameModel.Emission emission, int index, Vector3 aim )
	{
		float turn = emission.Kind switch
		{
			// A ring goes all round; fewer fan out about the aim.
			GameModel.Emit.Arc when emission.Spread >= 360 => emission.Spread * index / emission.Count,
			GameModel.Emit.Arc when emission.Count > 1 => emission.Spread * (index / (emission.Count - 1f) - 0.5f),
			GameModel.Emit.Random => Game.Random.Float( -0.5f, 0.5f ) * emission.Spread,
			_ => 0
		};
		return Rotation.FromYaw( turn ) * aim;
	}

	/// <summary>
	/// Whether a camo bloon is hidden from a projectile: from one that doesn't see them itself, unless the
	/// tower that threw it is helped to.
	/// </summary>
	// What it can't touch: camo it doesn't see, and what its filters leave out.
	/// <summary>
	/// What a bloon carries does to another that runs into it, if it may.
	/// </summary>
	internal static bool Prick( GameObject thrower, GameModel.Projectile model, Bloon bloon )
	{
		if ( bloon.Stats is null || bloon.Spent || bloon.Dying || Hidden( bloon, model, thrower ) || (model.PassesFrozen && bloon.IsFrozen) ) return false;
		Touch( thrower, model, bloon, bloon.WorldPosition, Vector3.Forward, null, 1 );
		return true;
	}

	static bool Hidden( Bloon bloon, GameModel.Projectile model, GameObject thrower ) => bloon.IsScrapped || (model.PassesFrozen && bloon.IsFrozen) || (bloon.IsCamo && !model.SeesCamo && !(thrower.IsValid() && thrower.GetComponent<Tower>() is { SeesAll: true })) || !model.Lets( bloon.Stats );

	/// <summary>
	/// Lets a projectile go. One that lands at once, or goes off where it is made, never takes shape: nor does
	/// one that would lie where it is let go, when what lets it go carries it about instead.
	/// </summary>
	internal static void Launch( GameObject thrower, GameModel.Projectile model, Vector3 from, Vector3 heading, Bloon target, Vector3 goal, float range, int depth, bool carried = false, float more = 0, bool flat = false )
	{
		if ( depth > Deepest ) return;
		if ( model.Linked is { } linked && range > 0 && linked.Drawn > 0 )
		{
			// One as wide as the tower reaches is drawn bigger by as much.
			float wide = range / BloonsTD6Mount.Scale + linked.Past, grown = wide / linked.Drawn;
			model = model with
			{
				Radius = wide,
				Linked = null,
				Effects = [.. model.Effects.Select( s => s with { Effect = s.Effect with { Scale = s.Effect.Scale * grown } } )],
				Emitted = model.Emitted is { } drawn ? drawn with { Scale = drawn.Scale * grown } : null
			};
		}
		if ( model.Pops is { } pop ) Shown( pop.Effect.Asset, pop.AtTower && thrower.IsValid() ? thrower.WorldPosition : from, Rotation.Identity, pop.Effect.Lifespan, pop.Effect.Scale );
		bool moves = model.Speed > 0 || model.Returns || model.Lobbed;
		if ( model.Instant )
		{
			// Lightning that something else makes goes for the nearest bloon it can jump to.
			if ( !target.IsValid() && model.Jumps > 0 ) target = Nearest( thrower, model, from, model.JumpRange * BloonsTD6Mount.Scale, null );
			var lands = target.IsValid() ? target.WorldPosition : goal;
			Bolt( model, from, lands );
			Strike( thrower, model, lands, heading, target, depth, more );
			Jump( thrower, model, target, lands, heading, depth );
			// What lasts where it lands and lets go of more while it lasts stays there for that: a Mermonkey's tentacles.
			// So does what lasts there hitting the bloons in it again and again: a Wall of Fire.
			bool burns = model.Forgets > 0 && model.Damages;
			if ( (model.Pulses is null && !burns) || model.Age <= GameModel.Projectile.Brief ) return;
			from = goal = lands;
			model = model with { Instant = false, Unchecked = !burns };
			moves = false;
		}
		// What falls to the ground lies falling until it lands, and goes off then if nothing says it lasts longer.
		if ( !moves && model.FallsFor > 0 && model.Age <= 0 ) model = model with { Age = model.FallsFor };
		if ( !moves && (carried || model.Age <= GameModel.Projectile.Brief) )
		{
			// A blow that doesn't fly lands towards what it is aimed at, at its height, as far out as still leaves it in range.
			float reach = Math.Min( from.WithZ( 0 ).Distance( goal.WithZ( 0 ) ), Math.Max( range - model.Radius * BloonsTD6Mount.Scale, 0 ) );
			Strike( thrower, model, depth == 0 && target.IsValid() ? (from + (goal - from).WithZ( 0 ).Normal * reach).WithZ( goal.z ) : from, heading, null, depth );
			return;
		}

		var thrown = new GameObject( false, model.Id ?? "Projectile" ) { WorldPosition = from, NetworkMode = NetworkMode.Object };
		thrown.Flags |= GameObjectFlags.NotSaved;
		var projectile = thrown.AddComponent<Projectile>();
		projectile.model = model;
		projectile.Art = projectile.Look( model.Pierce );
		projectile.thrower = thrower;
		projectile.target = target;
		projectile.from = from;
		projectile.goal = goal;
		projectile.heading = heading.WithZ( 0 ).IsNearZeroLength ? Vector3.Forward : heading;
		projectile.pierce = projectile.full = model.Pierce + more;
		projectile.range = range;
		projectile.flat = flat;
		projectile.depth = depth;
		projectile.made = 0;

		float scale = BloonsTD6Mount.Scale;
		if ( model.Returns )
		{
			// Round a circle that leaves the monkey and passes through the bloon aimed at.
			projectile.flight = Flight.Curve;
			projectile.speed = CurveSpeed * scale;
			float across = Math.Clamp( from.Distance( goal ), range * NarrowestCurve, Math.Max( range, 1 ) );
			projectile.centre = from + projectile.heading * (across / 2);
			projectile.reach = MathF.PI * across;
		}
		else if ( model.Lobbed )
		{
			projectile.flight = Flight.Thrown;
			float distance = from.Distance( goal );
			projectile.reach = Math.Max( distance, 1 );
			projectile.speed = model.LobTime > 0 ? projectile.reach / model.LobTime : (model.LobSpeed > 0 ? model.LobSpeed : ThrowSpeed) * scale;
		}
		else if ( model.Speed > 0 )
		{
			projectile.flight = Flight.Straight;
			projectile.speed = model.Speed * scale;
			// Aimed up or down at what it was thrown at, it goes on level once it has come as far: one that lasts
			// went on climbing into the sky or down into the ground.
			projectile.levels = from.WithZ( 0 ).Distance( goal.WithZ( 0 ) );
			projectile.reach = model.Flies is { } flies ? Game.Random.Float( flies.Least, MathF.Max( flies.Least, flies.Most ) ) * scale
				: model.Lifespan > 0 ? projectile.speed * model.Lifespan : range > 0 ? range * PastRange : NoRange * scale;
		}
		else
		{
			projectile.flight = Flight.Lying;
			// What falls comes down straight below where it was let go, to as high as the bloons go along the ground.
			if ( model.FallsFor > 0 ) projectile.goal = from.WithZ( goal.z );
		}
		if ( model.Emitted is { } emitted ) Shown( emitted.Asset, from, Rotation.LookAt( projectile.heading.WithZ( 0 ).IsNearZeroLength ? Vector3.Forward : projectile.heading.WithZ( 0 ) ), emitted.Lifespan, emitted.Scale );
		projectile.Size();
		projectile.Face( projectile.heading );
		thrown.Enabled = true;
		thrown.NetworkSpawn( true, null );
	}

	/// <summary>
	/// What a projectile does where it lands: to the bloon it was aimed at, if it had one, and to those
	/// near enough, for as many as it can hit. Then it is spent.
	/// </summary>
	static void Strike( GameObject thrower, GameModel.Projectile model, Vector3 at, Vector3 heading, Bloon aimedAt, int depth, float more = 0 )
	{
		float radius = model.Radius * BloonsTD6Mount.Scale;
		float pierce = model.Pierce + more;
		var caught = new List<Bloon>();
		if ( aimedAt.IsValid() ) caught.Add( aimedAt );
		if ( radius > 0 && Game.ActiveScene is { } scene )
		{
			foreach ( var bloon in scene.GetAll<Bloon>() )
			{
				if ( bloon == aimedAt || bloon.WorldPosition.WithZ( 0 ).Distance( at.WithZ( 0 ) ) > radius + bloon.Radius ) continue;
				// One that reaches only so far to either side of the way it is struck: a bloonscrapper's suction.
				var off = (bloon.WorldPosition - at).WithZ( 0 );
				if ( model.Cone > 0 && !heading.WithZ( 0 ).IsNearZeroLength && !off.IsNearZeroLength && Vector3.GetAngle( heading.WithZ( 0 ), off ) > model.Cone ) continue;
				caught.Add( bloon );
			}
		}
		// An acid splash that lands on no bloons lies there as a pool instead, if it does, or is gone.
		if ( model.Pool is not null && !caught.Any( b => b.IsValid() && b.Stats is not null && !b.Spent && !Hidden( b, model, thrower ) ) )
		{
			if ( model.Missed is { } pool ) Launch( thrower, pool, at, heading, null, at, 0, depth );
			return;
		}
		foreach ( var bloon in caught )
		{
			if ( pierce <= 0 ) break;
			if ( !bloon.IsValid() || bloon.Stats is null || bloon.Spent || Hidden( bloon, model, thrower ) ) continue;
			Tell( model, GameModel.When.Contact, bloon.WorldPosition, heading );
			Touch( thrower, model.WearsTargetOnly && bloon != aimedAt && model.WearDamage > 0 ? model with { WearDamage = 0 } : model, bloon, at, heading, null, depth );
			pierce -= model.Cost( bloon.Stats );
		}
		if ( model.Damages && Game.ActiveScene is { } all )
		{
			foreach ( var foe in Tower.Foes( all ).ToArray() )
			{
				if ( pierce <= 0 ) break;
				if ( Tower.Middle( foe, at ).Distance( at ) > radius + Tower.FoeRadius ) continue;
				Wound( thrower, model, foe );
				pierce--;
			}
		}
		Tell( model, GameModel.When.Spent, at, heading );
		Make( thrower, model, GameModel.When.Spent, at, heading, depth );
	}

	/// <summary>
	/// A beam from one place to another: it touches the bloons that lie along it, the nearest first, as many
	/// as it can pierce, and is drawn the length of the way.
	/// </summary>
	internal static void Beam( GameObject thrower, GameModel.Projectile model, GameModel.Emission line, Vector3 from, Vector3 to, float more )
	{
		if ( Game.ActiveScene is not { } scene || (to - from).IsNearZeroLength ) return;
		var along = (to - from).Normal;
		float length = from.Distance( to ), radius = model.Radius * BloonsTD6Mount.Scale;
		var caught = new List<(Bloon Bloon, float At)>();
		foreach ( var bloon in scene.GetAll<Bloon>() )
		{
			if ( bloon.Stats is null || bloon.Spent || Hidden( bloon, model, thrower ) ) continue;
			float at = Math.Clamp( Vector3.Dot( bloon.WorldPosition - from, along ), 0, length );
			if ( bloon.WorldPosition.Distance( from + along * at ) <= radius + bloon.Radius ) caught.Add( (bloon, at) );
		}
		caught.Sort( ( a, b ) => a.At.CompareTo( b.At ) );
		float pierce = model.Pierce + more;
		foreach ( var (bloon, _) in caught )
		{
			if ( pierce-- <= 0 ) break;
			if ( !bloon.IsValid() ) continue;
			Tell( model, GameModel.When.Contact, bloon.WorldPosition, along );
			Touch( thrower, model, bloon, bloon.WorldPosition, along, null, 0 );
		}
		if ( model.Damages )
		{
			foreach ( var foe in Tower.Foes( scene ).ToArray() )
			{
				if ( pierce-- <= 0 ) break;
				if ( Passes( from, to, Tower.Middle( foe, from ), Tower.FoeRadius + radius ) ) Wound( thrower, model, foe );
				else pierce++;
			}
		}
		// A line fired again and again is one beam held on while it fires, its ends with it: the game keeps them
		// shown as long as the line is, however long their own effects say.
		var owner = thrower.IsValid() ? thrower.Id : Guid.Empty;
		float on = line.BeamFor > 0 ? line.BeamFor * Overlap : 0;
		if ( line.Beam is not null ) Held( owner, line.Beam, from, to, on, line.BeamLength > 0 ? length / (line.BeamLength * BloonsTD6Mount.Scale) : 1, true );
		if ( line.AtStart is { } start )
		{
			if ( start.Lifespan >= Lasting ) Held( owner, start.Asset, to, from, on, start.Scale, false );
			else Shown( start.Asset, from, Rotation.LookAt( along ), start.Lifespan, start.Scale );
		}
		if ( line.AtEnd is { } end )
		{
			if ( end.Lifespan >= Lasting ) Held( owner, end.Asset, from, to, on, end.Scale, false );
			else Shown( end.Asset, to, Rotation.LookAt( along ), end.Lifespan, end.Scale );
		}
	}

	// An effect said to last this long lasts as long as what shows it; a held beam stays on a little past the
	// time it is drawn for, so one firing again on time is never seen to go out.
	const float Lasting = 1000, Overlap = 1.5f;

	[Rpc.Broadcast( NetFlags.HostOnly | NetFlags.Unreliable )]
	static void Held( Guid owner, string effect, Vector3 from, Vector3 to, float lifespan, float scale, bool drawn ) => GameEffect.Hold( owner, effect, from, to, lifespan, scale, drawn );


	/// <summary>
	/// Lightning that has landed forks: from each bloon it strikes it splits into as many bolts as it
	/// splits into, each to the nearest bloon near enough that it hasn't struck yet, and those fork again,
	/// for as many forkings as its pierce.
	/// </summary>
	static void Jump( GameObject thrower, GameModel.Projectile model, Bloon first, Vector3 at, Vector3 heading, int depth )
	{
		if ( model.Jumps <= 0 || Game.ActiveScene is null || !first.IsValid() ) return;
		var hit = new HashSet<Bloon> { first };
		float reach = model.JumpRange * BloonsTD6Mount.Scale;
		var reached = new List<Vector3> { at };
		for ( int forks = (int)MathF.Max( model.Pierce, 1 ); forks > 0 && reached.Count > 0; forks-- )
		{
			var next = new List<Vector3>();
			foreach ( var from in reached )
			{
				for ( int i = 0; i < model.Jumps; i++ )
				{
					if ( Nearest( thrower, model, from, reach, hit ) is not { } struck ) break;
					hit.Add( struck );
					var to = struck.WorldPosition;
					Bolt( model, from, to );
					Touch( thrower, model, struck, to, heading, null, depth );
					next.Add( to );
				}
			}
			reached = next;
		}
	}

	/// <summary>
	/// The bloon nearest a place within a distance that a projectile can touch, leaving out those given.
	/// </summary>
	static Bloon Nearest( GameObject thrower, GameModel.Projectile model, Vector3 at, float reach, HashSet<Bloon> besides )
	{
		if ( Game.ActiveScene is not { } scene ) return null;
		Bloon next = null;
		float least = reach;
		foreach ( var bloon in scene.GetAll<Bloon>() )
		{
			if ( (besides?.Contains( bloon ) ?? false) || bloon.Stats is null || bloon.Spent || bloon.Dying || Hidden( bloon, model, thrower ) ) continue;
			float away = bloon.WorldPosition.Distance( at );
			if ( away < least ) (next, least) = (bloon, away);
		}
		return next;
	}

	/// <summary>
	/// Draws lightning from one place to another, with the shortest of its pictures that reaches.
	/// </summary>
	static void Bolt( GameModel.Projectile model, Vector3 from, Vector3 to )
	{
		if ( model.Bolts.Length == 0 || (to - from).IsNearZeroLength ) return;
		float length = from.Distance( to ) / BloonsTD6Mount.Scale;
		int reaches = model.Bolts.Length - 1;
		for ( int i = 0; i < model.Bolts.Length && i < model.BoltLengths.Length; i++ )
		{
			if ( model.BoltLengths[i] < length ) continue;
			// There are a few of each length to pick from.
			int alike = 1;
			while ( i + alike < model.BoltLengths.Length && model.BoltLengths[i + alike] == model.BoltLengths[i] ) alike++;
			reaches = i + Game.Random.Next( alike );
			break;
		}
		Shown( model.Bolts[reaches], from, Rotation.LookAt( to - from ), model.BoltFor, 1 );
	}

	// How long a blow sends a bloon back over, and a shove: blown back quickly, shoved at once.
	const float BlownFor = 0.4f, ShovedFor = 0.1f;

	/// <summary>
	/// What knocks, blows or shoves a bloon back along the track does so: each by the bloon's kind.
	/// </summary>
	static void Pushes( GameModel.Projectile model, Bloon bloon )
	{
		bool blimp = bloon.IsBlimp;
		var tags = bloon.Stats.Tags;
		if ( model.Knocks is { } knock )
		{
			float share = blimp ? knock.Blimp : tags.Contains( "Lead" ) || tags.Contains( "Ceramic" ) ? knock.Heavy : knock.Light;
			if ( share > 0 ) bloon.Push( bloon.Pace * share * knock.For, bloon.Pace * share );
		}
		if ( model.Blows is { } blow && (!blimp || blow.Blimps) && Game.Random.Float() < blow.Chance
			&& (model.BlowsOnly.Length == 0 || model.BlowsOnly.Any( tags.Contains ) == model.BlowsOnlyThose) )
		{
			float far = Game.Random.Float( blow.Least, blow.Most ) * BloonsTD6Mount.Scale * (model.BlowsTag is { } tag && tags.Contains( tag ) ? model.BlowsShare : 1);
			bloon.Push( far, far / BlownFor );
		}
		if ( model.Shoves is { } shove && (blimp || !model.ShovesOnlyBlimps) )
		{
			float share = !blimp ? 1 : tags.Contains( "Zomg" ) || tags.Contains( "Bad" ) ? shove.Zomg : tags.Contains( "Ddt" ) ? shove.Ddt : tags.Contains( "Bfb" ) ? shove.Bfb : shove.Moab;
			float far = shove.By * share * BloonsTD6Mount.Scale;
			bloon.Push( far, far / ShovedFor );
		}
	}

	/// <summary>
	/// What a projectile does to an NPC that isn't of the game: the damage it does a bloon.
	/// </summary>
	static void Wound( GameObject thrower, GameModel.Projectile model, BaseNpc foe )
	{
		if ( !Networking.IsHost || !foe.IsValid() || !model.Damages ) return;
		((IDamageable)foe).OnDamage( new DamageInfo( model.Damage * Bloon.DamagePerLayer, thrower, thrower ) );
	}

	/// <summary>
	/// Has what goes round a tower hit the bloons it is on.
	/// </summary>
	internal static void Graze( GameObject thrower, GameModel.Projectile model, Vector3 at )
	{
		float width = model.Radius * BloonsTD6Mount.Scale;
		foreach ( var bloon in thrower.Scene.GetAll<Bloon>().ToArray() )
		{
			if ( bloon.Stats is null || bloon.Spent || Hidden( bloon, model, thrower ) || bloon.WorldPosition.WithZ( 0 ).Distance( at.WithZ( 0 ) ) > bloon.Radius + width ) continue;
			Touch( thrower, model, bloon, bloon.WorldPosition, (bloon.WorldPosition - thrower.WorldPosition).WithZ( 0 ).Normal, null, 0 );
		}
	}

	/// <summary>
	/// What a projectile does to a bloon it touches.
	/// </summary>
	static void Touch( GameObject thrower, GameModel.Projectile model, Bloon bloon, Vector3 at, Vector3 heading, List<Bloon> born, int depth )
	{
		bool blimp = bloon.IsBlimp;
		// Ice holds only what it can pop.
		bool holds = model.SlowFor > 0 && (!blimp || model.SlowsBlimps) && (!model.Freezes || (bloon.Stats.Immune & model.CantPop) == 0);
		if ( holds ) bloon.Slow( model.SlowTo, model.SlowFor, model.Freezes, model.HoldOverlay );
		Pushes( model, bloon );
		// Icicles it leaves the bloon carrying, for those that run into it.
		if ( model.GivesCarry is { } carry ) bloon.Carry( carry.Carried, carry.For, thrower );
		// A Desperado's mark: what marked it hurts it more from now on.
		if ( model.MarksFor is { } marking ) bloon.MarkBy( thrower, marking.Times, marking.For );
		var freed = born ?? [];
		int before = freed.Count;
		foreach ( var mark in model.OnPop ) bloon.Mark( mark, thrower );
		bool hurt = !model.Damages || bloon.Hurt( ForCash( model, model.DamageTo( bloon.Stats ) ) * bloon.MarkedBy( thrower ) + Wrath( model ), model.CantPop, thrower, freed );
		// A bloonscrapper's draws it in, unless it is of what it leaves.
		if ( model.SucksBut is { } leaves && bloon.IsValid() && bloon.Health > 0 && !Array.Exists( leaves, bloon.Stats.Has ) && thrower.IsValid() && thrower.GetComponent<Tower>() is { } scrapper ) scrapper.Suck( bloon );
		// A shrink potion turns it into another bloon.
		if ( model.MorphsTo is { } into && bloon.IsValid() && bloon.Health > 0 ) bloon.Morph( into );
		// A trance takes it off its track to go round where the projectile is.
		if ( model.Trance is { } trance && bloon.IsValid() && bloon.Health > 0 ) bloon.Entrance( at, trance );
		// What it lets go from what it hurts, if it may yet.
		if ( hurt && model.Damages && model.OnDamage is { } shrapnel && bloon.IsValid() && bloon.Shrapnel( model, shrapnel.Wait ) )
			Release( thrower, shrapnel.Projectile, shrapnel.Emission, bloon.WorldPosition, heading, depth + 1 );
		// What it leaves taking damage over time: the bloon, or if it popped, what it let out, a layer on.
		bool popped = bloon.Health <= 0;
		var left = popped ? freed.Skip( before ).ToArray() : [bloon];
		foreach ( var on in left )
		{
			if ( model.WearDamage > 0 ) on.Wear( model.WearDamage, model.WearEvery, model.WearFor, model.CantPop, thrower );
			foreach ( var dot in model.Dots )
			{
				if ( (dot.OnlyIfHurt && !hurt) || !GameModel.BloonFilter.All( dot.Filters, on.Stats ) ) continue;
				if ( dot.Chance > 0 && Game.Random.Float() >= dot.Chance ) continue;
				on.Wear( dot.DamageTo( on.Stats ), dot.Every, dot.For, dot.CantPop, thrower, dot.Id, popped ? dot.Layers - 1 : dot.Layers, dot.Delay, dot.Now, dot.Overlay );
				if ( dot.Shown is { } shown ) Shown( shown.Asset, on.WorldPosition, on.WorldRotation, shown.Lifespan, shown.Scale );
			}
		}
		Make( thrower, model, GameModel.When.Contact, at, heading, depth );
	}

	/// <summary>
	/// Shows and plays what the game does at a moment of a projectile's flight.
	/// </summary>
	static void Tell( GameModel.Projectile model, GameModel.When when, Vector3 at, Vector3 heading )
	{
		var facing = heading.WithZ( 0 ).IsNearZeroLength ? Rotation.Identity : Rotation.LookAt( heading.WithZ( 0 ) );
		foreach ( var shown in model.Effects )
		{
			if ( shown.When == when ) Shown( shown.Effect.Asset, at, facing, shown.Effect.Lifespan, shown.Effect.Scale );
		}
		foreach ( var heard in model.Sounds )
		{
			if ( heard.When == when ) Heard( heard.Takes[Game.Random.Next( heard.Takes.Length )], at );
		}
	}

	[Rpc.Broadcast( NetFlags.HostOnly | NetFlags.Unreliable )]
	internal static void Shown( string effect, Vector3 at, Rotation facing, float lifespan, float scale ) => GameEffect.Show( effect, at, facing, lifespan, scale );

	[Rpc.Broadcast( NetFlags.HostOnly | NetFlags.Unreliable )]
	internal static void Heard( string sound, Vector3 at ) => Sounds.PlayAsset( sound, at );

	/// <summary>
	/// What it looks like with so much pierce left: some look different as they wear out.
	/// </summary>
	string Look( float left ) => model.Worn.Length > 0 ? model.Worn[Math.Clamp( (int)MathF.Ceiling( left ) - 1, 0, model.Worn.Length - 1 )] : model.Display;

	void Dress()
	{
		if ( shown != Showing || dressed != Art ) Fade();
		if ( picture.IsValid() && picture.LocalPosition.z != Lift ) picture.LocalPosition = Vector3.Up * Lift;
		if ( dressed == Art ) return;
		dressed = Art;
		picture?.Destroy();
		picture = null;
		if ( BloonsTD6Mount.ModelOf( Art ) is { } path && Model.Load( path ) is { IsError: false } drawn )
		{
			// Most are pictures lying flat, pointing the way they fly. One drawn upright is turned to the camera.
			picture = new GameObject( GameObject, true, "Model" );
			picture.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
			UnityMotionPlayer.Draw( picture, drawn );
			if ( drawn.Bounds.Size.x < Upright ) picture.AddComponent<FaceCamera>();
		}
		else
		{
			picture = GameEffect.Make( Art, GameObject );
			// A picture the game turns to its camera, rolled the way it goes.
			if ( picture.IsValid() && GameEffect.IsPicture( Art ) ) picture.AddComponent<FaceView>().Roll = () => model.Unturned ? UnturnedRoll : RollOf( heading );
		}
		Fade();
	}

	// Shows as much of it as shows now.
	void Fade()
	{
		shown = Showing;
		if ( !picture.IsValid() ) return;
		foreach ( var drawn in picture.GetComponentsInChildren<Component.ITintable>( true ) ) drawn.Color = drawn.Color.WithAlpha( shown );
	}

	/// <summary>
	/// Lets a projectile go from a place as many times and ways as its emission says.
	/// </summary>
	internal static void Release( GameObject thrower, GameModel.Projectile model, GameModel.Emission emission, Vector3 at, Vector3 heading, int depth )
	{
		for ( int i = 0; i < emission.Count; i++ ) Launch( thrower, model, at, Heading( emission, i, heading ), null, at, 0, depth );
	}

	static void Make( GameObject thrower, GameModel.Projectile model, GameModel.When when, Vector3 at, Vector3 heading, int depth, HashSet<GameModel.Made> done = null )
	{
		if ( when == GameModel.When.Spent && model.Builds.Length > 0 && thrower.IsValid() && thrower.GetComponent<Tower>() is { } owner ) owner.Raise( model.Builds, at );
		foreach ( var made in model.Makes )
		{
			// What it was to make midway and hasn't, it makes as it is spent.
			bool now = made.When == when || (when == GameModel.When.Spent && made.When == GameModel.When.Midway && !(done?.Contains( made ) ?? false));
			if ( now ) MakeOne( thrower, made, at, heading, depth );
		}
	}

	static float fieldStrength, fieldAt = -1;

	/// <summary>
	/// What its wrath adds to a blow: so much for every so much strength of bloons on the field, up to the most.
	/// </summary>
	/// <summary>
	/// The damage it does with what the player's cash adds: as much as the game gives where upgrades cost nothing.
	/// </summary>
	static float ForCash( GameModel.Projectile model, float damage )
	{
		if ( model.ForCash.Length == 0 ) return damage;
		float cash = Game.ActiveScene is { } scene && BloonSpawner.Charging( scene ) is { } spawner ? spawner.Cash : float.MaxValue;
		foreach ( var kind in model.ForCash.GroupBy( c => c.Stack ) )
		{
			var reached = kind.Where( c => cash >= c.From ).OrderByDescending( c => c.From ).FirstOrDefault();
			if ( reached.Stack is null ) continue;
			damage = (damage + reached.Add) * reached.Times;
		}
		return damage;
	}

	static float Wrath( GameModel.Projectile model )
	{
		if ( model.Wrath is not { } wrath || Game.ActiveScene is not { } scene ) return 0;
		if ( fieldAt != Time.Now )
		{
			fieldAt = Time.Now;
			fieldStrength = scene.GetAll<Bloon>().Where( b => b.Stats is not null && !b.Spent && !b.Dying ).Sum( b => BloonKind.Strength( b.Stats ) );
		}
		return MathF.Min( MathF.Floor( fieldStrength / wrath.Every ) * wrath.Adds, wrath.Most );
	}

	static void MakeOne( GameObject thrower, GameModel.Made made, Vector3 at, Vector3 heading, int depth )
	{
		for ( int i = 0; i < made.Emission.Count; i++ )
		{
			// What is to be picked up drops to the ground and lies there: a crate from a plane.
			if ( made.Projectile.Collected ) Collectable.Drop( made.Projectile, at, at.WithZ( thrower.IsValid() ? thrower.WorldPosition.z : at.z ) );
			else Launch( thrower, made.Projectile, at, Heading( made.Emission, i, heading ), null, at, 0, depth + 1 );
		}
	}

	readonly HashSet<GameModel.Made> madeMidway = [];

	/// <summary>
	/// Makes what it makes midway once it has used so much of its pierce or lived so much of its life.
	/// </summary>
	void Midway( Vector3 at, Vector3 heading )
	{
		float used = full > 0 ? 1 - pierce / full : 0;
		float life = flight == Flight.Lying ? (model.Age > 0 ? made / model.Age : 0) : reach > 0 ? flown / reach : 0;
		foreach ( var one in model.Makes )
		{
			if ( one.When != GameModel.When.Midway || madeMidway.Contains( one ) ) continue;
			if ( !((one.Pierced < 1 && used >= one.Pierced) || (one.Lived >= 0 && one.Lived < 1 && life >= one.Lived)) ) continue;
			madeMidway.Add( one );
			MakeOne( thrower, one, at, heading, depth );
		}
	}

	// Draws it as big as the game does at this point of its flight.
	void Size()
	{
		float size = 1;
		int sizes = model.Scales.Length;
		if ( sizes > 0 )
		{
			float through = (flight == Flight.Lying ? (model.Age > 0 ? Math.Clamp( made / model.Age, 0, 1 ) : 0) : reach > 0 ? Math.Clamp( flown / reach, 0, 1 ) : 0) * (sizes - 1);
			int before = Math.Min( (int)through, sizes - 1 );
			size = MathX.Lerp( model.Scales[before], model.Scales[Math.Min( before + 1, sizes - 1 )], through - before );
		}
		else if ( model.GrowBy > 0 && model.GrowTo > 0 ) size = MathF.Min( model.GrowTo, model.GrowFrom + model.GrowBy * made );
		else
		{
			Waning();
			return;
		}
		Waning();
		WorldScale = MathF.Max( size, 0.01f );
	}

	// How high above its path the game draws it so far through its flight.
	float Height( float done )
	{
		float through = done * (model.Heights.Length - 1);
		int before = Math.Min( (int)through, model.Heights.Length - 1 );
		return MathX.Lerp( model.Heights[before], model.Heights[Math.Min( before + 1, model.Heights.Length - 1 )], through - before ) * BloonsTD6Mount.Scale;
	}

	// What fades does so from its age to fade at to the end of its life: lying, how long it lies; flying, how long it flies.
	void Waning()
	{
		// What is drawn above its path rises and falls as the game has it through its flight, and stays as at the end once it lies.
		if ( model.Heights.Length > 1 && flight != Flight.Thrown )
		{
			float high = Height( flight == Flight.Lying ? 1 : reach > 0 ? Math.Clamp( flown / reach, 0, 1 ) : 0 );
			if ( MathF.Abs( high - Lift ) > 0.05f ) Lift = high;
		}
		if ( model.FadesAt <= 0 ) return;
		float life = flight == Flight.Lying ? model.Age : model.Lifespan;
		if ( life <= model.FadesAt ) return;
		float left = Math.Clamp( 1 - (made - model.FadesAt) / (life - model.FadesAt), 0, 1 );
		if ( MathF.Abs( left - Showing ) > 0.02f || (left == 0 && Showing != 0) ) Showing = left;
	}

	void Face( Vector3 direction )
	{
		if ( flight == Flight.Lying ) return;
		WorldRotation = Rotation.LookAt( direction.WithZ( 0 ) ) * Rotation.FromYaw( turned );
	}

	protected override void OnUpdate()
	{
		Dress();
		if ( !Networking.IsHost || model is null ) return;

		if ( model.GoesWithTower && !thrower.IsValid() )
		{
			GameObject.Destroy();
			return;
		}
		Size();
		Pulse();
		// What forgets the bloons it has hit can hit them again, and what gets its pierce back goes on.
		if ( model.Forgets > 0 && (forgot += Time.Delta) >= model.Forgets )
		{
			forgot = 0;
			met.Clear();
			wounded.Clear();
		}
		if ( model.Refreshes > 0 && (refreshed += Time.Delta) >= model.Refreshes )
		{
			refreshed = 0;
			pierce = full;
		}
		// What gathers speed goes faster each moment, up to its most; what loses it, slower down to its most.
		if ( model.Speeds is { } speeds && flight == Flight.Straight )
		{
			float most = speeds.Most * BloonsTD6Mount.Scale;
			speed = speeds.By >= 0 ? MathF.Min( speed + speeds.By * BloonsTD6Mount.Scale * Time.Delta, MathF.Max( most, speed ) ) : MathF.Max( speed + speeds.By * BloonsTD6Mount.Scale * Time.Delta, MathF.Min( most, speed ) );
		}
		turned += model.Spin * Time.Delta;
		float step = speed * Time.Delta;
		var before = WorldPosition;
		var after = before;
		var direction = heading;
		flown += step;
		switch ( flight )
		{
			case Flight.Lying when model.FallsFor > 0 && before != goal:
				// It falls at an even pace to where it lies, taking as long as the game says.
				after = Vector3.Lerp( from, goal, Math.Clamp( made / model.FallsFor, 0, 1 ) );
				break;
			case Flight.Curve:
				float radius = from.Distance( centre );
				after = centre + Rotation.FromAxis( Vector3.Up, flown / radius * (180 / MathF.PI) ) * (from - centre);
				direction = (after - before).Normal;
				break;
			case Flight.Thrown:
				float done = Math.Clamp( flown / reach, 0, 1 );
				// It rises and falls as the game draws it, where it says how; else in an arc as high as it is long.
				after = Vector3.Lerp( from, goal, done ) + Vector3.Up * (model.Heights.Length > 1 ? Height( done ) : 4 * done * (1 - done) * reach * ThrowRise);
				direction = (goal - from).Normal;
				break;
			case Flight.Straight:
				// One that follows its target turns to it; one that has lost it looks for another.
				if ( model.Homing || bounced > 0 )
				{
					if ( !target.IsValid() ) target = Nearest( before );
					if ( target.IsValid() && !(target.WorldPosition - before).WithZ( 0 ).IsNearZeroLength )
					{
						// It turns to it no faster than it can.
						var wanted = (target.WorldPosition - before).Normal;
						float most = model.TurnRate * Time.Delta, off = Vector3.GetAngle( heading, wanted );
						heading = model.TurnRate > 0 && off > most && !heading.IsNearZeroLength ? Rotation.Slerp( Rotation.LookAt( heading ), Rotation.LookAt( wanted ), most / off ).Forward : wanted;
					}
				}
				if ( flown - step >= levels && heading.z != 0 && !heading.WithZ( 0 ).IsNearZeroLength ) heading = heading.WithZ( 0 ).Normal;
				after = before + heading * step;
				// Off the edge of the map's ground it turns back onto it.
				if ( model.KeepsToMap && !OverMap( after ) && OverMap( before ) )
				{
					var across = new Vector3( -heading.x, heading.y, heading.z );
					var along = new Vector3( heading.x, -heading.y, heading.z );
					heading = OverMap( before + across * step ) ? across : OverMap( before + along * step ) ? along : -heading;
					after = before + heading * step;
					if ( model.HitsAgainOffEdge ) met.Clear();
				}
				if ( model.Rebounds )
				{
					// Off a wall, or anything else that stands still in its way, it goes on the other way: not off what can move, an NPC, a prop.
					var wall = Scene.Trace.Sphere( MathF.Max( model.Radius * BloonsTD6Mount.Scale, 1 ), before, after ).WithoutTags( "npc", "player", "trigger", "water", "projectile" ).IgnoreGameObjectHierarchy( thrower ).Run();
					if ( wall.Hit && Vector3.Dot( heading, wall.Normal ) < 0 && (wall.Body is null || wall.Body.BodyType == PhysicsBodyType.Static) && !(wall.GameObject.IsValid() && wall.GameObject.Root.GetComponent<BaseNpc>().IsValid()) )
					{
						if ( MathF.Abs( wall.Normal.z ) < Steep )
						{
							heading = Vector3.Reflect( heading, wall.Normal ).WithZ( 0 ).Normal;
							after = wall.EndPosition + heading * (step * (1 - wall.Fraction));
							if ( model.HitsAgain )
							{
								met.Clear();
								wounded.Clear();
							}
						}
						else if ( !heading.WithZ( 0 ).IsNearZeroLength )
						{
							// Along the ground it goes on level.
							heading = heading.WithZ( 0 ).Normal;
							after = wall.EndPosition + heading * (step * (1 - wall.Fraction));
						}
					}
				}
				direction = heading;
				break;
		}
		WorldPosition = after;
		Face( direction );

		if ( flight == Flight.Thrown )
		{
			if ( flown < reach ) return;
			WorldPosition = goal;
			if ( model.Waits )
			{
				// It lies where it landed from now on.
				flight = Flight.Lying;
				made = 0;
				return;
			}
			Strike( thrower, model, goal, direction, null, depth );
			GameObject.Destroy();
			return;
		}

		float width = model.Radius * BloonsTD6Mount.Scale;
		// One the game checks no bloons for goes its whole way untouched: a cluster bomb's bomblets burst where they land.
		foreach ( var bloon in model.Unchecked ? Enumerable.Empty<Bloon>() : Scene.GetAll<Bloon>() )
		{
			if ( pierce <= 0 ) break;
			if ( met.Contains( bloon ) || !Passes( before, after, bloon.WorldPosition, bloon.Radius + width, flat ) ) continue;
			// One that touches only what is ahead of it.
			if ( model.Cone > 0 && !direction.WithZ( 0 ).IsNearZeroLength && Vector3.GetAngle( direction.WithZ( 0 ), (bloon.WorldPosition - after).WithZ( 0 ) ) > model.Cone ) continue;
			if ( bloon.Stats is null || bloon.Spent || Hidden( bloon, model, thrower ) ) continue;
			// A bloon trap takes what comes onto it, whole, until it is full.
			if ( model.Eats is { } eats )
			{
				if ( shuts is not null ) break;
				eaten += bloon.Swallow( thrower );
				if ( eaten >= eats.Holds ) shuts = eats.Closes;
				continue;
			}
			met.Add( bloon );
			pierce--;
			Art = Look( pierce );
			Tell( model, GameModel.When.Contact, bloon.WorldPosition, direction );
			// What can't be hurt still stops a projectile that has nothing left.
			Touch( thrower, model, bloon, after, direction, born, depth );
			if ( model.Ricochets is { } ricochet && pierce > 0 )
			{
				// A glaive goes on to the next bloon, if one is near enough.
				var next = bounced < ricochet.Most ? Nearest( after, ricochet.Within * BloonsTD6Mount.Scale, ricochet.Least * BloonsTD6Mount.Scale ) : null;
				if ( next is not null )
				{
					bounced++;
					target = next;
					heading = (next.WorldPosition - after).Normal;
					flight = Flight.Straight;
					from = after;
					flown = 0;
					reach = after.Distance( next.WorldPosition ) + (next.Radius + width) * 2;
				}
				else if ( ricochet.Ends ) pierce = 0;
				break;
			}
		}
		foreach ( var bloon in born ) met.Add( bloon );
		born.Clear();
		if ( flight != Flight.Thrown )
		{
			foreach ( var foe in Tower.Foes( Scene ).ToArray() )
			{
				if ( pierce <= 0 ) break;
				if ( wounded.Contains( foe ) || !Passes( before, after, Tower.Middle( foe, after ), Tower.FoeRadius + width ) ) continue;
				wounded.Add( foe );
				pierce--;
				Art = Look( pierce );
				Tell( model, GameModel.When.Contact, after, direction );
				Wound( thrower, model, foe );
				Make( thrower, model, GameModel.When.Contact, after, direction, depth );
			}
		}

		// A full trap shuts and is left to be picked up, worth what it took so many times over.
		if ( shuts is { } shut && shut && model.Eats is { } trap )
		{
			if ( trap.Full is { } left ) Launch( thrower, left with { Cash = MathF.Max( left.Cash, eaten * trap.Pays ) }, after, direction, null, after, 0, depth + 1 );
			GameObject.Destroy();
			return;
		}
		Midway( after, direction );
		bool over = flight == Flight.Lying ? made > model.Age : flown >= reach;
		if ( pierce > 0 && !over ) return;
		Tell( model, GameModel.When.Spent, after, direction );
		Make( thrower, model, GameModel.When.Spent, after, direction, depth, madeMidway );
		GameObject.Destroy();
	}

	/// <summary>
	/// Lets go what it lets go as it goes, when it is time, at the nearest bloon it reaches.
	/// </summary>
	void Pulse()
	{
		if ( model.Pulses is not { } pulse || (pulse.Once && pulsedOnce) ) return;
		pulsed += Time.Delta;
		if ( pulsed < pulse.Every ) return;
		pulsed = 0;
		var at = WorldPosition;
		float reach = pulse.Range * BloonsTD6Mount.Scale;
		var aim = Nearest( at, reach > 0 ? reach : NoRange * BloonsTD6Mount.Scale, 0 );
		if ( aim is null && pulse.NeedsTarget ) return;
		pulsedOnce = true;
		var toward = aim is null ? heading : (aim.WorldPosition - at).Normal;
		for ( int i = 0; i < pulse.Emission.Count; i++ ) Launch( thrower, pulse.Projectile, at, Heading( pulse.Emission, i, toward ), aim, aim?.WorldPosition ?? at, reach, depth + 1 );
	}

	/// <summary>
	/// The nearest bloon it hasn't met and can touch, no nearer than the least and no further than the most.
	/// </summary>
	Bloon Nearest( Vector3 to, float most, float least )
	{
		Bloon nearest = null;
		float best = most;
		foreach ( var bloon in Scene.GetAll<Bloon>() )
		{
			if ( bloon.Stats is null || bloon.Spent || bloon.Dying || met.Contains( bloon ) || Hidden( bloon, model, thrower ) ) continue;
			float away = bloon.WorldPosition.Distance( to );
			if ( away < best && away >= least ) (nearest, best) = (bloon, away);
		}
		return nearest;
	}

	Bloon Nearest( Vector3 to )
	{
		Bloon nearest = null;
		float least = range > 0 ? range : NoRange * BloonsTD6Mount.Scale;
		foreach ( var bloon in Scene.GetAll<Bloon>() )
		{
			if ( bloon.Stats is null || bloon.Spent || met.Contains( bloon ) || Hidden( bloon, model, thrower ) ) continue;
			float away = bloon.WorldPosition.Distance( to );
			if ( away < least ) (nearest, least) = (bloon, away);
		}
		return nearest;
	}

	/// <summary>
	/// Whether a step from one point to another comes within a radius of a centre.
	/// </summary>
	// How the game rolls a picture of one shown the same way up whichever way it goes.
	const float UnturnedRoll = 180;

	/// <summary>
	/// How far the game rolls a picture turned to its camera for a projectile going a way: none going up the
	/// screen, away from the camera.
	/// </summary>
	static float RollOf( Vector3 heading ) => heading.WithZ( 0 ).IsNearZeroLength ? 0 : MathX.RadianToDegree( MathF.Atan2( heading.x, -heading.y ) ) - 90;

	// How far below a projectile the map's ground is looked for.
	const float GroundBelow = 2000;

	/// <summary>
	/// Whether there is ground of the map, or water, beneath a place: past it is the edge of the map.
	/// </summary>
	bool OverMap( Vector3 at )
	{
		var top = at + Vector3.Up * GroundBelow;
		var below = at + Vector3.Down * GroundBelow;
		return Scene.Trace.Ray( top, below ).WithoutTags( "npc", "player", "projectile" ).IgnoreGameObjectHierarchy( GameObject ).Run().Hit
			|| Scene.Trace.Ray( top, below ).HitTriggersOnly().WithTag( "water" ).Run().Hit;
	}

	// Whether it meets bloons over the ground alone: what a hovering aircraft fires down at them.
	bool flat;

	static bool Passes( Vector3 from, Vector3 to, Vector3 centre, float radius, bool flat = false )
	{
		// Over the ground, as in the game, where nothing is higher than anything else: what a helicopter fires
		// down at a bloon goes through those it passes over on the way.
		if ( flat ) (from, to, centre) = (from.WithZ( 0 ), to.WithZ( 0 ), centre.WithZ( 0 ));
		var step = to - from;
		float length = step.LengthSquared;
		float along = length > 0 ? Math.Clamp( Vector3.Dot( centre - from, step ) / length, 0, 1 ) : 0;
		return (from + step * along).DistanceSquared( centre ) <= radius * radius;
	}
}
