using Sandbox;
using System;
using System.Collections.Generic;
using System.Linq;
using Unity.Base;

namespace Unity.BloonsTD6;

/// <summary>
/// What a boss bloon does, as the game's model has it: what it does as its health falls past so much and every so
/// often, its armour and shields, the bloons it lets loose, and what it does to the towers about it.
/// </summary>
public sealed partial class Bloon
{
	/// <summary>
	/// Which of its five tiers a boss is: each takes more popping and does more.
	/// </summary>
	[Property, ClientEditable, Group( "Boss" ), ShowIf( nameof( IsTieredBoss ), true ), Range( 1, 5 ), Step( 1 )]
	public int Tier
	{
		get => Stats is { } now && now.Id.Length > 0 && char.IsDigit( now.Id[^1] ) ? now.Id[^1] - '0' : 1;
		set { if ( value != Tier ) BecomeBoss( Math.Clamp( value, 1, 5 ), Elite ); }
	}

	/// <summary>
	/// Whether it is the elite boss, which takes far more popping.
	/// </summary>
	[Property, ClientEditable, Group( "Boss" ), ShowIf( nameof( IsTieredBoss ), true )]
	public bool Elite
	{
		get => Stats?.Has( EliteTag ) ?? false;
		set { if ( value != Elite ) BecomeBoss( Tier, value ); }
	}

	const string EliteTag = "Elite";

	/// <summary>
	/// The game's name for the boss it is, with tiers and an elite kind, or null for any other bloon.
	/// </summary>
	public string BossName => BloonKind.Find( Kind )?.Boss;
	public bool IsTieredBoss => BossName is not null;

	[Rpc.Host]
	void BecomeBoss( int tier, bool elite )
	{
		if ( BossName is not { } boss || BloonKind.Stats( $"{boss}{(elite ? EliteTag : "")}{tier}" ) is not { } becomes ) return;
		Variant = becomes.Id;
		MaxHealth = becomes.Health * DamagePerLayer;
		Health = MaxHealth;
		readFor = null;
	}

	/// <summary>
	/// What the boss is playing, set by the host and played by everyone: an animation's trigger, and a count so
	/// that the same one played again starts again.
	/// </summary>
	[Sync( SyncFlags.FromHost )] public string Pose { get; set; }
	int poses;
	string posed;

	/// <summary>
	/// What is left of its armour and shields, as shares of all of each, for drawing.
	/// </summary>
	[Sync( SyncFlags.FromHost )] public float ArmourLeft { get; set; } = -1;
	[Sync( SyncFlags.FromHost )] public float TailLeft { get; set; } = -1;

	/// <summary>
	/// Whether the boss is in its camo, which only some towers see.
	/// </summary>
	[Sync( SyncFlags.FromHost )] public bool Phased { get; set; }

	/// <summary>
	/// Whether it is dying, as its last animation plays: nothing is aimed at it any more.
	/// </summary>
	[Sync( SyncFlags.FromHost )] public bool Dying { get; set; }

	/// <summary>
	/// Whether the boss's intro stands in for it: it shows once that is over, where the intro left it.
	/// </summary>
	[Sync( SyncFlags.FromHost )] public bool Introducing { get; set; }
	TimeUntil introduced;

	// The game's moves, and the boss they were read for.
	GameModel.BossMove[] BossMoves => Stats?.Moves ?? [];
	string readFor;

	// For each trigger on its health, the next share it fires at; for each on time, when it next fires.
	readonly Dictionary<GameModel.BossMove, float> nextShare = [];
	readonly Dictionary<GameModel.BossMove, TimeUntil> nextTime = [];

	// Actions waiting to go, and bloons waiting to be let loose.
	readonly List<(TimeUntil At, string[] Actions)> waiting = [];
	readonly List<(TimeUntil At, GameModel.BossMove Move, string Bloon)> spawning = [];

	bool invulnerable;
	TimeUntil entering, paused, dyingFor, reflecting;
	float pace = 1, reflectInner, reflectDamper;
	(TimeUntil Until, float Rate) knocked;
	(float Left, float Speed, string[] Then) dash;

	float armour, armourAll;
	GameModel.BossMove rocks;

	// The set of towers its armour can't be hurt by, and those it has yet to pick from.
	int immuneTo;
	readonly List<int> immunities = [];

	// Sounds waiting to play, and when its armour may next sound hit.
	readonly List<(TimeUntil At, string[] Sounds)> sounding = [];
	TimeUntil armourSounds;
	// How many of the Diamondback's middles its skulls have broken off, and how long the last leaves it untouchable.
	[Sync( SyncFlags.FromHost )] public int MiddlesBroken { get; set; }
	TimeUntil skullSafe;
	TimeUntil nextRocks;

	float shield;
	bool portal;
	string portalEffect;
	TimeUntil portalShown;

	// The Lych: when it next drains, regrows and raises a tombstone; whether it is ethereal, and the souls that keep it so.
	TimeUntil drainAt, regrowAt, tombAt;
	bool ethereal, raisingSouls;
	readonly List<Bloon> souls = [];

	// Blastapopoulos's heat, how much of it brought out each fireball, and where it has left magma.
	float heat;
	int heatFired;
	readonly List<(Vector3 At, float Radius, TimeUntil Ends)> magma = [];

