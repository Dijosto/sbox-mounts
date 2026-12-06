using Sandbox;
using Sandbox.Npcs;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Unity.BloonsTD6;

/// <summary>
/// One of the game's towers. It stands where it is put and attacks the bloon furthest along that comes
/// within its range, the way the game's model says it does at the step of its upgrades it is at. Nothing
/// hurts it, as nothing does in the game.
/// </summary>
public abstract class Tower : BaseNpc
{
	public const string MonkeyFaction = "btd6_monkey";

	// The attack animation is started again no sooner than this, however fast the monkey shoots.
	const float AnimationGap = 0.2f;

	// What a monkey flies hovers this far above its pad, in the game's units.
	internal const float Flies = 20;

	// The object a tower's prefab shows what it flies by, for its picture.
	internal const string Pictured = "Aircraft";

	// A plane circles its pad this far out, in the game's units: the radius every circle pattern in the game's model has.
	const float Circle = 80;

	// What hovers is as near as it goes once it is this close to where it would stop, in the game's units.
	const float Near = 1;

	// Projectiles let go side by side are this far apart, in the game's units, where it gives no width.
	const float Abreast = 4;

	[Property] public string Kind { get; set; }

	/// <summary>
	/// The tower this is in the game's model once it is upgraded: DartMonkey-200, say.
	/// </summary>
	[Property, Sync( SyncFlags.FromHost )] public string Variant { get; set; }

	/// <summary>
	/// The tower this is in the game's model: the one it was placed as, until it is upgraded.
	/// </summary>
	protected string TowerId => string.IsNullOrEmpty( Variant ) ? Definition?.Id : Variant;

	internal MonkeyKind Definition => definition ??= MonkeyKind.Find( Kind );
	MonkeyKind definition;

	internal GameModel.Tower Stats => TowerId is { } id ? BloonsTD6Mount.Game.Towers.GetValueOrDefault( id ) : null;

	// When each weapon of the tower this is can next be used.
	readonly List<TimeUntil> ready = [];
	string armed, shown;
	string idle, attack;
	bool attacking;
	GameObject aircraft, still;
	float round;

	/// <summary>
	/// Where what the tower flies is from its pad, and the way it faces.
	/// </summary>
	[Sync( SyncFlags.FromHost )] Vector3 Flown { get; set; }
	[Sync( SyncFlags.FromHost )] Rotation Heading { get; set; } = Rotation.Identity;
	readonly List<GameObject> parts = [];
	TimeSince animated;

	protected override void OnStart()
	{
		if ( Networking.IsHost ) Faction = MonkeyFaction;
		base.OnStart();
	}

	protected override void SetupRelationships()
	{
		base.SetupRelationships();
		SetRelationship( Bloon.BloonFaction, Disposition.Hostile );
	}

	/// <summary>
	/// Puts on the model of the tower this is, and finds the animations it stands and attacks with.
	/// </summary>
	void Show( GameModel.Tower tower )
	{
		shown = tower.Id;
		if ( !Renderer.IsValid() ) return;
		// A tower that turns apart from what it stands on is the part that turns: the rest stays as it was put.
		if ( BloonsTD6Mount.ModelOf( tower.Body ?? tower.Display ) is { } path && Model.Load( path ) is { IsError: false } model ) Renderer.Model = model;
		foreach ( var part in parts ) part.Destroy();
		parts.Clear();
		foreach ( var child in GameObject.Children.ToArray() )
		{
			if ( child.Name == Pictured && !child.Flags.Contains( GameObjectFlags.NotSaved ) ) child.Destroy();
		}
		still = null;
		if ( tower.Body is not null ) still = Wear( tower.Display, 0 );
		foreach ( var part in tower.Parts ) Wear( part, 0 );
		aircraft = Wear( tower.Aircraft, Flies * BloonsTD6Mount.Scale );
		if ( Renderer.Model is not { } worn ) return;

		var names = Enumerable.Range( 0, worn.AnimationCount ).Select( worn.GetAnimationName ).ToArray();
		attack = names.FirstOrDefault( n => Has( n, "Attack" ) && !Has( n, "Idle" ) );
		idle = Resting( worn );
		Renderer.UseAnimGraph = false;
		Rest();
	}