	// The Diamondback's tail shield, and when it grows back; the share of its health it next lets out a diamond at.
	float tail, tailAll;
	TimeUntil tailBack;
	bool tailBroken;
	float nextBleed;

	// Of the moves, the first of a kind.
	GameModel.BossMove Move( string kind, GameModel.BossMove[] of = null ) => (of ?? BossMoves).FirstOrDefault( m => m.Kind == kind );

	float Share => MaxHealth > 0 ? Health / MaxHealth : 1;
	const float Reached = 1e-5f;

	// Bosses are blimps the game can't stop by most means: slowing, freezing, carrying off.
	bool Unstoppable => Move( "BadImmunityModel" ) is not null || Move( "MinibossImmunityModel" ) is not null;

	/// <summary>
	/// Sets up what the boss does, once it is the boss it is: how it comes in, and when each of its moves first goes.
	/// </summary>
	void ReadBoss()
	{
		if ( readFor == Stats?.Id ) return;
		readFor = Stats?.Id;
		nextShare.Clear();
		nextTime.Clear();
		waiting.Clear();
		spawning.Clear();
		sounding.Clear();
		immunities.Clear();
		immuneTo = 0;
		(invulnerable, pace, armour, shield, tail, heat, heatFired, ethereal) = (false, 1, 0, 0, 0, 0, 0, false);
		(ArmourLeft, TailLeft, Phased) = (-1, -1, false);
		(MiddlesBroken, skullSafe) = (0, 0);
		foreach ( var move in BossMoves )
		{
			switch ( move.Kind )
			{
				case "HealthPercentTriggerModel":
					if ( move.Numbers( "percents" ) is { Length: > 0 } shares ) nextShare[move] = move.Yes( "repeatFirst" ) ? 1 - shares[0] : shares[0];
					break;
				case "TimeTriggerModel":
					nextTime[move] = move.Yes( "immediately" ) ? 0 : move.Number( "interval" );
					break;
				case "LychBossSuperScriptModel":
					(drainAt, regrowAt, tombAt) = (move.Number( "drainFirst" ), move.Number( "regrowFirst" ), move.Number( "tombstoneFirst" ));
					if ( move.Numbers( "ethereal" ) is { Length: > 0 } etherealAt ) nextShare[move] = etherealAt[0];
					break;
				case "DiamondbackBehaviorModel":
					tailAll = tail = move.Number( "shieldHealth" ) * MaxHealth / DamagePerLayer;
					TailLeft = 1;
					nextBleed = 1 - move.Number( "bleed" );
					break;
				case "SpawnDeathAnimModel":
					// It comes in as its animation plays, and nothing touches it until then.
					entering = move.Number( "spawnTime" );
					Play( move.Text( "spawn" ) );
					break;
				case "BloonSpawnEffectModel":
					if ( move.Effect( "effect" ) is not { } placed ) break;
					// It is shown where the boss is put on its track, which it isn't yet.
					var (put, facing) = (WorldPosition, WorldRotation);
					if ( Track.IsValid() ) (put, facing) = (OnTrack( out var way ), Rotation.LookAt( way.WithZ( 0 ) ));
					Projectile.Shown( placed.Asset, put, facing, placed.Lifespan, placed.Scale );
					// The Diamondback's is the Diamondback itself, swooping in to where it is.
					if ( Move( "DiamondbackBehaviorModel" )?.Yes( "intro" ) == true ) (Introducing, introduced) = (true, placed.Lifespan);
					break;
			}
		}
	}

	/// <summary>
	/// What the boss does this moment, on the host.
	/// </summary>
	void BossThink()
	{
		if ( BossMoves.Length == 0 || !Networking.IsHost ) return;
		ReadBoss();
		if ( Introducing && introduced ) Introducing = false;
		if ( Dying ) return;

		for ( int i = waiting.Count - 1; i >= 0; i-- )
		{
			if ( !waiting[i].At ) continue;
			var actions = waiting[i].Actions;
			waiting.RemoveAt( i );
			Act( actions );
		}
		for ( int i = sounding.Count - 1; i >= 0; i-- )
		{
			if ( !sounding[i].At ) continue;
			var sounds = sounding[i].Sounds;
			sounding.RemoveAt( i );
			Hear( sounds );
		}
		for ( int i = spawning.Count - 1; i >= 0; i-- )
		{
			if ( !spawning[i].At ) continue;
			var (_, move, bloon) = spawning[i];
			spawning.RemoveAt( i );
			Spawn( move, bloon );
		}

		foreach ( var (move, at) in nextTime.ToArray() )
		{
			if ( !at ) continue;
			nextTime[move] = move.Number( "interval" );
			Act( move.Texts( "actions" ) );
		}
		foreach ( var (move, share) in nextShare.ToArray() )
		{
			// A hit stopped at a share leaves its health there, give or take the last digit.
			if ( Share > share + Reached ) continue;
			if ( move.Kind == "LychBossSuperScriptModel" )
			{
				Ethereal( move, share );
				continue;
			}
			var shares = move.Numbers( "percents" );
			if ( move.Yes( "repeatFirst" ) )
			{
				// Each step of its health a hit took it past does it once.
				float next = share;
				for ( ; Share <= next + Reached && next > 0; next -= shares[0] ) Act( move.Texts( "actions" ) );
				nextShare[move] = next;
				continue;
			}
			else
			{
				int next = Array.IndexOf( shares, share ) + 1;
				if ( next < shares.Length ) nextShare[move] = shares[next];
				else nextShare.Remove( move );
			}
			if ( Move( "DiamondbackBehaviorModel" ) is { } skulled ) DiamondbackSkull( skulled );
			Act( move.Texts( "actions" ) );
		}

		Passives();
		Lych();
		Overheat();
		Diamondback();

		if ( rocks is not null && armour > 0 && nextRocks )
		{
			nextRocks = rocks.Number( "every" );
			for ( int i = 0; i < Math.Max( 1, rocks.Count( "pack" ) ); i++ ) Release( BloonKind.Stats( rocks.Text( "bloon" ) ), Distance - i * Spacing * BloonsTD6Mount.Scale );
		}
		if ( portal && portalShown )
		{
			portalShown = 1;
			Projectile.Shown( portalEffect, WorldPosition, WorldRotation, 1.2f, 1 );
		}
		if ( reflecting ) return;
		foreach ( var projectile in Scene.GetAll<Projectile>() )
		{
			if ( projectile.WorldPosition.WithZ( 0 ).Distance( WorldPosition.WithZ( 0 ) ) <= reflectInner * BloonsTD6Mount.Scale ) projectile.Reflect( reflectDamper );
		}
	}

	/// <summary>
	/// How much of its own speed a boss goes at: none as it comes in, stops to attack or dies, and as its moves say.
	/// </summary>
	float BossPace()
	{
		if ( BossMoves.Length == 0 ) return 1;
		if ( Dying || !entering || !paused ) return 0;
		if ( !knocked.Until ) return 0;
		return pace;
	}

	/// <summary>
	/// Moves the boss along as its moves push it: knocked back, or dashing forward.
	/// </summary>
	void BossMoved()
	{
		if ( !Track.IsValid() ) return;
		if ( !knocked.Until ) Distance = MathF.Max( 0, Distance + knocked.Rate * Time.Delta );
		if ( dash.Left > 0 )
		{
			float step = MathF.Min( dash.Left, dash.Speed * BloonsTD6Mount.Scale * Time.Delta );
			dash.Left -= step;
			Distance = MathF.Min( Distance + step, Track.Length );
			if ( dash.Left > 0 ) return;
			// Having leapt, it goes on as it did.
			pace = MathF.Max( pace, 1 );
			Act( dash.Then );
		}
	}

	void Act( string[] actions )
	{
		foreach ( var id in actions )
		{
			foreach ( var move in BossMoves )
			{
				if ( move.Id == id ) Do( move );
			}
		}
	}