	/// <summary>
	/// Shows another of the game's models with the tower: one that moves by itself, or an effect that plays
	/// for as long as the tower stands.
	/// </summary>
	GameObject Wear( string guid, float height )
	{
		GameObject part = null;
		if ( BloonsTD6Mount.ModelOf( guid ) is { } path && Model.Load( path ) is { IsError: false } model )
		{
			part = new GameObject( GameObject, true, "Part" );
			part.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
			var body = part.AddComponent<SkinnedModelRenderer>();
			body.Model = model;
			body.UseAnimGraph = false;
			if ( model.AnimationCount > 0 )
			{
				body.Sequence.Name = Resting( model ) ?? model.GetAnimationName( 0 );
				body.Sequence.Looping = true;
			}
		}
		else part = GameEffect.Make( guid, GameObject );
		if ( part is null ) return null;
		part.LocalPosition = Vector3.Up * height;
		parts.Add( part );
		return part;
	}

	static bool Has( string name, string part ) => name.Contains( part, StringComparison.OrdinalIgnoreCase );

	static string Resting( Model model )
	{
		var names = Enumerable.Range( 0, model.AnimationCount ).Select( model.GetAnimationName ).ToArray();
		return names.FirstOrDefault( n => Has( n, "Idle" ) && !Has( n, "Attack" ) ) ?? names.FirstOrDefault( n => Has( n, "Idle" ) );
	}

	void Rest()
	{
		attacking = false;
		if ( idle is null ) return;
		Renderer.Sequence.Name = idle;
		Renderer.Sequence.Looping = true;
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( Stats is { } tower && tower.Id != shown ) Show( tower );
		if ( attacking && Renderer.IsValid() && Renderer.Sequence.IsFinished ) Rest();
		if ( still.IsValid() ) still.WorldRotation = Rotation.Identity;
		if ( !aircraft.IsValid() ) return;
		if ( Networking.IsHost && Stats?.Flies is { } flight ) Fly( flight );
		aircraft.WorldPosition = WorldPosition + Flown + Vector3.Up * (Flies * BloonsTD6Mount.Scale);
		aircraft.WorldRotation = Heading;
	}

	/// <summary>
	/// Moves what the tower flies: a plane round its pad, and what hovers towards the bloon furthest along,
	/// as near as it stands off, or back to its pad when there is none.
	/// </summary>
	void Fly( GameModel.Flight flight )
	{
		float speed = flight.Speed * BloonsTD6Mount.Scale;
		if ( !flight.Hovers )
		{
			float radius = Circle * BloonsTD6Mount.Scale;
			round += speed / radius * Time.Delta;
			var away = new Vector3( MathF.Cos( round ), MathF.Sin( round ), 0 );
			Flown = away * radius;
			Heading = Rotation.LookAt( new Vector3( -away.y, away.x, 0 ) );
			return;
		}

		Bloon target = null;
		foreach ( var bloon in Scene.GetAll<Bloon>() )
		{
			if ( bloon.Stats is null || !bloon.Track.IsValid() ) continue;
			if ( target is null || bloon.Travelled > target.Travelled ) target = bloon;
		}
		var goal = target is null ? Vector3.Zero : (target.WorldPosition - WorldPosition).WithZ( 0 );
		var to = goal - Flown;
		float left = to.Length - (target is null ? 0 : flight.Stand * BloonsTD6Mount.Scale);
		if ( left > Near * BloonsTD6Mount.Scale ) Flown += to.Normal * MathF.Min( speed * Time.Delta, left );
		if ( target is not null && !to.IsNearZeroLength ) Heading = Rotation.LookAt( to );
	}

	protected override void Think()
	{
		if ( Stats is not { } tower ) return;
		if ( armed != tower.Id )
		{
			armed = tower.Id;
			ready.Clear();
		}

		var from = aircraft.IsValid() ? aircraft.WorldPosition : EyePosition;
		int index = 0;
		foreach ( var attack in tower.Attacks )
		{
			Bloon target = null;
			bool sought = false;
			foreach ( var weapon in attack.Weapons )
			{
				if ( ready.Count <= index ) ready.Add( 0 );
				int mine = index++;
				if ( !ready[mine] ) continue;
				if ( !sought )
				{
					target = Target( from, attack );
					sought = true;
				}
				if ( target is null ) break;
				ready[mine] = weapon.Interval;
				Use( weapon, attack, from, target );
			}
		}
	}