	/// <summary>
	/// Does one of the boss's actions.
	/// </summary>
	void Do( GameModel.BossMove move )
	{
		var scale = BloonsTD6Mount.Scale;
		switch ( move.Kind )
		{
			case "PlayAnimTriggerActionModel":
				// One it stops to play isn't cut short by one it plays on the move.
				if ( !paused && move.Number( "pause" ) <= 0 ) break;
				Play( move.Text( "animation" ) );
				if ( move.Number( "pause" ) > 0 ) paused = move.Number( "pause" );
				break;
			case "SpawnBloonsActionModel":
			case "SpawnTombstoneBloonsActionModel":
				// So many over a time, each of the bloons given in turn.
				var bloons = move.Kind == "SpawnBloonsActionModel" ? [move.Text( "bloon" )] : move.Texts( "bloons" );
				int count = Math.Max( 1, move.Count( "count" ) );
				for ( int i = 0; i < count; i++ )
				{
					float at = move.Number( "overTime" ) * i;
					if ( at <= 0 ) Spawn( move, bloons[i % bloons.Length] );
					else spawning.Add( (at, move, bloons[i % bloons.Length]) );
				}
				break;
			case "LychTombstoneSpawnActionModel":
				Release( BloonKind.Stats( BloonKind.Tombstone ), Distance + move.Number( "ahead" ) * scale );
				break;
			case "SetInvulnerableActionModel":
				invulnerable = move.Yes( "set" );
				break;
			case "SetSpeedPercentActionModel":
				if ( move.Number( "time" ) > 0 && move.Number( "distance" ) != 0 )
				{
					if ( !Unstoppable || move.Number( "distance" ) < 0 ) knocked = (move.Number( "time" ), move.Number( "distance" ) * scale / move.Number( "time" ));
				}
				else pace = move.Yes( "revert" ) ? 1 : move.Number( "percent" );
				break;
			case "StunTowersInRadiusActionModel":
				foreach ( var tower in Near<Tower>( move.Number( "radius" ) ) ) tower.Stun( move.Number( "duration" ), move.Text( "effect" ) );
				break;
			case "CreateEffectActionModel":
				Projectile.Shown( move.Text( "effect" ), WorldPosition, WorldRotation, move.Number( "lifespan" ), move.Number( "scale" ) );
				break;
			case "DestroyProjectilesInRadiusActionModel":
				Projectile.Shown( move.Text( "effect" ), WorldPosition, WorldRotation, move.Number( "effectTime" ), 1 );
				foreach ( var projectile in Near<Projectile>( move.Number( "radius" ) ).ToArray() ) projectile.GameObject.Destroy();
				break;
			case "ReflectProjectilesInRadiusActionModel":
				reflecting = move.Number( "lifespan" );
				(reflectInner, reflectDamper) = (move.Number( "inner" ), move.Number( "damper" ));
				break;
			case "WaitForSecondsActionModel":
				waiting.Add( (move.Number( "delay" ), move.Texts( "actions" )) );
				break;
			case "GenerateArmourActionModel":
				armourAll = armour = move.Number( "amount" );
				ArmourLeft = 1;
				break;
			case "ApplyTowerSetImmunityModel":
				// Each new armour shrugs off one set of towers, picked from those it hasn't yet.
				if ( immunities.Count == 0 ) immunities.AddRange( move.Flags( "immunities" ) );
				if ( immunities.Count == 0 ) break;
				int pick = Game.Random.Next( immunities.Count );
				immuneTo = immunities[pick];
				immunities.RemoveAt( pick );
				break;
			case "CreateSoundOnActionModel":
				if ( move.Number( "delay" ) > 0 ) sounding.Add( (move.Number( "delay" ), move.Texts( "sounds" )) );
				else Hear( move.Texts( "sounds" ) );
				break;
			case "SpawnBloonsUntilArmourBreaksActionModel":
				rocks = move;
				nextRocks = move.Yes( "onSpawn" ) ? 0 : move.Number( "every" );
				break;
			case "GenerateShieldActionModel":
				shield = move.Number( "amount" );
				break;
			case "DashForwardsActionModel":
				if ( Track.IsValid() ) dash = (move.Number( "distance" ) * Track.Length, move.Number( "speed" ), move.Texts( "actions" ));
				Play( move.Text( "animation" ) );
				break;
			case "RedirectBloonSpawnActionModel":
				(portal, portalEffect, portalShown) = (true, move.Text( "portal" ), 0);
				break;
			case "PhayzeTimerActionModel":
				// The Phayze goes into its camo for half of each round of its timer, and comes out of it for the other.
				var phayze = Move( "PhayzeBehaviorModel" );
				Phased = !move.Yes( "restore" );
				Play( phayze?.Text( Phased ? "enterCamo" : "exitCamo" ) );
				break;
			case "ThrowBloonsActionModel":
				Throw( move );
				break;
			case "AbsorbTowerBuffsActionModel":
				foreach ( var tower in Near<Tower>( move.Number( "radius" ) ) ) tower.Drain( move.Number( "freeze" ), move.Text( "freezeDisplay" ) );
				break;
			case "RemoveAllMutatorsActionModel":
				(held, let, frozen, zoned, wearing) = (1, 0, false, 1, 0);
				break;
			case "HealSelfActionModel":
				Health = MathF.Min( MaxHealth, Health + MaxHealth * move.Number( "percent" ) + move.Number( "amount" ) * DamagePerLayer );
				break;
			case "RemoveAllDotActionModel":
				if ( wearing <= 0 ) break;
				wearing = 0;
				Projectile.Shown( move.Text( "effect" ), WorldPosition + Vector3.Up * (move.Number( "height" ) * scale), WorldRotation, move.Number( "lifespan" ), 1 );
				break;
			case "FireballActionModel":
				Fireballs( move );
				break;
			case "AddHeatActionModel":
				if ( Move( "OverheatTriggerModel" ) is { } overheat ) heat += move.Number( "heat" ) * overheat.Number( "maxHeat" );
				break;
			case "CreatePropsOnBloonActionModel":
				// Rocks fall about it and stay a while, then crumble.
				for ( int i = 0; i < move.Count( "count" ); i++ )
				{
					var at = WorldPosition + Rotation.FromYaw( 360f * i / move.Count( "count" ) ).Forward * (move.Number( "radius" ) * scale);
					Projectile.Shown( move.Text( "expire" ), at, Rotation.Identity, move.Number( "expireTime" ), move.Number( "scale" ) );
				}
				break;
		}
	}

	/// <summary>
	/// Plays one of a boss's sounds, picked from those it has, for everyone.
	/// </summary>
	void Hear( string[] sounds, Vector3? at = null )
	{
		if ( sounds.Length > 0 ) Projectile.Heard( sounds[Game.Random.Next( sounds.Length )], at ?? WorldPosition );
	}

	/// <summary>
	/// Its armour or shield sounds hit, so many times a second at most, and sounds broken once gone.
	/// </summary>
	void ArmourHit( bool broken, GameModel.BossMove[] of = null )
	{
		if ( broken )
		{
			Hear( Move( "CreateSoundOnBreakArmourModel", of )?.Texts( "sounds" ) ?? [] );
			return;
		}
		if ( Move( "CreateSoundOnDamageArmourModel", of ) is not { } hit || !armourSounds ) return;
		armourSounds = 1f / Math.Max( 1, hit.Count( "limit" ) );
		Hear( hit.Texts( "sounds" ) );
	}

	// Plays one of the boss's animations by the game's trigger for it.
	void Play( string trigger )
	{
		if ( string.IsNullOrEmpty( trigger ) ) return;
		Pose = $"{trigger}#{++poses}";
	}

	IEnumerable<T> Near<T>( float radius ) where T : Component
	{
		float reach = radius * BloonsTD6Mount.Scale;
		var here = WorldPosition.WithZ( 0 );
		return Scene.GetAll<T>().Where( c => c.WorldPosition.WithZ( 0 ).Distance( here ) <= reach );
	}

	/// <summary>
	/// Lets loose one of a spawning action's bloons: ahead of the boss by so much, or somewhere along its track
	/// between two shares of it, and out of reach while it flies there.
	/// </summary>
	void Spawn( GameModel.BossMove move, string id )
	{
		if ( BloonKind.Stats( id ) is not { } stats || !Track.IsValid() ) return;
		float distance = move.Number( "max" ) > 0
			? Track.Length * Game.Random.Float( move.Number( "min" ), move.Number( "max" ) )
			: Distance + move.Number( "ahead" ) * BloonsTD6Mount.Scale;
		var bloon = Release( stats, distance, move.Yes( "invulnerable" ) ? move.Number( "animation" ) : 0, stats.Health * move.Number( "healthPercent" ) );
		if ( bloon is null ) return;
		if ( raisingSouls ) souls.Add( bloon );
	}

	/// <summary>
	/// Puts a bloon on the boss's track, so far along it.
	/// </summary>
	Bloon Release( GameModel.Bloon stats, float distance, float untouchable = 0, float health = 0 )
	{
		if ( stats is null || !Track.IsValid() || BloonKind.Showing( stats ) is not { } kind || GameObject.GetPrefab( kind.Prefab ) is not { } prefab ) return null;
		distance = Math.Clamp( distance, 0, Track.Length );
		var place = new Transform( Track.PointAt( distance, out _ ), WorldRotation );
		var made = prefab.Clone( new CloneConfig( place, startEnabled: false ) );
		var bloon = made.GetComponent<Bloon>( true );
		bloon.Variant = stats.Id;
		bloon.Track = Track;
		bloon.Distance = distance;
		bloon.Travelled = Travelled + distance - Distance;
		bloon.tracks = tracks;
		bloon.untouchable = untouchable;
		bloon.startingHealth = health;
		made.Tags.Add( "removable" );
		made.Enabled = true;
		made.NetworkSpawn( true, null );
		return bloon;
	}

	// A bloon thrown by a boss can't be hit until it lands.
	TimeUntil untouchable;

	/// <summary>
	/// The Phayze throws bloons behind it on ahead of it, as camo bloons.
	/// </summary>
	void Throw( GameModel.BossMove move )
	{
		if ( !Track.IsValid() ) return;
		var behind = Scene.GetAll<Bloon>().Where( b => b != this && b.Track == Track && b.Distance < Distance && b.BossMoves.Length == 0 && b.Stats is not null ).OrderByDescending( b => b.Distance ).Take( Game.Random.Int( (int)move.Number( "min" ), (int)move.Number( "max" ) ) ).ToArray();
		foreach ( var bloon in behind )
		{
			bloon.Distance = MathF.Min( Track.Length, Distance + Game.Random.Float( 1, 10 ) * Spacing * BloonsTD6Mount.Scale );
			bloon.untouchable = 1;
			if ( move.Yes( "camo" ) && !bloon.IsCamo ) bloon.Become( bloon.Regrows, bloon.Fortified, true );
		}
	}

	/// <summary>
	/// What the boss does all the while: bloons about the Vortex go faster.
	/// </summary>
	void Passives()
	{
		foreach ( var move in BossMoves )
		{
			if ( move.Kind != "BuffBloonsInRadiusActionModel" ) continue;
			foreach ( var bloon in Near<Bloon>( move.Number( "radius" ) ) )
			{
				if ( bloon != this ) bloon.Hasten( move.Number( "speed" ), 0.5f );
			}
		}
	}

	// How many times as fast something near has it go, and until when.
	float hastened = 1;
	TimeUntil unhastened;

	internal void Hasten( float times, float seconds )
	{
		hastened = unhastened ? times : MathF.Max( hastened, times );
		unhastened = seconds;
	}

	/// <summary>
	/// The Lych: drains the towers about it of what helps them and freezes them, heals itself, and raises
	/// tombstones; at each share of its health it goes ethereal, out of reach until its souls are popped.
	/// </summary>
	void Lych()
	{
		if ( Move( "LychBossSuperScriptModel" ) is not { } lych ) return;
		float slower = ethereal ? 1 : 0;
		if ( drainAt )
		{
			drainAt = lych.Number( "drainInterval" ) + slower * lych.Number( "drainEthereal" );
			Act( lych.Texts( "drainActions" ) );
		}
		if ( regrowAt )
		{
			regrowAt = lych.Number( "regrowInterval" ) + slower * lych.Number( "regrowEthereal" );
			Act( lych.Texts( "regrowActions" ) );
		}
		if ( tombAt )
		{
			tombAt = lych.Number( "tombstoneInterval" ) + slower * lych.Number( "tombstoneEthereal" );
			Act( lych.Texts( "tombstoneActions" ) );
		}
		if ( ethereal && souls.All( s => !s.IsValid() || s.Health < 1 ) )
		{
			ethereal = invulnerable = false;
			souls.Clear();
			Act( lych.Texts( "etherealExit" ) );
		}
	}

	void Ethereal( GameModel.BossMove lych, float share )
	{
		var shares = lych.Numbers( "ethereal" );
		int next = Array.IndexOf( shares, share ) + 1;
		if ( next < shares.Length ) nextShare[lych] = shares[next];
		else nextShare.Remove( lych );
		ethereal = invulnerable = true;
		raisingSouls = true;
		Act( lych.Texts( "etherealEnter" ) );
		raisingSouls = false;
		// With no souls to pop, it comes back at once.
		if ( souls.Count == 0 ) invulnerable = ethereal = false;
	}