	Bloon Target( Vector3 from, GameModel.Attack attack )
	{
		float range = attack.Range * BloonsTD6Mount.Scale;
		// A plane shoots as it goes round whether or not a bloon is near it, for as long as there are bloons to shoot at.
		bool anywhere = Stats?.Flies is { Hovers: false };
		Bloon target = null, far = null;
		foreach ( var bloon in Scene.GetAll<Bloon>() )
		{
			if ( bloon.Stats is null || (bloon.IsCamo && !attack.SeesCamo) || !bloon.Track.IsValid() ) continue;
			if ( bloon.WorldPosition.WithZ( 0 ).Distance( from.WithZ( 0 ) ) > range + bloon.Radius )
			{
				if ( anywhere && (far is null || bloon.Travelled > far.Travelled) ) far = bloon;
				continue;
			}
			if ( target is null || bloon.Travelled > target.Travelled ) target = bloon;
		}
		return target ?? far;
	}

	void Use( GameModel.Weapon weapon, GameModel.Attack attack, Vector3 from, Bloon target )
	{
		var thrown = weapon.Projectile;
		var aim = (target.WorldPosition - from).Normal;
		var goal = target.WorldPosition;
		float range = attack.Range * BloonsTD6Mount.Scale;

		// What is thrown to lie in wait is thrown onto the track, anywhere the monkey reaches.
		if ( thrown.Waits )
		{
			if ( TrackWithin( from, range ) is not { } spot ) return;
			goal = spot;
			aim = (goal - from).WithZ( 0 ).Normal;
		}

		var emission = weapon.Emission;
		bool allRound = emission.Kind == GameModel.Emit.Arc && emission.Spread >= 360;
		// What a tower flies does its aiming: the pad it flies from stays as it was put.
		if ( !allRound && !aircraft.IsValid() && !aim.WithZ( 0 ).IsNearZeroLength ) WorldRotation = Rotation.LookAt( aim.WithZ( 0 ) );
		if ( animated > AnimationGap )
		{
			animated = 0;
			Attacked();
		}

		if ( weapon.Fired is { } fired ) Projectile.Shown( fired.Asset, from, Rotation.LookAt( aim.WithZ( 0 ).IsNearZeroLength ? WorldRotation.Forward : aim.WithZ( 0 ) ), fired.Lifespan, fired.Scale );
		if ( weapon.Sounds.Length > 0 ) Projectile.Heard( weapon.Sounds[Game.Random.Next( weapon.Sounds.Length )], from );

		var side = Vector3.Cross( Vector3.Up, aim ).Normal;
		for ( int i = 0; i < emission.Count; i++ )
		{
			var start = from;
			if ( emission.Kind == GameModel.Emit.Parallel )
			{
				float apart = (emission.Spread > 0 ? emission.Spread / Math.Max( emission.Count - 1, 1 ) : Abreast) * BloonsTD6Mount.Scale;
				start += side * (apart * (i - (emission.Count - 1) / 2f));
			}
			Projectile.Launch( GameObject, thrown, start, Projectile.Heading( emission, i, aim ), target, goal, range, 0 );
		}
	}

	/// <summary>
	/// A point on a track within a distance, if a track comes that near.
	/// </summary>
	Vector3? TrackWithin( Vector3 from, float range )
	{
		foreach ( var track in Scene.GetAll<BloonTrack>() )
		{
			if ( track.Points.Count < 2 ) continue;
			float nearest = track.NearestDistance( from, out float away );
			if ( away > range ) continue;
			// As far along the track either way as stays in reach.
			float along = MathF.Sqrt( range * range - away * away );
			float distance = Math.Clamp( nearest + Game.Random.Float( -along, along ), 0, track.Length );
			return track.PointAt( distance, out _ );
		}
		return null;
	}

	protected override void OnDamaging( IDamageable.DamageEvent e ) => e.Cancelled = true;

	protected override GameObject CreateRagdoll() => null;

	[Rpc.Broadcast( NetFlags.HostOnly | NetFlags.Unreliable )]
	void Attacked()
	{
		if ( attack is null || !Renderer.IsValid() ) return;
		Renderer.Sequence.Name = attack;
		Renderer.Sequence.Looping = false;
		Renderer.Sequence.Time = 0;
		attacking = true;
	}
}