	/// <summary>
	/// Blastapopoulos heats up as it goes and as it is hurt, throwing a fireball at each quarter of its heat; at the
	/// top it bursts, stunning every tower, and cools again. Its magma stuns the towers in it.
	/// </summary>
	void Overheat()
	{
		if ( Move( "OverheatTriggerModel" ) is not { } overheat ) return;
		float most = overheat.Number( "maxHeat" );
		heat += overheat.Number( "passive" ) * most / 100 * Time.Delta;
		magma.RemoveAll( m => m.Ends );
		foreach ( var (at, radius, _) in magma )
		{
			foreach ( var tower in Scene.GetAll<Tower>() )
			{
				if ( tower.WorldPosition.WithZ( 0 ).Distance( at.WithZ( 0 ) ) <= radius ) tower.Stun( 0.25f, null );
			}
		}

		if ( Move( "FireballActionModel" ) is { } fireball )
		{
			// The game counts the fireballs' heats in quarters.
			var at = fireball.Numbers( "heat" ).Select( f => BitConverter.SingleToInt32Bits( f ) / 100f ).ToArray();
			if ( heatFired < at.Length && heat >= at[heatFired] * most )
			{
				heatFired++;
				Fireballs( fireball );
			}
		}
		if ( heat < most ) return;
		heat = 0;
		heatFired = 0;
		Play( overheat.Text( "animation" ) );
		Hear( overheat.Texts( "sounds" ) );
		Projectile.Shown( overheat.Text( "explosion" ), WorldPosition, WorldRotation, 0, 1 );
		Projectile.Shown( overheat.Text( "fullscreen" ), WorldPosition, WorldRotation, 0, 1 );
		foreach ( var tower in Scene.GetAll<Tower>() ) tower.Stun( overheat.Number( "stun" ), overheat.Text( "stun" ) );
	}

	/// <summary>
	/// Throws a fireball at each of the towers the game picks: the closest, the furthest and the dearest. Each stuns its
	/// tower and leaves magma.
	/// </summary>
	void Fireballs( GameModel.BossMove fireball )
	{
		var towers = Scene.GetAll<Tower>().ToList();
		if ( towers.Count == 0 ) return;
		var here = WorldPosition.WithZ( 0 );
		foreach ( var aim in fireball.Texts( "targets" ) )
		{
			var tower = aim switch
			{
				"Close" => towers.MinBy( t => t.WorldPosition.WithZ( 0 ).Distance( here ) ),
				"Far" => towers.MaxBy( t => t.WorldPosition.WithZ( 0 ).Distance( here ) ),
				_ => towers.MaxBy( t => t.Spent )
			};
			var at = tower.WorldPosition;
			Projectile.Shown( fireball.Text( "fireball" ), at, Rotation.Identity, 1, 1 );
			Projectile.Shown( fireball.Text( "magma" ), at, Rotation.Identity, fireball.Number( "magmaTime" ), 1 );
			tower.Stun( fireball.Number( "stun" ), fireball.Text( "stunEffect" ) );
			Hear( fireball.Texts( "sounds" ), at );
			magma.Add( (at, fireball.Number( "magmaRadius" ) * BloonsTD6Mount.Scale, fireball.Number( "magmaTime" )) );
		}
		Act( fireball.Texts( "actions" ) );
	}

	/// <summary>
	/// The Diamondback: its tail's shield grows back a while after it is broken, and every share of its health lost
	/// lets out a diamond bloon.
	/// </summary>
	void Diamondback()
	{
		if ( Move( "DiamondbackBehaviorModel" ) is not { } diamondback ) return;
		if ( tailBroken && tailBack )
		{
			tailBroken = false;
			tail = tailAll;
			TailLeft = 1;
			Act( [diamondback.Text( "shieldRegrown" )] );
		}
		if ( Share > nextBleed ) return;
		nextBleed -= diamondback.Number( "bleed" );
		string diamond = $"DiamondbackDiamondBloon{(Elite ? EliteTag : "")}{Tier}";
		Release( BloonKind.Stats( diamond ), Distance - Spacing * BloonsTD6Mount.Scale );
	}

	/// <summary>
	/// A skull of the Diamondback's: its front middle breaks off and the rest close up behind the head, every
	/// segment does what it does at a skull (each middle left lets out bloons), its tail's shield comes back whole,
	/// and nothing touches it for a while.
	/// </summary>
	void DiamondbackSkull( GameModel.BossMove diamondback )
	{
		int middles = diamondback.Count( "middles" );
		if ( MiddlesBroken < middles ) MiddlesBroken++;
		string skull = diamondback.Text( "skull" );
		Act( [skull] );
		var middle = BloonKind.Stats( diamondback.Text( "middle" ) )?.Moves ?? [];
		for ( int i = MiddlesBroken; i < middles; i++ )
		{
			foreach ( var move in middle ) if ( move.Id == skull ) Do( move );
		}
		(tailBroken, tail, TailLeft) = (false, tailAll, 1);
		Act( [diamondback.Text( "shieldRegrown" )] );
		skullSafe = diamondback.Number( "skullInvulnerable" );
	}

	/// <summary>
	/// What of a hit a boss takes: none while it can't be touched; its shields and armour take it first. A hit
	/// can't take it past the next share of its health it does something at, if the game says so.
	/// </summary>
	bool BossHit( ref float damage, int set )
	{
		if ( !untouchable ) return false;
		if ( BossMoves.Length == 0 ) return true;
		if ( Dying || invulnerable || !entering || !skullSafe ) return false;
		// Its armour shrugs off the towers of the set it is immune to, and the boss under it with it.
		if ( armour > 0 && (immuneTo & set) != 0 )
		{
			Resisted( WorldPosition );
			return false;
		}
		bool armoured = shield > 0 || armour > 0;
		if ( shield > 0 )
		{
			float taken = MathF.Min( shield, damage );
			(shield, damage) = (shield - taken, damage - taken);
		}
		if ( armour > 0 )
		{
			float taken = MathF.Min( armour, damage );
			(armour, damage) = (armour - taken, damage - taken);
			ArmourLeft = armour / armourAll;
			if ( armour <= 0 ) immuneTo = 0;
		}
		if ( armoured ) ArmourHit( shield <= 0 && armour <= 0 );
		if ( tail > 0 && Move( "DiamondbackBehaviorModel" ) is { } diamondback )
		{
			float taken = MathF.Min( tail, damage * diamondback.Number( "tailDamage" ) );
			tail -= taken;
			damage -= taken / diamondback.Number( "tailDamage" );
			TailLeft = tail / tailAll;
			// The tail's shield sounds as its own segment says.
			ArmourHit( tail <= 0, BloonKind.Stats( diamondback.Text( "tail" ) )?.Moves );
			if ( tail <= 0 )
			{
				tailBroken = true;
				TailLeft = 0;
				tailBack = diamondback.Number( "shieldRegrow" );
				Act( [diamondback.Text( "shieldBroken" )] );
			}
		}
		foreach ( var (move, share) in nextShare )
		{
			if ( move.Yes( "preventFallthrough" ) ) damage = MathF.Min( damage, MathF.Max( 0, (Health - share * MaxHealth) / DamagePerLayer ) );
		}
		return true;
	}

	protected override bool BeginDeathSequence( IDamageable.DeathEvent death )
	{
		if ( Move( "SpawnDeathAnimModel" ) is not { } anim ) return false;
		Dying = true;
		dyingFor = anim.Number( "deathTime" );
		Play( anim.Text( "death" ) );
		return true;
	}

	/// <summary>
	/// Where a portal of a Phayze on a track has the bloons sent down it come out, if one has.
	/// </summary>
	internal static float? Portal( Scene scene, BloonTrack track )
	{
		foreach ( var boss in scene.GetAll<Bloon>() )
		{
			if ( boss.portal && boss.Track == track && !boss.Dying ) return boss.Distance;
		}
		return null;
	}

	/// <summary>
	/// How much the bosses about shorten every tower's reach, and lengthen its abilities' cooling down, as shares.
	/// </summary>
	internal static (float Range, float Cooldown) Zones( Scene scene )
	{
		float range = 0, cooldown = 0;
		foreach ( var boss in scene.GetAll<Bloon>() )
		{
			if ( boss.Dying ) continue;
			foreach ( var move in boss.BossMoves )
			{
				if ( move.Kind == "RangeReductionZoneModel" ) range += move.Number( "range" );
				if ( move.Kind == "AbilityCooldownZoneModel" ) cooldown -= move.Number( "cooldown" );
			}
		}
		return (range, cooldown);
	}

	// The Diamondback's middles and tail, drawn where its head has been.
	readonly List<(ModelRenderer Renderer, float Behind, string Part)> segments = [];
	readonly List<Vector3> trail = [];
	string segmentsFor;
	string layered;

	/// <summary>
	/// Draws a boss as it is, for everyone: its model for its tier, the animation the host has it play, and how
	/// broken it, its armour and its shields are.
	/// </summary>
	void ShowBoss()
	{
		if ( BossMoves.Length == 0 && !IsTieredBoss ) return;
		if ( Networking.IsHost && Dying && dyingFor )
		{
			// What is left of it shows as it goes.
			if ( Move( "BloonDeathEffectModel" )?.Effect( "effect" ) is { } left ) Projectile.Shown( left.Asset, WorldPosition, WorldRotation, left.Lifespan, left.Scale );
			FinishDeath();
		}

		if ( IsTieredBoss && shown != Stats.Id )
		{
			shown = Stats.Id;
			if ( BloonArt.Boss( BossName, Elite, Tier, BossName == "Diamondback" ? "Head" : "" ) is { } model ) Art.Model = model;
			posed = null;
		}
		if ( Art.IsValid() ) Art.Enabled = !Introducing;
		if ( Art is not SkinnedModelRenderer skinned || UnityMotionPlayer.Follow( skinned ) is not { } player ) return;

		string idle = UnityMotionPlayer.Clip( skinned.Model, "Idle" );
		if ( Pose != posed && Pose is { } pose )
		{
			posed = Pose;
			string trigger = pose.Split( '#' )[0];
			if ( !player.Trigger( trigger, idle ) ) Log.Trace( $"{Stats?.Id} has no animation for {trigger}" );
			foreach ( var (segment, _, _) in segments )
			{
				if ( segment is SkinnedModelRenderer part ) UnityMotionPlayer.Follow( part )?.Trigger( trigger, UnityMotionPlayer.Clip( part.Model, "Idle" ) );
			}
		}

		// How broken it is, and its armour and the Diamondback's tail.
		int states = Move( "AnimDamageStateModel" )?.Count( "states" ) is > 0 and var s ? s : 5;
		int state = Math.Clamp( (int)((1 - Share) * states), 0, states - 1 );
		string armourClip = ArmourLeft < 0 ? null : DamageClip( skinned.Model, "RockArmorDS", Math.Clamp( (int)((1 - ArmourLeft) * 5), 0, 4 ) );
		string tailClip = TailLeft < 0 ? null : TailLeft <= 0 ? "TailFortifiedRemoved" : $"TailFortifiedDS{Math.Clamp( (int)((1 - TailLeft) * 5), 0, 4 )}";
		string layers = $"{state} {armourClip} {tailClip}";
		if ( layers != layered )
		{
			layered = layers;
			player.Layers = [DamageClip( skinned.Model, "DS", state ), armourClip, tailClip];
			foreach ( var (segment, _, _) in segments )
			{
				if ( segment is SkinnedModelRenderer part && UnityMotionPlayer.Follow( part ) is { } follows ) follows.Layers = [DamageClip( part.Model, "DS", state ), null, tailClip];
			}
		}
		Segments();
	}

	// The clip that shows a model at a step of damage, of a kind: of the bloon itself, or of its armour.
	static string DamageClip( Model model, string kind, int state )
	{
		if ( model is null ) return null;
		for ( int i = 0; i < model.AnimationCount; i++ )
		{
			string name = model.GetAnimationName( i );
			if ( !name.EndsWith( $"{kind}{state}", StringComparison.OrdinalIgnoreCase ) ) continue;
			if ( kind == "DS" && (name.Contains( "TailFortified" ) || name.Contains( "RockArmor" )) ) continue;
			return name;
		}
		return null;
	}

	/// <summary>
	/// The Diamondback's body follows its head along the way it has come, a segment at a time.
	/// </summary>
	void Segments()
	{
		if ( BossName != "Diamondback" || Move( "DiamondbackBehaviorModel" ) is not { } diamondback ) return;
		var scale = BloonsTD6Mount.Scale;
		if ( segmentsFor != $"{Stats.Id}/{MiddlesBroken}" )
		{
			segmentsFor = $"{Stats.Id}/{MiddlesBroken}";
			foreach ( var (old, _, _) in segments ) if ( old.IsValid() ) old.GameObject.Destroy();
			segments.Clear();
			int middles = Math.Max( 0, diamondback.Count( "middles" ) - MiddlesBroken );
			for ( int i = 0; i <= middles; i++ )
			{
				string part = i < middles ? "Middle" : "Tail";
				if ( BloonArt.Boss( BossName, Elite, Tier, part ) is not { } model ) continue;
				var holder = new GameObject( false, $"Diamondback {part}" ) { NetworkMode = NetworkMode.Never };
				var drawn = UnityMotionPlayer.Draw( holder, model, true );
				holder.Enabled = true;
				float behind = (diamondback.Number( "headSpacing" ) + diamondback.Number( "spacing" ) * (i + 0.5f) + (i == middles ? diamondback.Number( "tailSpacing" ) : 0)) * scale;
				segments.Add( (drawn, behind, part) );
			}
		}

		// Where the head has been, nearest first, a point for every so far it went.
		if ( trail.Count == 0 || trail[0].Distance( WorldPosition ) > scale ) trail.Insert( 0, WorldPosition );
		// What lies further back than the tail is let go.
		float longest = segments.Count > 0 ? segments.Max( s => s.Behind ) + 4 * scale : 0, walked = WorldPosition.Distance( trail[0] );
		for ( int i = 1; i < trail.Count; i++ )
		{
			walked += trail[i].Distance( trail[i - 1] );
			if ( walked <= longest ) continue;
			trail.RemoveRange( i + 1, trail.Count - i - 1 );
			break;
		}
		foreach ( var (segment, behind, _) in segments )
		{
			if ( !segment.IsValid() ) continue;
			var (at, ahead) = Along( behind );
			segment.WorldPosition = at;
			if ( !ahead.IsNearZeroLength ) segment.WorldRotation = Rotation.LookAt( ahead.WithZ( 0 ) );
			segment.WorldScale = WorldScale;
			segment.Enabled = Art.Enabled;
		}
	}

	// A place so far back along where the head has been, and the way on from it.
	(Vector3 At, Vector3 Ahead) Along( float behind )
	{
		var from = WorldPosition;
		var way = WorldRotation.Forward;
		foreach ( var point in trail )
		{
			float gap = from.Distance( point );
			if ( gap >= behind && gap > 0 ) return (Vector3.Lerp( from, point, behind / gap ), (from - point).Normal);
			if ( gap > 0 ) way = (from - point).Normal;
			behind -= gap;
			from = point;
		}
		return (from - way * behind, way);
	}

	protected override void OnDestroy()
	{
		ForgetSegments();
		base.OnDestroy();
	}

	void ForgetSegments()
	{
		foreach ( var (segment, _, _) in segments ) if ( segment.IsValid() ) segment.GameObject.Destroy();
		segments.Clear();
	}
}
