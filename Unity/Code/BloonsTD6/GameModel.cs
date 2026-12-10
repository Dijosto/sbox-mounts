using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Unity.Formats;

namespace Unity.BloonsTD6;

/// <summary>
/// The game's own numbers: what each bloon and monkey is, and the bloons each round sends.
/// The rounds are an asset. The rest is the model the game simulates, which it keeps in one file of its own
/// format: every object in it, numbered, one kind after another.
/// </summary>
internal sealed partial class GameModel
{
	public List<Bloon> SkippedBloons = [];

	// What a decoding tool asks to be listed while the model is read; nothing, in the game.

	/// <summary>
	/// Speed is in the game's units a second. A hit is shrugged off if it shares a bit with <see cref="Immune"/>.
	/// </summary>
	public sealed record Bloon( string Id, string BaseId, float Speed, float Health, int Immune, string[] Tags, string[] Children )
	{
		public bool Has( string tag ) => Array.IndexOf( Tags, tag ) >= 0;

		/// <summary>
		/// What a boss does, or a bloon a boss makes: nothing, for the rest.
		/// </summary>
		public BossMove[] Moves { get; init; } = [];

		/// <summary>
		/// The game's list of what the bloon does, of which <see cref="Moves"/> is what is read.
		/// </summary>
		internal int Behaviours { get; init; }

		/// <summary>
		/// Which of an overlay's pictures fits the bloon (the game's BloonOverlayClass: 0 for a red, up to the bosses
		/// and the wild bloon), or -1 for none.
		/// </summary>
		public int OverlayClass { get; init; } = -1;

		public bool IsBoss => Has( BossTag );
	}

	/// <summary>
	/// The tag of the game's bosses and the bloons they make.
	/// </summary>
	public const string BossTag = "Boss";

	/// <summary>
	/// Something a boss does, by the name of the game's class for it, with its fields by name: an action, which
	/// its triggers start by its <see cref="Id"/>; a trigger; or how it is all the time.
	/// </summary>
	public sealed record BossMove( string Kind, IReadOnlyDictionary<string, object> Values )
	{
		public string Id => Text( "id" );
		public float Number( string name ) => Values.GetValueOrDefault( name ) switch { float f => f, int i => i, _ => 0 };
		public int Count( string name ) => Values.GetValueOrDefault( name ) is int i ? i : 0;
		public bool Yes( string name ) => Values.GetValueOrDefault( name ) is true;
		public string Text( string name ) => Values.GetValueOrDefault( name ) as string;
		public string[] Texts( string name ) => Values.GetValueOrDefault( name ) as string[] ?? [];
		public float[] Numbers( string name ) => Values.GetValueOrDefault( name ) as float[] ?? [];
		public int[] Flags( string name ) => Values.GetValueOrDefault( name ) as int[] ?? [];
		public Effect? Effect( string name ) => Values.GetValueOrDefault( name ) as Effect?;

		public override string ToString() => $"{Kind} " + string.Join( " ", Values.Select( v => $"{v.Key}={v.Value switch { string[] t => "[" + string.Join( ",", t ) + "]", float[] f => "[" + string.Join( ",", f ) + "]", int[] n => "[" + string.Join( ",", n ) + "]", null => "-", var o => o }}" ) );
	}

	/// <summary>
	/// How a weapon lets its projectiles go: one, so many evenly over an angle, so many anywhere within an
	/// angle, or so many side by side over a width.
	/// </summary>
	public enum Emit { Single, Arc, Random, Parallel, Line }

	public sealed record Emission( Emit Kind, int Count, float Spread )
	{
		public static readonly Emission One = new( Emit.Single, 1, 0 );

		/// <summary>How far from what it aims at each lands, at random: a mortar's shells.</summary>
		public float Scatter { get; init; }

		/// <summary>Another projectile it lets go with each throw.</summary>
		public Projectile Also { get; init; }

		/// <summary>
		/// How many it lets go one after another, and how long between each: a Bomber Ace's string of bombs.
		/// </summary>
		public (int Count, float Every)? OverTime { get; init; }

		/// <summary>
		/// Of projectiles let go side by side: how far ahead of the weapon they start, and how far to the side the first is.
		/// </summary>
		public float Ahead { get; init; }

		/// <summary>
		/// Where its projectiles leave from, if the game gives places for them: each sideways, ahead and up of
		/// the tower and turned so far from the way it aims. One throw's projectiles are shared out among
		/// them if <see cref="AcrossMarkers"/>: otherwise each throw leaves from the next in turn.
		/// </summary>
		public (Vector3 Eject, float Turned)[] Markers { get; init; } = [];
		public bool AcrossMarkers { get; init; }
		public float FirstAt { get; init; }
		public bool InLine { get; init; }

		/// <summary>
		/// A line is a beam: it hits what lies between the tower and what it aims at, or as far as it reaches
		/// if not <see cref="ToTarget"/>, and is drawn as <see cref="Beam"/>, a picture <see cref="BeamLength"/>
		/// long in the game's units, for <see cref="BeamFor"/> seconds, with an effect at each end.
		/// </summary>
		public string Beam { get; init; }
		public float BeamLength { get; init; }
		public float BeamFor { get; init; }
		public bool ToTarget { get; init; }
		public Effect? AtStart { get; init; }
		public Effect? AtEnd { get; init; }
	}

	/// <summary>
	/// When a projectile makes another: on touching a bloon, or when it is used up or its time is out.
	/// </summary>
	public enum When { Contact, Spent, Midway }

	/// <summary>
	/// What a projectile makes, when, and how. What it makes midway it makes once, when it has used up so much
	/// of its pierce or lived so much of its life, of each as a share: or when it is spent, if neither came.
	/// </summary>
	public sealed record Made( When When, Emission Emission, Projectile Projectile )
	{
		public float Pierced { get; init; } = 1;
		public float Lived { get; init; } = -1;
	}

	/// <summary>
	/// What a weapon lets go. Distances are in the game's units, times in seconds.
	/// </summary>
	public sealed record Projectile
	{
		public string Id, Display;

		/// <summary>
		/// How many bloons it can hit, and how near its centre one has to come.
		/// </summary>
		public float Pierce, Radius;

		/// <summary>
		/// <see cref="CantPop"/> is the bloon immunities that stop its damage.
		/// </summary>
		public bool Damages;
		public float Damage;
		public Bonus[] Bonuses = [];

		/// <summary>
		/// More damage while the player has so much cash: how many times as much, how much more, from how much cash,
		/// and the name those of one kind go by, of which only the most it has reached counts. A Trade Empire's shots.
		/// </summary>
		public (float Times, float Add, float From, string Stack)[] ForCash = [];

		/// <summary>
		/// The damage it does to a bloon of a kind.
		/// </summary>
		public float DamageTo( Bloon bloon )
		{
			float damage = Damage, times = 1;
			foreach ( var bonus in Bonuses )
			{
				if ( bloon is null || !bonus.Meets( bloon ) ) continue;
				damage += bonus.Add;
				times *= bonus.Times;
			}
			return damage * times;
		}
		public int CantPop;

		/// <summary>
		/// Damage it leaves a bloon taking: so much, so often, for so long.
		/// </summary>
		public float WearDamage, WearEvery, WearFor;

		/// <summary>
		/// The damage over time it leaves on the bloons it touches, each by its own name.
		/// </summary>
		public Dot[] Dots = [];

		/// <summary>
		/// Which bloons it can touch at all, beyond whether it sees camo.
		/// </summary>
		public BloonFilter[] Filters = [];
		public bool Lets( Bloon bloon ) => BloonFilter.All( Filters, bloon );

		/// <summary>
		/// A projectile with a speed flies straight for its lifespan. Without one it stays where it is made
		/// for its <see cref="Age"/>, unless it is thrown to where it is aimed in <see cref="LobTime"/>, or
		/// lands there at once.
		/// </summary>
		public float Speed, Lifespan, Age, LobTime, LobSpeed, Spin;
		public bool Instant, Lobbed, Homing, Returns;

		/// <summary>
		/// How fast what follows its target turns to it, in degrees a second; nothing for at once.
		/// </summary>
		public float TurnRate;

		/// <summary>
		/// Whether it bounces off what stands in its way, and whether it can then hit again the bloons it has hit.
		/// </summary>
		public bool Rebounds, HitsAgain;

		/// <summary>
		/// Whether it bounces back off the edge of the map, as the game's do off the edge of the screen, and whether it
		/// can then hit again the bloons it has hit.
		/// </summary>
		public bool KeepsToMap, HitsAgainOffEdge;

		/// <summary>
		/// What it puts in a trance: a bloon so taken goes round where it was hit from, so many radians a second
		/// (a blimp at its own), for so many seconds, so far out, then back on its track; not again for a time.
		/// </summary>
		public Trance Trance;

		/// <summary>
		/// Whether it draws what it touches into its tower, to be shredded there, and the tags of what it leaves.
		/// </summary>
		public string[] SucksBut;

		/// <summary>
		/// The more bloons there are about, the harder it hits: so much more for every so much of their
		/// strength on the field, up to the most.
		/// </summary>
		public (float Every, float Adds, float Most)? Wrath;

		/// <summary>
		/// How far to either side of the way it goes it touches anything, in degrees: all round if none.
		/// </summary>
		public float Cone;

		/// <summary>
		/// Whether it is shown the same way up whichever way it goes.
		/// </summary>
		public bool Unturned;

		/// <summary>
		/// How big it is drawn through its flight, as so many sizes from its start to its end: or, if none,
		/// the size it starts at, the most it grows to and how much it grows a second.
		/// </summary>
		public float[] Scales = [];
		public float GrowFrom, GrowTo, GrowBy;

		/// <summary>
		/// What is shown where it is let go.
		/// </summary>
		public Effect? Emitted;

		/// <summary>
		/// What is left of the speed of a bloon it touches, and for how long.
		/// </summary>
		public float SlowTo = 1, SlowFor;
		public bool Freezes, SlowsBlimps;

		/// <summary>
		/// The game's overlay laid over a bloon it slows or freezes, for as long as that lasts.
		/// </summary>
		public string HoldOverlay;

		public bool SeesCamo;
		public List<Made> Makes = [];

		/// <summary>
		/// The towers of which one is put where the projectile ends, if it makes one.
		/// </summary>
		public Tower[] Builds = [];

		/// <summary>
		/// What is shown and heard where it touches a bloon and where it is spent.
		/// </summary>
		public List<Shown> Effects = [];
		public List<Heard> Sounds = [];

		/// <summary>
		/// Lightning lands at once and then jumps on, this many times, to a bloon this near the last. It is
		/// drawn as one of <see cref="Bolts"/>, each as long as <see cref="BoltLengths"/> says, for
		/// <see cref="BoltFor"/> seconds.
		/// </summary>
		public int Jumps;
		public float JumpRange, BoltFor;

		/// <summary>
		/// It knocks what it hits back along the track for a moment, at so many times its speed: light bloons,
		/// heavy ones (lead, ceramic) and blimps each by their own share.
		/// </summary>
		public (float Light, float Heavy, float Blimp, float For)? Knocks;
		/// <summary>It blows what it hits back along the track, as far as from the least to the most, as often as the chance.</summary>
		public (float Least, float Most, float Chance, bool Blimps)? Blows;
		/// <summary>What has <see cref="BlowsTag"/> is blown only so far a share; what it blows has, or hasn't, one of <see cref="BlowsOnly"/>.</summary>
		public float BlowsShare = 1;
		public string BlowsTag;
		public string[] BlowsOnly = [];
		public bool BlowsOnlyThose;
		/// <summary>It shoves blimps back along the track as it hits them, the bigger the less.</summary>
		public (float By, float Moab, float Bfb, float Ddt, float Zomg)? Shoves;
		public bool ShovesOnlyBlimps;

		/// <summary>
		/// On hitting a bloon it goes on to the nearest it hasn't hit, within so far (but no nearer than so far),
		/// as many times as it may: a glaive. With none to go to, it is spent if <c>Ends</c>.
		/// </summary>
		public (float Within, float Least, int Most, bool Ends)? Ricochets;

		/// <summary>It gathers speed as it goes, so much a second, up to the most (or loses it, down to the most).</summary>
		public (float By, float Most)? Speeds;

		/// <summary>How old it is when it begins to fade out over the rest of its life (none if not above zero).</summary>
		public float FadesAt;

		/// <summary>How long what is let go above the ground takes to fall to it (it doesn't fall if not above zero).</summary>
		public float FallsFor;

		/// <summary>How often it forgets what it has hit and can hit it again (never if not above zero).</summary>
		public float Forgets;

		/// <summary>How often it gets its whole pierce back (never if not above zero).</summary>
		public float Refreshes;

		/// <summary>It is as wide as the tower reaches and so much more, drawn at its own size for a width of so much.</summary>
		public (float Past, float Drawn)? Linked;

		/// <summary>What it shows as it is made, and whether at the tower that lets it go.</summary>
		public (Effect Effect, bool AtTower)? Pops;

		/// <summary>How high above its path it is drawn, through its flight.</summary>
		public float[] Heights = [];

		/// <summary>What the bloons it touches do if they pop within so long: let projectiles go, or give cash.</summary>
		public PopMark[] OnPop = [];

		/// <summary>What it lets go from each bloon it hurts, how, and how long before it may again.</summary>
		public (Projectile Projectile, Emission Emission, float Wait)? OnDamage;

		/// <summary>
		/// As it goes it lets another projectile go so often at a bloon within its reach, if it must have one: a ball of lightning.
		/// </summary>
		public (Projectile Projectile, Emission Emission, float Every, bool NeedsTarget, float Range, bool Once)? Pulses;
		public string[] Bolts = [];
		public float[] BoltLengths = [];

		/// <summary>
		/// The models of one that looks different as it wears out, from spent to whole: a pile of spikes.
		/// </summary>
		public string[] Worn = [];

		/// <summary>
		/// Whether it is thrown to lie where it lands until bloons come to it, as spikes do.
		/// </summary>
		public bool Waits => Lobbed && (Damages || Eats is not null) && Age > Brief;

		/// <summary>
		/// A projectile that stays where it is no longer than this goes off at once.
		/// </summary>
		public const float Brief = 0.5f;

		/// <summary>
		/// Whether it does anything to a bloon, itself or by what it makes.
		/// </summary>
		/// <summary>
		/// How far it flies, picked anew each time between these two, in the game's units: when set, its life is that.
		/// </summary>
		public (float Least, float Most)? Flies;

		/// <summary>
		/// Whether, flying, it touches no bloons on its way: a cluster bomb's bomblets go their whole length.
		/// </summary>
		public bool Unchecked;

		/// <summary>
		/// An acid splash's lasting: how long where it lands on bloons, and how long, how wide and with what pierce it
		/// lies as a pool where it lands on none. What it is then, if it lies at all.
		/// </summary>
		public (float HitLife, float MissLife, float MissRadius, float MissPierce)? Pool;
		public Projectile Missed;

		/// <summary>
		/// The bloon it turns what it touches into, if any.
		/// </summary>
		public string MorphsTo;

		/// <summary>
		/// Whether it goes when the tower that threw it does.
		/// </summary>
		public bool GoesWithTower;

		/// <summary>
		/// How much more of its pierce bloons with some tags take than one: a falcon's grab carries fewer heavy bloons.
		/// </summary>
		public (string Tag, int More)[] Costs = [];

		/// <summary>
		/// What it leaves a bloon carrying, and for how long: icicles that hurt the bloons that run into it.
		/// </summary>
		public (Projectile Carried, float For)? GivesCarry;

		/// <summary>
		/// Whether it leaves frozen bloons alone.
		/// </summary>
		public bool PassesFrozen;

		/// <summary>
		/// How many times as much the tower that throws it hurts a bloon it has marked, and for how long: a Desperado's mark.
		/// </summary>
		public (float Times, float For)? MarksFor;

		/// <summary>
		/// Whether only the bloon it was aimed at goes on being hurt: what a falcon carries, not the rest it grabbed.
		/// </summary>
		public bool WearsTargetOnly;

		/// <summary>
		/// How much of its pierce a bloon takes.
		/// </summary>
		public int Cost( Bloon bloon )
		{
			int more = 0;
			foreach ( var (tag, extra) in Costs ) if ( bloon is not null && bloon.Has( tag ) ) more = Math.Max( more, extra );
			return 1 + more;
		}

		/// <summary>
		/// What a bloon trap does: how much of the bloons' worth it takes, how many times that it pays, what it
		/// leaves once full, and how long it takes to close.
		/// </summary>
		public (float Holds, float Pays, Projectile Full, float Closes)? Eats;

		public bool Useful => Damages || Trance is not null || SucksBut is not null || SlowFor > 0 || Makes.Count > 0 || Builds.Length > 0 || Cash > 0 || Brew is not null || Knocks is not null || Blows is not null || Shoves is not null || Pulses is not null || OnPop.Length > 0 || MorphsTo is not null || Eats is not null;

		/// <summary>
		/// What it does for a tower it is thrown at, and for how long: for good if no time. Such a one is
		/// thrown at towers, not bloons.
		/// </summary>
		public Buff Brew;
		public float BrewFor;

		/// <summary>
		/// What it is worth, if it is cash, and how near it is picked up from, in the game's units.
		/// </summary>
		public float Cash, Collects;

		/// <summary>
		/// Whether what lands it takes the bloon it holds up with it: a falcon's talons.
		/// </summary>
		public bool Carries;

		/// <summary>
		/// The same, doing more damage and going through more bloons.
		/// </summary>
		public Projectile Stronger( float damage, float pierce, bool popsLead = false, IReadOnlyList<Bonus> bonuses = null )
		{
			return this with { Damage = Damage + damage, Pierce = Pierce + pierce, CantPop = popsLead ? CantPop & ~Lead : CantPop, Bonuses = bonuses is { Count: > 0 } ? [.. Bonuses, .. bonuses] : Bonuses };
		}

		/// <summary>
		/// Whether it is something that lies where it lands to be picked up: a banana.
		/// </summary>
		public bool Collected => Cash > 0 && Collects > 0;

		/// <summary>
		/// Whether it is there to leave something to be picked up, such as a plane that drops a crate: it
		/// is sent whether or not there is a bloon to send it at.
		/// </summary>
		public bool Delivers => !Damages && Makes.Any( m => m.Projectile.Collected );

		/// <summary>
		/// Whether it is cash, picked up or not: what is not picked up is had at once.
		/// </summary>
		public bool Pays => Cash > 0;
	}

	/// <summary>
	/// Something the game shows for a while and then takes away. <see cref="Asset"/> names its prefab.
	/// </summary>
	public readonly record struct Effect( string Asset, float Lifespan, float Scale );

	public sealed record Shown( When When, Effect Effect );

	/// <summary>
	/// What a bloon does if it pops within so long of being touched: lets a projectile go, how, or gives so many times
	/// what it was worth and so much more, with what is shown.
	/// </summary>
	public sealed record PopMark( float For, Projectile Projectile, Emission Emission, float Times, Effect? Shown, float More = 0 );

	/// <summary>
	/// A sound, as the takes of it there are to pick from.
	/// </summary>
	public sealed record Heard( When When, string[] Takes );

	/// <summary>
	/// A weapon lets its projectiles go every <see cref="Interval"/> seconds, with an effect and a sound
	/// of its own if it has them.
	/// </summary>
	public sealed record Weapon( float Interval, Emission Emission, Projectile Projectile, Effect? Fired, string[] Sounds )
	{
		/// <summary>
		/// How many times it is used in a round, if it is used only so many.
		/// </summary>
		public int PerRound { get; init; }

		/// <summary>
		/// Where what it throws leaves the tower, from the tower's feet as it faces what it attacks: to its
		/// left, ahead and up, in the game's units. Nothing if it leaves from the middle of the tower.
		/// </summary>
		public Vector3 Eject { get; init; }

		/// <summary>
		/// How fast the way it throws turns, in degrees a second: what it throws leaves in a spiral.
		/// </summary>
		public float Spin { get; init; }

		/// <summary>
		/// What it throws instead, now and then: each of these on every so many throws of it, the first given
		/// winning where two fall on the same throw.
		/// </summary>
		public Alternate[] Alternates { get; init; } = [];

		/// <summary>
		/// What is shown as it throws every other time, where it shows two things by turns.
		/// </summary>
		public Effect? SecondFired { get; init; }
		/// <summary>The animation state it plays as it attacks, by its place in the tower's animation controller (-1 when unknown).</summary>
		public int Animation { get; init; } = -1;
		/// <summary>The animation states it goes through, one attack after another, or picks among at random.</summary>
		public (int From, int To, bool Random)? Cycle { get; init; }
		/// <summary>It goes off from what the tower flies: what doesn't fly from there goes off beneath it, a downdraft.</summary>
		public bool FromAircraft { get; init; }
		/// <summary>Each attack is a burst of so many shots, so long apart.</summary>
		public (float Every, int Count)? Burst { get; init; }
		/// <summary>The state its aircraft plays as it fires (none if not above zero).</summary>
		public int AircraftState { get; init; } = -1;
		/// <summary>The place among its attack's weapons of one that stands in for it (none if below zero).</summary>
		public int AlsoFires { get; init; } = -1;
		/// <summary>The weapon that fires in its place, from the other side of the tower, when the target is on that side.</summary>
		public Weapon Then { get; init; }
		/// <summary>It fires only in another's place, never by itself.</summary>
		public bool Follows { get; init; }

		/// <summary>
		/// The most of what it throws, by its name, the tower may have out at once: a bloon trap's one.
		/// </summary>
		public (string Id, int Most)? Limit { get; init; }

		/// <summary>
		/// Whether it fires only while the aircraft it fires from is over the track.
		/// </summary>
		public bool OverTrack { get; init; }
	}

	/// <summary>
	/// A projectile a weapon throws in place of its own on every so many throws, how it is let go then, and
	/// which of them wins where two fall on the same throw (the higher).
	/// </summary>
	public sealed record Alternate( Projectile Projectile, Emission Emission, int Every, int Priority )
	{
		/// <summary>The animation state it plays instead of the weapon's own, if it has one (0 is none).</summary>
		public int Animation { get; init; }
	}

	/// <summary>
	/// A spot the player picks for a tower to fire at: the mark the game shows on it and how big, whether it
	/// must be within the tower's reach, and whether the tower starts on the nearest point of the track.
	/// </summary>
	public sealed record PointAim( string Mark, float MarkScale, bool InReach, bool StartsOnTrack );

	public sealed record Attack( float Range, Weapon[] Weapons, bool SeesCamo )
	{
		/// <summary>
		/// How it fires at a spot the player picks, the way the game's mortar does, if it can.
		/// </summary>
		public PointAim Point { get; init; }
		public bool AtPoint => Point is not null;

		/// <summary>
		/// Which bloons it may aim at, beyond whether it sees camo.
		/// </summary>
		public BloonFilter[] Filters { get; init; } = [];
		public bool Lets( Bloon bloon ) => BloonFilter.All( Filters, bloon );

		/// <summary>
		/// What is shown on the tower while it attacks.
		/// </summary>
		public Effect? While { get; init; }

		/// <summary>How long after it last attacks it is still attacking, for what it shows meanwhile.</summary>
		public float WhileFor { get; init; }

		/// <summary>What is shown once as it stops attacking.</summary>
		public Effect? WhileEnds { get; init; }

		/// <summary>How wide what is shown while it attacks is drawn at its own size, in the game's units, if it is drawn as wide as the tower reaches.</summary>
		public float WhileDrawn { get; init; }

		/// <summary>How far round past what it attacks the tower turns, in degrees: none if it doesn't turn.</summary>
		public float? Turned { get; init; }

		/// <summary>
		/// Where it puts what it throws instead of at a bloon, if it puts it somewhere of its own: anywhere on land
		/// between so near and so far from the tower, rather within so far of the track, and so far from what it
		/// put down before, in the game's units.
		/// </summary>
		public (float Near, float Far, float Track, float Apart)? Places { get; init; }

		/// <summary>
		/// Whether it puts what it throws down on the track where it comes nearest the tower: a bloon trap.
		/// </summary>
		public bool ClosestTrack { get; init; }

		/// <summary>
		/// How wide a slice round the tower it looks in, in degrees, how far round that slice is, and whether that is
		/// round the map rather than round the way the tower faces: each of a Mermonkey's tentacles reaches its own side.
		/// </summary>
		public (float Wide, float Round, bool OfMap)? Sector { get; init; }

		/// <summary>
		/// Whether it is what a submarine attacks with while it is down, and with nothing else then.
		/// </summary>
		public bool Submerged { get; init; }

		/// <summary>
		/// Whether it leaves frozen bloons alone: Absolute Zero freezes again only what has thawed.
		/// </summary>
		public bool PassesFrozen { get; init; }

		/// <summary>
		/// The name the game knows it by.
		/// </summary>
		public string Name { get; init; }

		/// <summary>
		/// How near the tower a bloon may be and still be too near to attack: a Desperado's rifle.
		/// </summary>
		public float Nearest { get; init; }

		/// <summary>
		/// The attack of the same tower that, while it has something to attack, this one leaves to it: a Desperado's
		/// pistol leaves to the rifle what is far enough for that.
		/// </summary>
		public string LeavesTo { get; init; }

		/// <summary>
		/// Whether its helicopter can be set to chase the bloons it attacks, rather than wait where it is sent.
		/// </summary>
		public bool Pursues { get; init; }

		/// <summary>
		/// Whether it leaves alone bloons it has marked already.
		/// </summary>
		public bool PassesMarked { get; init; }

		/// <summary>
		/// How far to either side of the track's middle what it throws onto the track can land.
		/// </summary>
		public float OffTrack { get; init; }

		/// <summary>What is shown on the tower that put it down each time it attacks: a trance totem's song on its mermonkey.</summary>
		public Effect? OnParent { get; init; }
	}

	/// <summary>
	/// How strong a beast is and can be made by other handlers' beasts of its kind joining it, and how much
	/// less time between attacks, how many more bloons gone through and how much more damage that is at its
	/// strongest. <see cref="Path"/> is its kind: fish, lizard or bird.
	/// </summary>
	public sealed record Pet( int Path, int Base, int Max, float Faster, int Pierce, int Damage );

	/// <summary>
	/// A beast as it is at a strength.
	/// </summary>
	public static Tower Powered( Tower beast, int power )
	{
		if ( beast.Pet is not { } pet || pet.Max <= pet.Base ) return beast;
		float share = Math.Clamp( (power - pet.Base) / (float)(pet.Max - pet.Base), 0, 1 );
		if ( share <= 0 ) return beast;
		return beast with
		{
			Attacks = [.. beast.Attacks.Select( a => a with
			{
				Weapons = [.. a.Weapons.Select( w => w with { Interval = w.Interval * (1 - pet.Faster * share), Projectile = w.Projectile.Stronger( pet.Damage * share, pet.Pierce * share ) } )]
			} )]
		};
	}

	/// <summary>
	/// What a tower does for the towers near it: those no further off than <see cref="Radius"/>, or than its
	/// own range if that is nothing, or all of them if it is less. It reaches further by a share and by so
	/// much, takes <see cref="RateTimes"/> as long between attacks, goes through more bloons and sees camo
	/// ones. <see cref="Only"/> names the kinds of tower it is for, if not all, and of several with one
	/// <see cref="Id"/> a tower has one.
	/// </summary>
	public sealed record Buff( string Id, float Radius, bool Own, string[] Only, float RangeTimes, float RangeAdd, float RateTimes, float Pierce, bool SeesCamo, float Damage = 0, bool PopsLead = false )
	{
		/// <summary>
		/// More damage it gives against some kinds of bloon.
		/// </summary>
		public Bonus[] Bonuses { get; init; } = [];
	}

	/// <summary>
	/// More damage to bloons of some kinds: those with any of <see cref="Tags"/>, or with <see cref="All"/> of
	/// them. So much is added, then the whole is so many times as much.
	/// </summary>
	/// <summary>
	/// One of the game's rules for which bloons something can touch, as its filters decide: one without a
	/// tag, one with (or, <see cref="Flip"/>ped, without) any of some tags, or a blimp (or, flipped, no blimp).
	/// </summary>
	public sealed record BloonFilter( int Kind, string[] Tags, bool Flip )
	{
		public const int WithoutTag = 0, WithTags = 1, Blimps = 2;

		public bool Lets( Bloon bloon ) => bloon is null || Kind switch
		{
			WithoutTag => !bloon.Has( Tags[0] ),
			WithTags => Tags.Any( bloon.Has ) != Flip,
			// The game's own mark of a blimp is its "Moabs" tag.
			_ => bloon.Has( "Moabs" ) != Flip,
		};

		public static bool All( BloonFilter[] filters, Bloon bloon ) => Array.TrueForAll( filters, f => f.Lets( bloon ) );
	}

	/// <summary>
	/// Damage a projectile leaves a bloon taking: so much every so often, for so long, through so many of its
	/// layers, stopped by what <see cref="CantPop"/> names. One of a name takes the place of the last. It starts
	/// at once, or after a wait; it can be left only on the bloons its filters let, by a chance, and only if
	/// the hit itself hurt. Some show an effect on the bloon, and lay one of the game's overlays over it.
	/// </summary>
	/// <summary>
	/// A trance: how fast a bloon goes round, and a blimp, in radians a second; for how long; how far out, in the
	/// game's units; and how long until it can be put in one again.
	/// </summary>
	/// <summary>
	/// What a bloonscrapper holds and shreds: how many bloons at once, how fast it draws them in (the game's units a
	/// second), how many hits each takes a shred, how often it shreds, and what each hit does.
	/// </summary>
	/// <summary>
	/// A bloonscrapper: how many it holds, how fast it draws them in, how many times it shreds one before letting it
	/// go, how often, what a shred does, and, if anything, how long it goes on shredding one instead.
	/// </summary>
	public sealed record Scrapper( int Holds, float Pulls, int Hits, float Every, Projectile Shreds, float HoldsFor = 0 );

	public sealed record Trance( float Pace, float BlimpPace, float Seconds, float Radius, float Again );

	public sealed record Dot( string Id, float Damage, float Every, float For, int CantPop, int Layers, bool Now, float Delay, BloonFilter[] Filters, float Chance, bool OnlyIfHurt, Bonus[] Bonuses, Effect? Shown, string Overlay )
	{
		public float DamageTo( Bloon bloon )
		{
			float damage = Damage, times = 1;
			foreach ( var bonus in Bonuses )
			{
				if ( bloon is null || !bonus.Meets( bloon ) ) continue;
				damage += bonus.Add;
				times *= bonus.Times;
			}
			return damage * times;
		}
	}

	public readonly record struct Bonus( string[] Tags, bool All, float Times, float Add, bool Kinds = false )
	{
		// Of kinds, it is any bloon of one of them, camo, regrowing or fortified as it may be.
		public bool Meets( Bloon bloon ) => Kinds ? Tags.Any( k => string.Equals( k, bloon.BaseId, StringComparison.OrdinalIgnoreCase ) || string.Equals( k, bloon.Id, StringComparison.OrdinalIgnoreCase ) )
			: All ? Tags.All( bloon.Has ) : Tags.Any( bloon.Has );
	}

	/// <summary>
	/// Upgrades a tower makes cheaper for the towers in its reach, or everywhere: by a share of their price,
	/// for steps up to <see cref="Furthest"/> along a path, of the kinds named or of any. Of several by one
	/// <see cref="Id"/> a tower has one.
	/// </summary>
	public sealed record Discount( string Id, float Share, int Furthest, string[] Only, bool Everywhere, bool Own );

	/// <summary>
	/// Bloons a tower slows while they are near it: within <see cref="Radius"/>, or its reach and
	/// <see cref="Further"/> if that is nothing, to a share of their speed. With a <see cref="Tag"/> it slows
	/// only bloons that have it, or only those that don't.
	/// </summary>
	public sealed record SlowZone( float Radius, float Further, float Speed, string Tag, bool Has );

	/// <summary>
	/// In place of the kinds of tower a <see cref="Buff"/> is for: it is for none but the tower that gives it.
	/// </summary>
	public const string Itself = "itself";

	/// <summary>
	/// Something a tower can do every <see cref="Cooldown"/> seconds. It attacks with <see cref="Attacks"/> for
	/// <see cref="Lasts"/> seconds, in place of its own attacks if <see cref="Instead"/>, or once with each
	/// if it lasts no time. <see cref="Once"/> are let go as it is used, <see cref="Makes"/> are towers it
	/// stands by it, and <see cref="Hurts"/> is damage done to every bloon there is.
	/// </summary>
	public sealed record Ability( string Name, float Cooldown, Attack[] Attacks, float Lasts, bool Instead, Weapon[] Once, Tower[] Makes, int Hurts, Effect? Shown, string[] Sounds )
	{
		/// <summary>
		/// Whether it can be used as soon as the tower has it: else, as in the game, it is a third of its cooldown away.
		/// </summary>
		public bool StartsReady { get; init; }

		/// <summary>
		/// Whether it goes off by itself, when ready, as a bloon gets away: Bomb Blitz.
		/// </summary>
		public bool OnLeak { get; init; }

		/// <summary>How long until a tower that has just been given it can use it.</summary>
		public float FirstReady => StartsReady ? 0 : Cooldown / 3;

		/// <summary>
		/// What it does for towers, each for so many seconds.
		/// </summary>
		public (Buff Does, float For)[] Helps { get; init; } = [];

		/// <summary>
		/// Its picture: the GUID of a sprite.
		/// </summary>
		public string Icon { get; init; }

		/// <summary>
		/// The towers it turns into another, if it does.
		/// </summary>
		public Morph Becomes { get; init; }

		/// <summary>
		/// What it does for the nearest few towers, each for so many seconds.
		/// </summary>
		public Gift[] Gives { get; init; } = [];

		/// <summary>
		/// The cash it gives, how much of it is paid back and what share of the cash earned after goes to
		/// paying it, how much more cash for each tower near of the kinds in <see cref="CashFor"/> by how far
		/// along its paths it is, the most cash it gives, and the lives it gives.
		/// </summary>
		public float Cash { get; init; }
		public float Owed { get; init; }
		public float Repaid { get; init; }
		public float[] CashPer { get; init; } = [];
		public string[] CashFor { get; init; } = [];
		public float MostCash { get; init; }
		public float Lives { get; init; }

		/// <summary>
		/// What the tower looks like while it lasts, and for how long, if it looks like something else.
		/// </summary>
		public string Guise { get; init; }
		public float GuiseFor { get; init; }

		/// <summary>
		/// How fast it has the bloons with a tag go and for how long, if it slows them: all of them, or
		/// those within <see cref="SlowWithin"/>.
		/// </summary>
		public float SlowsTo { get; init; }
		public float SlowsFor { get; init; }
		public float SlowWithin { get; init; }
		public string SlowsTag { get; init; }

		/// <summary>
		/// Whether the other towers of its kind can use their abilities again at once.
		/// </summary>
		public bool Readies { get; init; }

		/// <summary>
		/// What is shown on the tower when its time is up, and how long that is.
		/// </summary>
		/// <summary>
		/// The damage it has the strongest blimps take, how often, for how long, and how many blimps.
		/// </summary>
		public (float Damage, float Every, float For, int Most)? Barrage { get; init; }

		/// <summary>
		/// How much faster what the tower flies goes, and for how long.
		/// </summary>
		public (float Times, float For)? Faster { get; init; }

		/// <summary>
		/// For how long bloons that get to the end of their track cost no lives.
		/// </summary>
		public float Shields { get; init; }

		/// <summary>
		/// The tower goes to where the bloons are: what is shown where it leaves and where it comes, and the
		/// furthest it goes, if there is a furthest.
		/// </summary>
		public (Effect? Leaves, Effect? Arrives, float Within)? Jumps { get; init; }

		public Effect? Ends { get; init; }
		public float EndsAfter { get; init; }

		public bool Useful => Attacks.Length > 0 || Once.Length > 0 || Makes.Length > 0 || Hurts > 0 || Helps.Length > 0 || Becomes is not null || Gives.Length > 0 || Cash > 0 || Lives > 0 || Guise is not null || SlowsFor > 0 || Readies || Barrage is not null || Faster is not null || Jumps is not null || Shields > 0 || Shown is not null || Sounds.Length > 0;
	}

	/// <summary>
	/// What an ability does for as many as <see cref="Most"/> of the nearest towers, each no further along a
	/// path than <see cref="Tier"/>, for so many seconds: the tower itself among them or not.
	/// </summary>
	public sealed record Gift( Buff Does, float For, int Most, int Tier, bool Self );

	/// <summary>
	/// Towers an ability turns into another for a time, or for good if no time: the tower itself, or as many
	/// as <see cref="Most"/> of the towers it reaches that are of the kinds in <see cref="Only"/> and no
	/// further along a path than <see cref="Tier"/>. With nothing to turn into, the tower is itself again.
	/// </summary>
	public sealed record Morph( Tower Into, float For, bool Self, int Most, int Tier, string[] Only );

	/// <summary>
	/// A tower as it is at one step of its upgrades. <see cref="Display"/> names its model, and
	/// <see cref="Aircraft"/> that of what it flies, if it flies anything. A tower that stands on something
	/// and turns apart from it has a <see cref="Body"/>, the model that turns to aim; <see cref="Parts"/>
	/// are the other models it is shown with. <see cref="Helpers"/> are the towers it keeps by it, which attack
	/// for themselves: a beast, a spirit.
	/// </summary>
	/// <summary>
	/// Brambles a tower grows along the track: what grows far from it, nearer and nearest (beyond <see cref="Middle"/>,
	/// within it, and within <see cref="Close"/>), how far apart and how big they grow, how far they are turned
	/// from the way the track goes and put off its middle, how far from the tower they grow, how near one a bloon
	/// is hurt and how many grow a second, how long one takes to grow, and what each hurts with. In the game's units.
	/// </summary>
	public sealed record Brambles( string[][] Looks, float Middle, float Close, float ApartLeast, float ApartMost, float SizeLeast, float SizeMost,
		float TurnLeast, float TurnMost, float OffLeast, float OffMost, float Within, float Reach, float PerSecond, float Grows, Dot[] Hurts );

	public sealed record Tower( string Id, string Display, string Body, string[] Parts, string Aircraft, Flight Flies, Attack[] Attacks )
	{
		/// <summary>
		/// Whether it can go under the water, as the player chooses, and attack with something else there.
		/// </summary>
		public bool Submerges => Attacks.Any( a => a.Submerged );

		/// <summary>
		/// Whether its helicopter can be set to chase bloons.
		/// </summary>
		public bool Pursues => Attacks.Any( a => a.Pursues );

		/// <summary>
		/// Whether it is a helicopter, which waits where the player sends it, over its pad until then.
		/// </summary>
		public bool Piloted => Flies is { Hovers: true, Strafe: > 0 };

		/// <summary>
		/// The brambles it grows along the track, if any.
		/// </summary>
		public Brambles Brambles { get; init; }

		/// <summary>
		/// What it draws bloons into and shreds them with, if it is a bloonscrapper.
		/// </summary>
		public Scrapper Scrapper { get; init; }

		/// <summary>
		/// Where each of <see cref="Parts"/> stands from the tower's middle, in the game's units: right, ahead and up.
		/// </summary>
		public Vector3[] PartsAt { get; init; } = [];

		/// <summary>
		/// What is shown and heard as it is put down, and as it is upgraded to this step: one of the sounds.
		/// </summary>
		public Effect? Placed { get; init; }
		public string[] PlacedSounds { get; init; } = [];
		/// <summary>It freezes the water it stands in, and towers' water so far round: how high the ice lies, what it looks like, and which shows where two meet.</summary>
		public (float Radius, float Height, string Ice, int Priority)? Freezes { get; init; }

		/// <summary>What is drawn round the tower as wide as it reaches, each with how wide it is drawn at its own size, in the game's units.</summary>
		public (string Display, float Drawn)[] Ranged { get; init; } = [];

		/// <summary>
		/// How it goes round the tower that keeps it, if it does: so many degrees a second, this far out.
		/// </summary>
		public (float Turns, float Out)? Circles { get; init; }

		/// <summary>
		/// What goes round it, hitting the bloons it meets: how many, and how far out.
		/// </summary>
		public (Projectile Thrown, int Count, float Out)? Orbited { get; init; }
		public Effect? Upgraded { get; init; }
		public string[] UpgradedSounds { get; init; } = [];

		public Tower[] Helpers { get; init; } = [];

		/// <summary>
		/// What the tower can do now and then, besides attack.
		/// </summary>
		public Ability[] Abilities { get; init; } = [];

		/// <summary>
		/// What the tower does for the towers near it, and how far it reaches itself, in the game's units.
		/// </summary>
		public Buff[] Buffs { get; init; } = [];
		public Discount[] Discounts { get; init; } = [];
		public SlowZone[] Slows { get; init; } = [];

		/// <summary>
		/// The cash it gives at the start of each round.
		/// </summary>
		public float RoundCash { get; init; }

		/// <summary>
		/// How strong it is, if it is a beast.
		/// </summary>
		public Pet Pet { get; init; }
		public float Range { get; init; }

		/// <summary>
		/// Which of the game's sets of towers it is in: primary, military and so on, as the game numbers them.
		/// </summary>
		public int Set { get; init; }

		/// <summary>
		/// Which of the game's menus it has: "Default", or one of its own, such as the mortar's with "Set Target".
		/// </summary>
		public string Theme { get; init; }

		/// <summary>
		/// How long the tower stands, in seconds, if it is one that is made to stand for a while: a sentry.
		/// </summary>
		public float Lasts { get; init; }

		/// <summary>
		/// Where the tower is among <see cref="GameModel.Built"/>, if a projectile makes it. Otherwise -1.
		/// </summary>
		public int Built { get; init; } = -1;
	}

	/// <summary>
	/// How what a tower flies moves, in the game's units: round its pad at a speed, or, if it hovers, to within
	/// a distance of what it attacks. One that keeps to its tower goes no further from it than <see cref="Reach"/>.
	/// </summary>
	public sealed record Flight( bool Hovers, float Speed, float Stand, float Reach = 0, float Strafe = 0 );

	/// <summary>
	/// A tower that can be upgraded: a monkey, or a hero, which has levels instead of paths.
	/// </summary>
	public sealed record Family( string Id, bool Hero );

	/// <summary>
	/// Bloons of one kind sent evenly over a time, in seconds from the start of the round.
	/// </summary>
	public readonly record struct Group( string Bloon, int Count, float Start, float Duration );

	public Dictionary<string, Bloon> Bloons { get; } = new( StringComparer.OrdinalIgnoreCase );
	public Dictionary<string, Tower> Towers { get; } = new( StringComparer.OrdinalIgnoreCase );
	public List<Group[]> Rounds { get; } = [];

	/// <summary>
	/// The towers projectiles make where they land.
	/// </summary>
	public List<Tower> Built { get; } = [];
	public List<Family> Families { get; } = [];

	/// <summary>
	/// The name of the upgrade that makes each tower, by the tower's name.
	/// </summary>
	public Dictionary<string, string> Upgrades { get; } = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>
	/// What each upgrade costs, by its name.
	/// </summary>
	public Dictionary<string, int> Prices { get; } = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>
	/// The picture of each upgrade, by its name: the GUID of a sprite.
	/// </summary>
	public Dictionary<string, string> Icons { get; } = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>
	/// The tower a name is a step of, or null if it isn't one: DartMonkey of DartMonkey-210, Quincy of Quincy 7.
	/// </summary>
	/// <summary>
	/// How a buff names a set of towers it is for, before the set's number.
	/// </summary>
	public const string SetOf = "set:";

	/// <summary>
	/// What follows a monkey's name in that of its paragon: DartMonkey-Paragon.
	/// </summary>
	public const string ParagonOf = "-Paragon";

	public static string FamilyOf( string name )
	{
		if ( name.EndsWith( ParagonOf ) ) return name[..^ParagonOf.Length];
		int dash = name.Length - 4;
		if ( dash > 0 && name[dash] == '-' && char.IsDigit( name[dash + 1] ) && char.IsDigit( name[dash + 2] ) && char.IsDigit( name[dash + 3] ) ) return name[..dash];
		int space = name.LastIndexOf( ' ' );
		if ( space > 0 && int.TryParse( name.AsSpan( space + 1 ), out _ ) ) return name[..space];
		return name.Contains( '-' ) || name.Contains( ' ' ) ? null : name;
	}

	/// <summary>
	/// The bloon immunities, as the model numbers them.
	/// </summary>
	public const int Lead = 1, Black = 2, White = 4, Purple = 8, Frozen = 16;

	/// <summary>
	/// Reads what it can. A part whose layout isn't the one known is left out, and what went wrong with it
	/// is added to <paramref name="problems"/>.
	/// </summary>
	public static GameModel Read( byte[] model, UnityStruct roundSet, List<string> problems )
	{
		var game = new GameModel();
		if ( roundSet is not null )
		{
			foreach ( UnityStruct round in roundSet.Array( "rounds" ) )
			{
				var groups = new List<Group>();
				foreach ( UnityStruct group in round.Array( "bloonGroups" ) )
					groups.Add( new( group.String( "bloon" ), group.Int( "count" ), group.Float( "start" ), group.Float( "duration" ) ) );
				game.Rounds.Add( [.. groups] );
			}
		}
		if ( model is null ) return game;

		var reader = new Reader( model );
		try
		{
			reader.ReadPools();
			foreach ( var bloon in reader.ReadBloons() ) game.Bloons[bloon.Id] = bloon;
			game.SkippedBloons = reader.Skipped;
			Inspect( reader, game );
		}
		catch ( Exception e ) when ( e is InvalidDataException or IndexOutOfRangeException or ArgumentException )
		{
			problems.Add( $"bloons: {e.Message}" );
		}
		try
		{
			reader.ReadTowers( game, problems );
		}
		catch ( Exception e ) when ( e is InvalidDataException or IndexOutOfRangeException or ArgumentException )
		{
			problems.Add( $"towers: {e.Message}" );
		}
		return game;
	}

	/// <summary>
	/// Objects of one class, numbered from <see cref="First"/>. Each has a name, then the fields of each class
	/// it derives from are kept together, for all the objects in turn, from <see cref="Body"/> on.
	/// </summary>
	sealed record Section( int First, int Count, string[] Names, int Body, int Type )
	{
		public int End;

		/// <summary>
		/// The class, where it is known for sure: by a name, or by its number.
		/// </summary>
		public string Known;
		public bool Holds( int id ) => id >= First && id < First + Count;

		/// <summary>
		/// The class the objects are of, which their names start with.
		/// </summary>
		public string Class
		{
			get
			{
				if ( Names is null ) return null;
				foreach ( var name in Names )
				{
					if ( string.IsNullOrEmpty( name ) ) continue;
					int end = name.IndexOf( '_' );
					var start = end < 0 ? name : name[..end];
					// Some objects are named for what they do. A class's name is one word that ends in Model.
					if ( start.EndsWith( "Model" ) && start.AsSpan().IndexOfAny( ' ', ':', '-' ) < 0 ) return start;
				}
				return null;
			}
		}
	}

	/// <summary>
	/// Where a tool that studies the game's model looks into what was read. The mount has none.
	/// </summary>
	static partial void Inspect( Reader reader, GameModel game );

	sealed partial class Reader( byte[] data )
	{
		// Arrays come first, numbered from one: for arrays of numbers and text what they hold, for arrays of
		// objects only how long each is. What those hold comes at the end of the file, once every object is made.
		readonly List<(int First, int[] Lengths)> objectArrays = [];
		readonly Dictionary<int, int[][]> arrayContents = [];
		string[][] strings;
		int firstString;
		readonly Dictionary<int, (int At, int Length)> numbers = [];
		string[][] models;
		int firstModels;

		readonly List<Section> sections = [];
		bool walked;

		int Total => I32( 0 );
		int I32( int at ) => BinaryPrimitives.ReadInt32LittleEndian( data.AsSpan( at ) );
		float F32( int at ) => BinaryPrimitives.ReadSingleLittleEndian( data.AsSpan( at ) );

		/// <summary>
		/// Text is its length, seven bits to a byte, then the bytes. Where a field can be empty a byte before
		/// it says whether it is.
		/// </summary>
		string Text( ref int at, bool canBeNull )
		{
			if ( canBeNull )
			{
				byte missing = data[at++];
				if ( missing == 1 ) return null;
				if ( missing != 0 ) throw new InvalidDataException( "Text isn't where it was expected." );
			}
			int length = 0, shift = 0;
			while ( true )
			{
				byte part = data[at++];
				length |= (part & 0x7F) << shift;
				shift += 7;
				if ( part < 0x80 ) break;
				if ( shift > 21 ) throw new InvalidDataException( "Text isn't where it was expected." );
			}
			if ( length > data.Length - at ) throw new InvalidDataException( "Text runs past the end." );
			var text = Encoding.UTF8.GetString( data, at, length );
			at += length;
			return text;
		}

		public void ReadPools()
		{
			int at = 4, id = 1;
			Lengths( ref at, ref id );
			Numbers( ref at, ref id );
			Numbers( ref at, ref id );
			Lengths( ref at, ref id );
			Lengths( ref at, ref id );

			int count = I32( at );
			at += 4;
			if ( count < 0 || count > Total ) throw new InvalidDataException( "The text arrays aren't where they were expected." );
			firstString = id;
			strings = new string[count][];
			for ( int i = 0; i < count; i++ )
			{
				int length = I32( at );
				at += 4;
				if ( length < 0 || length > 4096 ) throw new InvalidDataException( "The text arrays aren't where they were expected." );
				strings[i] = new string[length];
				for ( int j = 0; j < length; j++ ) strings[i][j] = Text( ref at, true );
			}
			id += count;

			// Arrays of a name and a flag.
			count = I32( at );
			at += 4;
			for ( int i = 0; i < count; i++ )
			{
				int length = I32( at );
				at += 4;
				for ( int j = 0; j < length; j++ )
				{
					Text( ref at, false );
					at++;
				}
			}
			id += count;

			// The behaviours of towers and projectiles, then the weapons of attacks, then filters and two more.
			for ( int i = 0; i < 5; i++ ) Lengths( ref at, ref id );

			// Arrays of points, then of objects and of numbers by turns, then six more of objects.
			Numbers( ref at, ref id, 3 );
			Lengths( ref at, ref id );
			Numbers( ref at, ref id );
			Lengths( ref at, ref id );
			Numbers( ref at, ref id );
			for ( int i = 0; i < 6; i++ ) Lengths( ref at, ref id );

			// Arrays of models, each named by its GUID.
			count = I32( at );
			at += 4;
			if ( count < 0 || count > Total ) throw new InvalidDataException( "The model arrays aren't where they were expected." );
			firstModels = id;
			models = new string[count][];
			for ( int i = 0; i < count; i++ )
			{
				int length = I32( at );
				at += 4;
				if ( length < 0 || length > 4096 ) throw new InvalidDataException( "The model arrays aren't where they were expected." );
				models[i] = new string[length];
				for ( int j = 0; j < length; j++ ) models[i][j] = Text( ref at, false );
			}
			id += count;

			// More arrays of objects, of GUIDs (what sounds to pick from) and of points, which bosses use.
			Lengths( ref at, ref id );
			Lengths( ref at, ref id );
			Guids( ref at, ref id );
			for ( int i = 0; i < 4; i++ ) Lengths( ref at, ref id );
			Numbers( ref at, ref id, 12 );
			Lengths( ref at, ref id );
			Lengths( ref at, ref id );
			Guids( ref at, ref id );
			for ( int i = 0; i < 3; i++ ) Lengths( ref at, ref id );

			// What sets of towers armour can't be hurt by, each named, one after another.
			count = I32( at );
			at += 4;
			if ( count < 0 || count > Total ) throw new InvalidDataException( "The immunities aren't where they were expected." );
			firstImmunities = id;
			immunities = new int[count][];
			for ( int i = 0; i < count; i++ )
			{
				int length = I32( at );
				at += 4;
				if ( length < 0 || length > 64 ) throw new InvalidDataException( "The immunities aren't where they were expected." );
				immunities[i] = new int[length];
				for ( int j = 0; j < length; j++ )
				{
					Text( ref at, false );
					immunities[i][j] = I32( at );
					at += 4;
				}
			}
			id += count;
		}

		int[][] immunities = [];
		int firstImmunities;

		int[] ImmunitiesOf( int id ) => id >= firstImmunities && id < firstImmunities + immunities.Length ? immunities[id - firstImmunities] : [];

		readonly List<(int First, string[][] Arrays)> guids = [];

		void Guids( ref int at, ref int id )
		{
			int count = I32( at );
			at += 4;
			if ( count < 0 || count > Total ) throw new InvalidDataException( "The GUID arrays aren't where they were expected." );
			var arrays = new string[count][];
			for ( int i = 0; i < count; i++ )
			{
				int length = I32( at );
				at += 4;
				if ( length < 0 || length > 4096 ) throw new InvalidDataException( "The GUID arrays aren't where they were expected." );
				arrays[i] = new string[length];
				for ( int j = 0; j < length; j++ ) arrays[i][j] = Text( ref at, false );
			}
			guids.Add( (id, arrays) );
			id += count;
		}

		string[] GuidsOf( int id )
		{
			foreach ( var (first, arrays) in guids )
			{
				if ( id >= first && id < first + arrays.Length ) return arrays[id - first];
			}
			return null;
		}

		string[] Models( int id ) => id >= firstModels && id < firstModels + models.Length ? models[id - firstModels] : [];

		float[] Floats( int id )
		{
			if ( !numbers.TryGetValue( id, out var array ) ) return [];
			var floats = new float[array.Length];
			for ( int i = 0; i < floats.Length; i++ ) floats[i] = F32( array.At + i * 4 );
			return floats;
		}

		void Lengths( ref int at, ref int id )
		{
			int count = I32( at );
			if ( count < 0 || count > Total ) throw new InvalidDataException( "The arrays aren't where they were expected." );
			var lengths = new int[count];
			for ( int i = 0; i < count; i++ ) lengths[i] = I32( at + 4 + i * 4 );
			objectArrays.Add( (id, lengths) );
			at += 4 + count * 4;
			id += count;
		}

		void Numbers( ref int at, ref int id, int each = 1 )
		{
			int count = I32( at );
			if ( count < 0 || count > Total ) throw new InvalidDataException( "The arrays aren't where they were expected." );
			at += 4;
			for ( int i = 0; i < count; i++ )
			{
				int length = I32( at );
				if ( length < 0 || length > data.Length / 4 ) throw new InvalidDataException( "The arrays aren't where they were expected." );
				numbers[id + i] = (at + 4, length * each);
				at += 4 + length * each * 4;
			}
			id += count;
		}

		string[] Strings( int id ) => id >= firstString && id < firstString + strings.Length ? strings[id - firstString] : null;

		bool IsObjectArray( int id ) => objectArrays.Exists( pool => id >= pool.First && id < pool.First + pool.Lengths.Length );

		/// <summary>
		/// The objects an array holds.
		/// </summary>
		int[] Objects( int id )
		{
			if ( id <= 0 ) return [];
			foreach ( var (first, lengths) in objectArrays )
			{
				if ( id < first || id >= first + lengths.Length ) continue;
				if ( !arrayContents.TryGetValue( first, out var contents ) )
				{
					// Each array's number, then what it holds, after how many arrays there are.
					Span<byte> start = stackalloc byte[8];
					BinaryPrimitives.WriteInt32LittleEndian( start, lengths.Length );
					BinaryPrimitives.WriteInt32LittleEndian( start[4..], first );
					int at = data.AsSpan().LastIndexOf( start );
					if ( at < 0 ) throw new InvalidDataException( "An array's contents are missing." );
					at += 4;
					contents = new int[lengths.Length][];
					for ( int i = 0; i < lengths.Length; i++ )
					{
						if ( I32( at ) != first + i ) throw new InvalidDataException( "An array's contents aren't where they were expected." );
						contents[i] = new int[lengths[i]];
						for ( int j = 0; j < lengths[i]; j++ ) contents[i][j] = I32( at + 4 + j * 4 );
						at += 4 + lengths[i] * 4;
					}
					arrayContents[first] = contents;
				}
				return contents[id - first];
			}
			throw new InvalidDataException( "An array is missing." );
		}

		/// <summary>
		/// Reads the start of a section: the number of its first object, how many there are, and for each its
		/// class, a flag, an array and its name. Some sections hold objects that have no names, and no such start.
		/// </summary>
		Section ReadSection( int at )
		{
			if ( at < 0 || at + 8 > data.Length ) return null;
			int first = I32( at ), count = I32( at + 4 );
			if ( first <= 0 || count <= 0 || (long)first + count > Total ) return null;

			var names = new string[count];
			int next = at + 8;
			for ( int i = 0; i < count; i++ )
			{
				if ( next + 10 > data.Length || (uint)I32( next ) > 100000 || data[next + 4] > 1 || data[next + 9] > 1 ) return new( first, count, null, at + 8, -1 );
				next += 9;
				try
				{
					names[i] = Text( ref next, true );
				}
				catch ( InvalidDataException )
				{
					return new( first, count, null, at + 8, -1 );
				}
				if ( names[i] is { Length: > 256 } ) return new( first, count, null, at + 8, -1 );
			}
			return new( first, count, names, next, I32( at + 8 ) );
		}

		/// <summary>
		/// Finds where the section after one starts: at the number of the object that follows its last.
		/// A section without names is only taken for one if another follows it in turn.
		/// </summary>
		int FindNext( int from, int id, bool sure )
		{
			Span<byte> number = stackalloc byte[4];
			BinaryPrimitives.WriteInt32LittleEndian( number, id );
			while ( true )
			{
				int found = data.AsSpan( from ).IndexOf( number );
				if ( found < 0 ) return -1;
				from += found;
				if ( ReadSection( from ) is { } section )
				{
					if ( section.Names is not null || !sure ) return from;
					if ( section.First + section.Count == Total || FindNext( section.Body, section.First + section.Count, false ) >= 0 )
					{
						return NamedSoonAfter( from + 1, number ) is { } named ? named : from;
					}
				}
				from++;
			}
		}

		// The fields of the section before can look like the start of one without names. This far past
		// such a start, one whose objects have names is looked for, and is the real one if it is there.
		const int Mistakable = 1 << 20;

		int? NamedSoonAfter( int from, ReadOnlySpan<byte> number )
		{
			int end = Math.Min( data.Length, from + Mistakable );
			while ( from < end )
			{
				int found = data.AsSpan( from, end - from ).IndexOf( number );
				if ( found < 0 ) return null;
				from += found;
				if ( ReadSection( from ) is { Names: not null } ) return from;
				from++;
			}
			return null;
		}

		/// <summary>
		/// Walks the sections on until one answers. The walk starts at the towers, which come before every
		/// class read here.
		/// </summary>
		Section Find( Func<Section, bool> wanted )
		{
			// The last section found has no end until the one after it is found.
			for ( int i = 0; i < sections.Count - (walked ? 0 : 1); i++ )
			{
				if ( wanted( sections[i] ) ) return sections[i];
			}
			while ( !walked )
			{
				Section next;
				if ( sections.Count == 0 )
				{
					next = FirstTowers();
				}
				else
				{
					var last = sections[^1];
					int at = last.First + last.Count >= Total ? -1 : FindNext( last.Body, last.First + last.Count, true );
					last.End = at < 0 ? data.Length : at;
					next = at < 0 ? null : ReadSection( at );
				}
				if ( next is null )
				{
					walked = true;
					return sections.Count > 0 && wanted( sections[^1] ) ? sections[^1] : null;
				}
				sections.Add( next );
				// A section's end is known once the next is found.
				if ( sections.Count > 1 && wanted( sections[^2] ) ) return sections[^2];
			}
			return null;
		}

		Section FirstTowers()
		{
			byte[] name = [0, 10, .. "DartMonkey"u8];
			int from = 0;
			while ( true )
			{
				int found = data.AsSpan( from ).IndexOf( name );
				if ( found < 0 ) throw new InvalidDataException( "The towers are missing." );
				from += found;
				// A section's start and the first object's class, flag and array come before its name.
				if ( ReadSection( from - 17 ) is { Names: not null } section && section.Names[0] == "DartMonkey" ) return section;
				from++;
			}
		}

		// Classes none of whose objects are named, told by how far their number is from that of a class
		// whose objects are: the game numbers its classes in the order of their names.
		static readonly (string Class, string Near, int Apart)[] Unnamed =
		[
			// What bosses do: told apart from the bloons' other behaviours, which are named.
			("AnimDamageStateModel", "AgeingDestroyModel", 17),
			("SpawnDeathAnimModel", "UnstableConcoctionSplashModel", -7),
			("HealthPercentTriggerModel", "IncreaseDamageFromAllTypesModel", -3),
			("TimeTriggerModel", "UnstableConcoctionSplashModel", -3),
			("SellTriggerModel", "PsiBloonBehaviorModel", 12),
			("SpawnBloonsActionModel", "UnstableConcoctionSplashModel", -9),
			("PlayAnimTriggerActionModel", "PsiBloonBehaviorModel", -3),
			("SetInvulnerableActionModel", "PsiBloonBehaviorModel", 14),
			("StunTowersInRadiusActionModel", "UnstableConcoctionSplashModel", -5),
			("SetSpeedPercentActionModel", "UnstableConcoctionSplashModel", -12),
			("CreateEffectActionModel", "DamageOverTimeModel", -11),
			("DestroyProjectilesInRadiusActionModel", "DamageStateModel", 5),
			("ReflectProjectilesInRadiusActionModel", "AgeingDestroyModel", 13),
			("BuffBloonsInRadiusActionModel", "DamageOverTimeModel", -18),
			("CreateSoundOnActionModel", "DamageOverTimeModel", -7),
			("WaitForSecondsActionModel", "UnstableConcoctionSplashModel", 1),
			("DamageReductionModel", "DamageOverTimeModel", 1),
			("GenerateArmourActionModel", "AgeingDestroyModel", 11),
			("ApplyTowerSetImmunityModel", "AgeingDestroyModel", 8),
			("SpawnBloonsUntilArmourBreaksActionModel", "AgeingDestroyModel", 14),
			("CreateSoundOnDamageArmourModel", "DamageOverTimeModel", -5),
			("CreateSoundOnBreakArmourModel", "DamageOverTimeModel", -6),
			("RedirectBloonSpawnActionModel", "PsiBloonBehaviorModel", 4),
			("DashForwardsActionModel", "AgeingDestroyModel", 10),
			("GenerateShieldActionModel", "AgeingDestroyModel", 12),
			("PhayzeBehaviorModel", "PsiBloonBehaviorModel", -6),
			("PhayzeTimerActionModel", "PsiBloonBehaviorModel", -4),
			("ThrowBloonsActionModel", "UnstableConcoctionSplashModel", -4),
			("LychBossSuperScriptModel", "MoabBarrageBloonBehaviorModel", -5),
			("AbsorbTowerBuffsActionModel", "AgeingDestroyModel", 7),
			("RemoveAllMutatorsActionModel", "PsiBloonBehaviorModel", 7),
			("HealSelfActionModel", "IncreaseDamageFromAllTypesModel", -4),
			("LychTombstoneSpawnActionModel", "MoabBarrageBloonBehaviorModel", -3),
			("WorthReductionModel", "UnstableConcoctionSplashModel", 3),
			("SpawnTombstoneBloonsActionModel", "UnstableConcoctionSplashModel", -6),
			("RangeReductionZoneModel", "PsiBloonBehaviorModel", 2),
			("AbilityCooldownZoneModel", "AgeingDestroyModel", 6),
			("FireballActionModel", "GrowBlockModel", -9),
			("CreatePropsOnBloonActionModel", "DamageOverTimeModel", -8),
			("AddHeatActionModel", "AgeingDestroyModel", 16),
			("RemoveAllDotActionModel", "PsiBloonBehaviorModel", 6),
			("DiamondbackBehaviorModel", "DamageStateModel", 7),
			// The Diamondback's: how it comes in, and what is left of it once gone.
			("BloonDeathEffectModel", "AgeingDestroyModel", 22),
			("BloonSpawnEffectModel", "AgeingDestroyModel", 23),
			("OverheatTriggerModel", "MoabBarrageBloonBehaviorModel", 7),
			("BadImmunityModel", "AgeingDestroyModel", 18),
			("MinibossImmunityModel", "MoabBarrageBloonBehaviorModel", -1),
			("AttackFilterModel", "AttackModel", 3),
			("DarkshiftModel", "CreateSoundOnAbilityModel", 3),
			("AbilityCancelLeakModel", "AbilityModel", 1),
			("SniperAmmoSwapBehaviorModel", "SwitchDisplayModel", -3),
			("FinalStrikeModel", "FrozenBurialModel", -2),
			("OverchargeModel", "MutateRemoveAllAttacksOnAbilityActivateModel", 1),
			("RedeployModel", "PrimordialWrathModel", 1),
			("MoabBarrageModel", "MorphTowerModel", -2),
			("SwordChargeModel", "SwitchDisplayModel", 1),
			("LeapingSwordModel", "LeakDamageMultiplierModel", 1),
			("PlaceProjectileAtModel", "PhoenixRebirthModel", 1),
			("SyphonFundingModel", "SyphonManaFromGraveyardsModel", -1),
			("FlightBoostAbilityModel", "FrozenBurialModel", -1),
			("MarkedToPopModel", "MorphTowerModel", -3),
			("WarcryModel", "UCAVModel", 2),
			("OrbitingTowerModel", "ParagonAssetSwapModel", -3),
			("OrbitModel", "ParagonAssetSwapModel", -2),
			("ScaleProjectileModel", "ScaleDamageWithTimeModel", 1),
			("CreateEffectWhileAttackingModel", "FigureEightPatternModel", -6),
			("CreateEffectOnParentOnAttackModel", "FigureEightPatternModel", -7),
			("RandomRangeTravelStraitModel", "ProjectileFilterModel", 8),
			("MorphBloonModel", "ProjectileFilterModel", -9),
			("TargetSelectedPointModel", "BeastHandlerPetModel", -29),
			("DamageModifierForBloonTypeModel", "DamageModel", 3),
			("LimitProjectileModel", "MagusPerfectusGraveyardModel", -2),
			("EatBloonModel", "FreezeModel", -13),
			("CloseTargetTrackModel", "FigureEightPatternModel", -8),
			("CheckAirUnitOverTrackModel", "CreateSoundOnProjectileCreatedModel", -7),
			("FilterTargetAngleModel", "FilterGlueLevelModel", 15),
			("SubmergeModel", "SpiritTowerMovementModel", 7),
			("DamageModifierForCashAmountModel", "DamageModel", 4),
			("CarryProjectileModel", "DamageOverTimeModel", -16),
			("FilterMutatedTargetModel", "FilterGlueLevelModel", 7),
			("FilterFrozenBloonsModel", "FilterGlueLevelModel", -1),
			("FilterIfAttackHasTargetModel", "FilterGlueLevelModel", 1),
			("AttackMinimumRangeModel", "AttackModel", 4),
			("PursuitSettingModel", "FigureEightPatternModel", 13),
			("DesperadoMarkModel", "DamageStateModel", 3),
			("DamageModifierWrathModel", "DamageModel", 13),
			("ProjectileCreateEffectOnEmitModel", "ProjectileFilterModel", -2),
			("ChangeDamageTypeModel", "CreateEffectOnAbilityEndModel", -4),
			("BloodSacrificeModel", "ArcaneMetamorphosisModel", 4),
			("ArtilleryCommandModel", "ArcaneMetamorphosisModel", 1),
			("ProjectileBlockerCollisionReboundModel", "ProjectileFilterModel", -3),
			("ImfLoanModel", "ImmunityModel", -1),
			("CashPerTowerInRangeModel", "CreateEffectOnAbilityEndModel", -5),
			("BonusLivesOnAbilityModel", "ArcaneMetamorphosisModel", 6),
			("OverclockModel", "MutateRemoveAllAttacksOnAbilityActivateModel", 2),
			("CallToArmsModel", "ArcaneMetamorphosisModel", 8),
			("TakeAimModel", "SyphonManaFromGraveyardsModel", 1),
			("LongArmOfLightModel", "LeakDamageMultiplierModel", 2),
			("BiohackModel", "ArcaneMetamorphosisModel", 2),
			("DamageUpModel", "CreateSoundOnAbilityModel", 2),
			("MonkeyFanClubModel", "MorphTowerModel", -1),
			("ActivateRangeSupportZoneModel", "ActivateSlowZoneOnAbilityModel", -3),
			("ActivateDamageModifierSupportZoneModel", "ActivateLightningRodZapModel", -2),
			("FilterInvisibleModel", "FilterGlueLevelModel", 2),
			("FilterWithTagModel", "FilterGlueLevelModel", 17),
			("FilterInvisibleSubIntelModel", "FilterGlueLevelModel", 3),
			("EmissionWithOffsetsModel", "EmissionOverTimeModel", 1),
			("RandomArcEmissionModel", "SingleEmissionModel", -8),
			("RandomEmissionModel", "SingleEmissionModel", -7),
			("InstantDamageEmissionModel", "EmissionOverTimeModel", 4),
			("ParallelEmissionModel", "SingleEmissionModel", -11),
			("InstantModel", "KeepInBoundsModel", -2),
			("TrackTargetModel", "TravelCurvyModel", -6),
			("FollowPathModel", "FreezeModel", -1),
			("RotateModel", "ScaleDamageWithTimeModel", -2),
			("FireWhenAlternateWeaponIsReadyModel", "EjectEffectModel", 7),
			("AlternatingEjectEffectModel", "AlternateProjectileModel", 1),
			("CycleAnimationModel", "CreateSoundOnProjectileCreatedModel", 5),
			("KnockbackModel", "KeepInBoundsModel", 2),
			("MapBorderReboundModel", "KeepInBoundsModel", 11),
			("ZeroRotationModel", "ThrowMarkerOffsetModel", 8),
			("TranceBloonModel", "TravelCurvyModel", -2),
			("HoverMovementModel", "EziliSupportModel", 22),
			("BloonscrapperModel", "BeastHandlerPetModel", 4),
			("AddToScrapperModel", "AgeModel", -2),
			("FilterConeAngleModel", "FilterGlueLevelModel", -2),
			("SpiritOfTheForestModel", "SpiritTowerMovementModel", -2),
			("TranceTotemSpawnerModel", "FilterGlueLevelModel", -18),
			("DamageOverTimeZoneModel", "DruidVengeanceEffectModel", -11),
			("DamageOverTimeCustomModel", "DamageOverTimeModel", -2),
			("TargetTrackModel", "BeastHandlerPetModel", -19),
			("FireFromAirUnitModel", "EjectEffectModel", 6),
			("FadeProjectileModel", "FreezeModel", -5),
			("ClearHitBloonsModel", "ChilledModel", 2),
			("RefreshPierceModel", "ScaleDamageWithTimeModel", -10),
			("AnimateAirUnitOnFireModel", "AlternateProjectileModel", 3),
			("AlternateAnimationModel", "AlternateProjectileModel", -1),
			("LinkProjectileRadiusToTowerRangeModel", "ParagonAssetSwapModel", -27),
			("CreateTextEffectModel", "DamageModel", -6),
			("FreezeNearbyWaterModel", "EziliSupportModel", 7),
			("HeightOffsetProjectileModel", "FreezeModel", 7),
			("FireAlternateWeaponModel", "EjectEffectModel", 5),
			("RotateToTargetModel", "FigureEightPatternModel", 25),
			("RandomPositionModel", "FigureEightPatternModel", 15),
			("RotateToPointerModel", "FigureEightPatternModel", 22),
			("LinkDisplayScaleToTowerRangeModel", "ParagonAssetSwapModel", -28),
			("EmitOnPopModel", "GrowBlockModel", -10),
			("EmitOnDamageModel", "FreezeModel", -12),
			("GiveCashOnPopModel", "GrowBlockModel", -4),
			("FallToGroundModel", "FreezeModel", -4),
			("RetargetOnContactModel", "ScaleDamageWithTimeModel", -3),
			("CreateProjectileOnIntervalModel", "CreateProjectileOnExhaustFractionModel", 3),
			("MultiEmissionModel", "EmissionOverTimeModel", 7),
			("BurstWeaponBehaviorModel", "AlternateProjectileModel", 11),
			("RandomTargetSpreadModel", "SingleEmissionModel", -5),
			("WindModel", "ProjectileModel", -7),
			("PushBackModel", "ProjectileFilterModel", 6),
			("AdoraEmissionModel", "EmissionOverTimeModel", -5),
			("AdoraTrackTargetModel", "AgeModel", -1),
			("SilasTrackTargetModel", "ScaleDamageWithTimeModel", 7),
			("TravelAlongPathModel", "TravelCurvyModel", -1),
			("LightningModel", "KeepInBoundsModel", 5),
			("CreateLightningEffectModel", "CreateProjectileOnExhaustFractionModel", -3),
			("SetSpriteFromPierceModel", "ScaleDamageWithTimeModel", 4),
			("PsiEffectModel", "ScaleDamageWithTimeModel", -17),
			("SilasApplyRimeModel", "ScaleDamageWithTimeModel", 6),
			("PathMovementModel", "AttackAirUnitModel", 309),
			("HeliMovementModel", "AttackAirUnitModel", 256),
			("TowerCreateTowerModel", "SpiritTowerMovementModel", 30),
			("BeastHandlerLeashModel", "BeastHandlerPetModel", -2),
			("PathMovementFromScreenCenterModel", "SpiritTowerMovementModel", -53),
			("TowerExpireModel", "SpiritTowerMovementModel", 31),
			("CreateTowerModel", "DamageModel", -5),
			("CreateTypedTowerModel", "DamageModel", -3),
			("CreateDistanceProjectileOnExhaustFractionModel", "CreateProjectileOnExhaustFractionModel", -12),
			("DroneSupportModel", "DruidVengeanceEffectModel", -2),
			("SubTowerFilterModel", "ThrowMarkerOffsetModel", -5),
			("CreateProjectileOnAbilityActivateModel", "CreateEffectOnAbilityModel", 1),
			("AbilityCreateTowerModel", "AbilityDamageAllModel", -1),
			("FilterInBaseTowerIdModel", "ProjectileModel", 10),
			("FilterInSetModel", "ProjectileModel", 14),
			("CashModel", "ChilledModel", -1),
			("PickupModel", "ProjectileFilterModel", -7),
			("EmissionsPerRoundFilterModel", "CreateSoundOnProjectileCreatedModel", 12),
			("ActivateRateSupportZoneModel", "ActivateSlowZoneOnAbilityModel", -2),
			("ActivateTowerDamageSupportZoneModel", "ArcaneMetamorphosisModel", -3),
			("ActivatePierceSupportZoneModel", "ActivateLightningRodZapModel", 3),
			("ActivateVisibilitySupportZoneModel", "ArcaneMetamorphosisModel", -2),
			("IncreaseRangeModel", "ImmunityModel", 1),
			("TurboModel", "UCAVModel", -1),
			("PerRoundCashBonusTowerModel", "PetRabbitMergeModel", -1),
			("SlowBloonsZoneModel", "SniperAmmoSwapTowerBehaviorModel", -1),
			("LineProjectileEmissionModel", "EziliSupportModel", -21),
			("LineEffectModel", "MagusPerfectusGraveyardModel", -1),
			("SpinModel", "ThrowMarkerOffsetModel", -7),
			("AddBerserkerBrewToProjectileModel", "AddBehaviorToSingleBloonModel", 2),
			("AddAcidicMixtureToProjectileModel", "AcidPoolModel", 1)
		];

		Dictionary<string, Section> byClass;
		readonly HashSet<string> complaints = [];

		// The upgrade the game lists first.
		const string FirstUpgrade = "Sharp Shots";

		void WalkAll()
		{
			if ( byClass is not null ) return;
			Find( s => false );
			var classes = new Dictionary<string, Section>();
			var byType = new Dictionary<int, Section>();
			foreach ( var section in sections )
			{
				if ( section.Names is null ) continue;
				byType.TryAdd( section.Type, section );
				if ( section.Class is { } name ) classes.TryAdd( name, section );
			}
			foreach ( var (name, near, apart) in Unnamed )
			{
				if ( classes.ContainsKey( name ) || !classes.TryGetValue( near, out var known ) ) continue;
				if ( byType.TryGetValue( known.Type + apart, out var section ) && section.Class is null ) classes[name] = section;
			}
			foreach ( var (name, section) in classes ) section.Known = name;
			byClass = classes;
		}


		string Word( int value )
		{
			if ( value <= 0 || value > 3000000 ) return null;
			string strs = value >= firstString && value < firstString + strings.Length ? "s[" + string.Join( ",", strings[value - firstString].Take( 6 ) ) + "]" : null;
			if ( strs is not null ) return strs;
			if ( numbers.ContainsKey( value ) ) return "f[" + string.Join( ",", Floats( value ).Take( 8 ).Select( f => f.ToString( "0.###" ) ) ) + "]";
			int[] objects;
			try { objects = Objects( value ); } catch { objects = []; }
			if ( objects.Length > 0 ) return "a[" + string.Join( ",", objects.Take( 12 ).Select( o => Holding( o ) is { } h ? $"{o}:{h.Known ?? h.Class ?? "t" + h.Type}" : $"{o}:-" ) ) + "]";
			Section held;
			try { held = Holding( value ); } catch { held = null; }
			if ( held is not null ) return $"o:{held.Known ?? held.Class ?? "t" + held.Type}";
			return null;
		}






		Section Class( string name )
		{
			WalkAll();
			return byClass.GetValueOrDefault( name ) ?? throw new InvalidDataException( $"No {name} was found." );
		}

		/// <summary>
		/// The section an object is in. They follow one another by number.
		/// </summary>
		Section Holding( int id )
		{
			WalkAll();
			int low = 0, high = sections.Count - 1;
			while ( low <= high )
			{
				int middle = (low + high) / 2;
				var section = sections[middle];
				if ( id < section.First ) high = middle - 1;
				else if ( id >= section.First + section.Count ) low = middle + 1;
				else return section;
			}
			return null;
		}

		/// <summary>
		/// Where an object's own fields are, in a section whose objects each take the same room. The fields of
		/// each class it derives from come first, for every object: <paramref name="inherited"/> bytes each.
		/// </summary>
		/// <summary>
		/// Reads every object of a section by the kinds of its fields: the fields of each class it derives from,
		/// in turn, are kept together for all its objects, and a class's own come last. A layout names each
		/// class's fields, the classes split by '|': s text, z text that can be missing, b a yes or no, y a small
		/// number, i a whole number, f a number, o another object or a list of them. It must end where the section does.
		/// </summary>
		object[][] Decode( Section section, string layout )
		{
			var rows = new List<object>[section.Count];
			for ( int i = 0; i < rows.Length; i++ ) rows[i] = [];
			int at = section.Body;
			foreach ( var level in layout.Split( '|' ) )
			{
				for ( int i = 0; i < rows.Length; i++ )
				{
					foreach ( char kind in level )
					{
						switch ( kind )
						{
							case 's': rows[i].Add( Text( ref at, false ) ); break;
							case 'z': rows[i].Add( Text( ref at, true ) ); break;
							case 'b': rows[i].Add( data[at++] != 0 ); break;
							case 'y': rows[i].Add( (int)data[at++] ); break;
							case 'i': rows[i].Add( I32( at ) ); at += 4; break;
							case 'f': rows[i].Add( F32( at ) ); at += 4; break;
							case 'o': rows[i].Add( I32( at ) ); at += 4; break;
							default: throw new ArgumentException( $"No field is of kind {kind}." );
						}
						if ( at > section.End ) throw new InvalidDataException( $"{section.Known ?? section.Class} runs past its end at object {i}." );
					}
				}
			}
			if ( at != section.End ) throw new InvalidDataException( $"{section.Known ?? section.Class} ends {section.End - at} bytes after its fields." );
			return [.. rows.Select( r => r.ToArray() )];
		}

		int Fields( Section section, int id, int inherited, int own )
		{
			if ( section.End - section.Body != (long)(inherited + own) * section.Count ) throw new InvalidDataException( $"{section.Known ?? section.Class} isn't laid out as expected." );
			return section.Body + inherited * section.Count + own * (id - section.First);
		}

		delegate T ReadOne<T>( ref int at );
		readonly Dictionary<int, object> uneven = [];

		/// <summary>
		/// What was read of an object in a section whose objects don't all take the same room, because they
		/// hold text. They are read one after another, once.
		/// </summary>
		T Uneven<T>( Section section, int id, int inherited, ReadOne<T> read )
		{
			if ( !uneven.TryGetValue( section.First, out var known ) )
			{
				var all = new Dictionary<int, T>();
				int at = section.Body + inherited * section.Count;
				for ( int i = 0; i < section.Count; i++ ) all[section.First + i] = read( ref at );
				if ( at != section.End ) throw new InvalidDataException( $"{section.Known ?? section.Class} isn't laid out as expected." );
				uneven[section.First] = known = all;
			}
			return ((Dictionary<int, T>)known)[id];
		}

		// What follows an effect's prefab: its scale and lifespan, then where and how it is placed.
		const int EffectSize = 18;

		Effect? EffectOf( int id )
		{
			if ( id <= 0 || Holding( id ) is not { Known: "EffectModel" } section ) return null;
			var effect = Uneven( section, id, 0, ( ref int at ) =>
			{
				string asset = Text( ref at, false );
				var read = new Effect( asset, F32( at + 4 ), F32( at ) );
				at += EffectSize;
				return read;
			} );
			return effect.Asset.Length > 0 ? effect : null;
		}

		/// <summary>
		/// The sounds a behaviour names, of which one is played: some of its places for them are empty.
		/// </summary>
		string[] SoundsAt( int at, int count )
		{
			var takes = new List<string>();
			for ( int i = 0; i < count; i++ )
			{
				int id = I32( at + i * 4 );
				if ( id <= 0 || Holding( id ) is not { Known: "SoundModel" } section ) continue;
				if ( Uneven( section, id, 0, ( ref int next ) => Text( ref next, false ) ) is { Length: > 0 } sound ) takes.Add( sound );
			}
			return [.. takes];
		}

		/// <summary>
		/// Reads every tower that can be upgraded, as it is at each step, and the name of each upgrade.
		/// </summary>
		public void ReadTowers( GameModel game, List<string> problems )
		{
			towers = Find( s => true );
			fields = new (string Display, int Behaviours)[towers.Count];
			int at = towers.Body;
			for ( int i = 0; i < towers.Count; i++ )
			{
				// The first fields of every tower: the tower it is an upgrade of, its model, its behaviours and a size.
				Text( ref at, true );
				string display = Text( ref at, false );
				fields[i] = (display, I32( at ));
				at += 8;
			}

			// Then the rest of each: its cost and range, among numbers and the names of its pictures.
			ranges = new float[towers.Count];
			sets = new int[towers.Count];
			themes = new string[towers.Count];
			try
			{
				for ( int i = 0; i < towers.Count; i++ )
				{
					ranges[i] = F32( at + 4 );
					sets[i] = I32( at + 18 );
					at += 22;
					Text( ref at, true );
					for ( int j = 0; j < 4; j++ ) Text( ref at, false );
					at += 14;
					for ( int j = 0; j < 2; j++ ) Text( ref at, false );
					at += 24;
					Text( ref at, true );
					at += 5;
					// The game's menu for it: "Default", or one of its own, such as the mortar's with "Set Target".
					themes[i] = Text( ref at, true );
					Text( ref at, false );
					at += 9;
					Text( ref at, true );
					at += 20;
				}
			}
			catch ( Exception e ) when ( e is InvalidDataException or IndexOutOfRangeException or ArgumentException )
			{
				problems.Add( "towers' ranges aren't laid out as expected" );
			}

			var index = new Dictionary<string, int>();
			for ( int i = 0; i < towers.Count; i++ )
			{
				if ( towers.Names[i] is { Length: > 0 } name ) index.TryAdd( name, i );
			}
			foreach ( var name in towers.Names )
			{
				if ( name is null ) continue;
				// A tower with upgrades is named again with the step it is at down each of three paths.
				// A hero is named again with its level.
				bool hero = name.EndsWith( " 2" );
				if ( !hero && !name.EndsWith( "-100" ) ) continue;
				string id = name[..^(hero ? 2 : 4)];
				if ( index.ContainsKey( id ) && !game.Families.Exists( f => f.Id == id ) ) game.Families.Add( new( id, hero ) );
			}

			foreach ( var (name, i) in index )
			{
				if ( FamilyOf( name ) is not { } family || !game.Families.Exists( f => f.Id == family ) ) continue;
				try
				{
					game.Towers[name] = Read( name, i, true );
				}
				catch ( Exception e ) when ( e is InvalidDataException or IndexOutOfRangeException or ArgumentException )
				{
					complaints.Add( $"{family}: {e.Message}" );
				}
			}

			try
			{
				var paths = Class( "UpgradePathModel" );
				at = paths.Body;
				for ( int i = 0; i < paths.Count; i++ )
				{
					string tower = Text( ref at, true ), upgrade = Text( ref at, true );
					if ( tower is not null && upgrade is not null ) game.Upgrades.TryAdd( tower, upgrade );
				}
				if ( at != paths.End ) throw new InvalidDataException( "UpgradePathModel isn't laid out as expected." );
			}
			catch ( Exception e ) when ( e is InvalidDataException or IndexOutOfRangeException or ArgumentException )
			{
				game.Upgrades.Clear();
				complaints.Add( $"upgrade names: {e.Message}" );
			}
			try
			{
				// The upgrades are named, and each has what it costs, what it takes to unlock, its picture,
				// its path and how far along that it is, a number and two texts.
				WalkAll();
				if ( sections.FirstOrDefault( s => s.Names is { Length: > 0 } names && names[0] == FirstUpgrade ) is { } upgrades )
				{
					at = upgrades.Body;
					for ( int i = 0; i < upgrades.Count; i++ )
					{
						int cost = I32( at );
						at += 8;
						string icon = Text( ref at, false );
						at += 12;
						Text( ref at, true );
						Text( ref at, true );
						if ( upgrades.Names[i] is not { } upgrade ) continue;
						game.Prices.TryAdd( upgrade, cost );
						if ( icon is { Length: > 0 } ) game.Icons.TryAdd( upgrade, icon );
					}
					if ( at != upgrades.End ) throw new InvalidDataException( "The upgrades aren't laid out as expected." );
				}
			}
			catch ( Exception e ) when ( e is InvalidDataException or IndexOutOfRangeException or ArgumentException )
			{
				game.Prices.Clear();
				game.Icons.Clear();
				complaints.Add( $"upgrade prices: {e.Message}" );
			}
			game.Built.AddRange( builds );
			problems.AddRange( complaints );
		}

		// What a projectile makes a tower with, after the pass it collides in: the tower, how high, and five flags.
		const int BuildSize = 13;

		/// <summary>
		/// The tower a projectile makes where it ends. A tower made this way makes no more of its own.
		/// </summary>
		Tower Builds( int tower )
		{
			if ( towers is null || !towers.Holds( tower ) ) return null;
			if ( built.TryGetValue( tower, out var known ) ) return known;
			built[tower] = null;
			var made = Read( towers.Names[tower - towers.First] ?? "Tower", tower - towers.First, false, builds.Count );
			builds.Add( made );
			return built[tower] = made;
		}

		Dictionary<int, string> aircraft;
		readonly Dictionary<int, int> flown = [];
		Dictionary<int, float> paths;

		// A plane's path: sixteen bytes of numbers, a flag, eight more numbers, then the name of a path it is given.
		const int PathSize = 49;

		// A helicopter's movement, and where in it is how near it comes to what it attacks.
		const int HeliSize = 76, HeliStrafe = 8;

		// A tower that is to stand this long, in seconds, stands for good.
		const float Forever = 100000;

		Section towers;
		(string Display, int Behaviours)[] fields;
		float[] ranges;
		int[] sets;
		string[] themes;
		readonly Dictionary<int, Tower> built = [];
		readonly List<Tower> builds = [];

		/// <summary>
		/// A tower as its behaviours make it, and with the towers it keeps by it, if it is one that is placed.
		/// </summary>
		Tower Read( string name, int i, bool placed, int number = -1 )
		{
			var attacks = new List<Attack>();
			var parts = new List<string>();
			var offsets = new List<Vector3>();
			var helpers = new List<Tower>();
			var abilities = new List<Ability>();
			var buffs = new List<Buff>();
			var discounts = new List<Discount>();
			var slows = new List<SlowZone>();
			Brambles brambles = null;
			Scrapper scrapper = null;
			float roundCash = 0;
			string aircraft = null, body = null;
			Flight flies = null, swoops = null;
			float lasts = 0;
			Effect? putDown = null, upgraded = null;
			(float, float)? circles = null;
			(Projectile, int, float)? orbited = null;
			string[] placedSounds = [], upgradedSounds = [];
			(float, float, string, int)? freezes = null;
			var ranged = new List<(string, float)>();
			// What a submarine attacks with while it is down: names, a flag and a number, then the attack, how much
			// faster abilities come round, here and everywhere, how deep, how fast it goes down, more experience, a
			// picture, sounds going down and coming up, and more.
			int submerged = -1;
			foreach ( int behaviour in Objects( fields[i].Behaviours ) )
				if ( Holding( behaviour ) is { Known: "SubmergeModel" } submerge ) submerged = (int)Row( submerge, behaviour, "zzib|offfffsooiofiioo" )[4];
			foreach ( int behaviour in Objects( fields[i].Behaviours ) )
			{
				if ( ReadAttack( behaviour ) is { } attack ) attacks.Add( attack );
				else if ( Swoops( behaviour ) is { } swoop )
				{
					swoops = swoop.Flies;
					attacks.Add( swoop.Strikes );
				}
				var held = Holding( behaviour );
				if ( held?.Known == "AirUnitModel" )
				{
					aircraft = Aircraft( held, behaviour ) is { Length: > 0 } craft ? craft : null;
					flies = Flies( flown.GetValueOrDefault( behaviour ) );
				}
				if ( held?.Known == "SpiritTowerMovementModel" ) flies = Roams( held, behaviour );
				if ( held?.Known == "SpiritOfTheForestModel" ) brambles = Brambled( held, behaviour );
				// How many it holds, how fast it draws them in, hits a shred, more to blimps and the most, whether it
				// makes scrap, cashes it at the round's end and for how much, the text it shows, how far a blimp is
				// drawn, deposits, overfill, what blows out, what shows while full, the shred's hit, whether it
				// charges, how many blimps, whether they block others, the longest shred, how often, and the rest.
				if ( held?.Known == "BloonscrapperModel" )
				{
					var row = Row( held, behaviour, "ififfbbfsffffooobibfffff" );
					if ( ReadProjectile( (int)row[15], 0 ) is { } shred )
						scrapper = new( (int)row[0], (float)row[1], Math.Max( (int)row[2], 1 ), (float)row[20], shred, (float)row[19] );
				}
				// How far round it water freezes, how high its ice lies, what the ice looks like, and which ice shows where two meet.
				if ( held?.Known == "FreezeNearbyWaterModel" && Row( held, behaviour, "ffsi" ) is var ice && ice[2] is string { Length: > 0 } iced )
					freezes = ((float)ice[0], (float)ice[1], iced, (int)ice[3]);
				// What is drawn round the tower as wide as it reaches, and how wide it is drawn at its own size.
				if ( held?.Known == "LinkDisplayScaleToTowerRangeModel" && Row( held, behaviour, "sffz" ) is var drawn && drawn[0] is string { Length: > 0 } ring && (float)drawn[2] > 0 && !ranged.Any( r => r.Item1 == ring ) )
					ranged.Add( (ring, (float)drawn[2]) );
				// A projectile as wide as the tower reaches, past its range by so much, drawn at its size for so wide.
				if ( held?.Known == "LinkProjectileRadiusToTowerRangeModel" && Row( held, behaviour, "offf" ) is var link && ReadProjectile( (int)link[0], 0 ) is { } linked )
					linked.Linked = ((float)link[2], (float)link[3]);
				// An effect and a flag.
				// Degrees a frame, how far out, a flag, an offset and a flag.
				if ( held?.Known == "OrbitingTowerModel" )
				{
					int round = Fields( held, behaviour, 0, 18 );
					circles = (F32( round ) * 60f, F32( round + 4 ));
				}
				// What goes round, how many and how far out.
				if ( held?.Known == "OrbitModel" )
				{
					int round = Fields( held, behaviour, 0, 12 );
					if ( ReadProjectile( I32( round ), 0 ) is { } circling ) orbited = (circling, I32( round + 4 ), F32( round + 8 ));
				}
				if ( held?.Known == "CreateEffectOnPlaceModel" ) putDown ??= EffectOf( I32( Fields( held, behaviour, 0, 5 ) ) );
				if ( held?.Known == "CreateEffectOnUpgradeModel" ) upgraded ??= EffectOf( I32( Fields( held, behaviour, 0, 5 ) ) );
				if ( held?.Known == "CreateSoundOnUpgradeModel" && upgradedSounds.Length == 0 ) upgradedSounds = SoundsAt( Fields( held, behaviour, 0, 36 ), 9 );
				// Two sounds, two on water, two a hero says, six others say back with the towers that say them, and how long after.
				if ( held?.Known == "CreateSoundOnTowerPlaceModel" && placedSounds.Length == 0 ) placedSounds = Uneven( held, behaviour, 0, ( ref int at ) =>
				{
					var sounds = SoundsAt( at, 2 );
					at += 48;
					for ( int text = 0; text < 6; text++ ) Text( ref at, true );
					at += 4;
					return sounds;
				} );
				if ( held?.Known == "TowerExpireModel" ) lasts = Uneven( held, behaviour, 0, ( ref int at ) =>
				{
					// Two flags and two names, then how long it lasts and how many rounds.
					at += 2;
					Text( ref at, true );
					Text( ref at, true );
					at += 8;
					return F32( at - 8 );
				} );
				if ( held?.Known == "PathMovementFromScreenCenterModel" ) flies = new( false, F32( Fields( held, behaviour, 0, CircledSize ) ), 0 );
				if ( held?.Known == "DisplayModel" && Shown( held, behaviour ) is { Length: > 0 } part && part != fields[i].Display && !parts.Contains( part ) )
				{
					parts.Add( part );
					offsets.Add( Vector3.Zero );
				}
				// The first attack with a model of its own in the tower's middle turns that model to aim. The model of
				// another attack is shown with it: Churchill riding in the turret of his tank to fire the machine gun,
				// a Robo Monkey's other arm, the tentacles round a Mermonkey, each where its attack is.
				if ( Aims( behaviour ) is { } aimed )
				{
					var off = AttackOffset( behaviour );
					if ( body is null && off == Vector3.Zero ) body = aimed;
					else if ( aimed != body && aimed != fields[i].Display && !parts.Contains( aimed ) )
					{
						parts.Add( aimed );
						offsets.Add( off );
					}
				}
				if ( held?.Known == "AbilityModel" && ReadAbility( held, behaviour, FamilyOf( name ) ) is { Useful: true } ability ) abilities.Add( ability );
				if ( ReadBuff( held, behaviour, GameModel.FamilyOf( name ) ) is { } buff ) buffs.Add( buff );
				if ( held?.Known == "DiscountZoneModel" && ReadDiscount( held, behaviour ) is { } discount ) discounts.Add( discount );
				if ( held?.Known == "SlowBloonsZoneModel" && ReadSlow( held, behaviour ) is { } slow ) slows.Add( slow );
				// The cash it gives each round, a share more, a time, a picture and a flag.
				if ( held?.Known == "PerRoundCashBonusTowerModel" ) roundCash += F32( Fields( held, behaviour, 0, 46 ) );
				if ( !placed ) continue;
				int before = helpers.Count;
				foreach ( int kept in Kept( held, behaviour ) )
				{
					if ( towers.Holds( kept ) ) helpers.Add( Read( towers.Names[kept - towers.First] ?? name, kept - towers.First, false ) );
				}
				// A handler's beasts are in the order of their kinds, as is how strong each is.
				if ( held?.Known == "BeastHandlerLeashModel" && Pets( held, behaviour ) is { } pets && pets.Length == helpers.Count - before )
				{
					for ( int n = 0; n < pets.Length; n++ ) helpers[before + n] = helpers[before + n] with { Pet = pets[n] };
				}
				helpers.AddRange( Sent( held, behaviour ) );
			}
			// What is kept in the air with nothing said of how it moves goes for the bloons it can reach from its
			// tower, or round its tower when it reaches them all.
			for ( int h = 0; h < helpers.Count; h++ )
			{
				if ( helpers[h] is not { Aircraft: not null, Attacks.Length: > 0 } drone ) continue;
				float reach = drone.Attacks.Max( a => a.Range );
				if ( drone.Flies is null ) helpers[h] = drone with { Flies = reach < Everywhere ? new( true, DroneSpeed, 0, reach ) : new( false, DroneSpeed, 0 ) };
				// One that would stand off further than it reaches keeps to its tower's bloons, and goes right up to them.
				else if ( drone.Flies is { Hovers: true, Reach: 0 } hovers && MathF.Max( hovers.Stand, hovers.Strafe ) >= reach ) helpers[h] = drone with { Flies = hovers with { Stand = 0, Reach = reach } };
			}
			// What an attack shows while it goes on and as it stops, drawn as wide as the tower reaches, is the attack's to show.
			for ( int k = 0; k < attacks.Count; k++ )
			{
				var whileAttacking = attacks[k];
				if ( ranged.FirstOrDefault( r => r.Item1 == whileAttacking.While?.Asset || r.Item1 == whileAttacking.WhileEnds?.Asset ) is not { Item1: not null } link ) continue;
				attacks[k] = whileAttacking with { WhileDrawn = link.Item2 };
				ranged.RemoveAll( r => r.Item1 == whileAttacking.While?.Asset || r.Item1 == whileAttacking.WhileEnds?.Asset );
			}
			// What is drawn as wide as the tower reaches is drawn so, not also as it is.
			for ( int k = parts.Count - 1; k >= 0; k-- )
			{
				if ( !ranged.Any( r => r.Item1 == parts[k] ) ) continue;
				parts.RemoveAt( k );
				offsets.RemoveAt( k );
			}
			// What keeps within its tower's reach goes no further from it than the tower reaches.
			if ( flies is { Reach: < 0 } inRange ) flies = inRange with { Reach = ranges[i] };
			// The tower keeps its own copy of what it attacks with down there, the same in all but where it is kept.
			if ( submerged >= 0 && ReadAttack( submerged ) is { } under )
			{
				static string Shape( Attack a ) => $"{a.Range}/{string.Join( ",", a.Weapons.Select( w => w.Projectile.Id + ":" + w.Interval ) )}";
				int copy = attacks.FindIndex( a => Shape( a ) == Shape( under ) );
				if ( copy >= 0 ) attacks[copy] = attacks[copy] with { Submerged = true };
			}
			return new( name, fields[i].Display, body, [.. parts], aircraft, swoops ?? flies, [.. attacks] ) { Helpers = [.. helpers], Abilities = [.. abilities], Buffs = [.. buffs], Discounts = [.. discounts], Slows = [.. slows], Brambles = brambles, Scrapper = scrapper, RoundCash = roundCash, Range = ranges[i], Set = sets[i], Theme = themes[i], Lasts = lasts < Forever ? lasts : 0, Built = number, Circles = circles, Orbited = orbited, Placed = putDown, PlacedSounds = placedSounds, Freezes = freezes, Ranged = [.. ranged], Upgraded = upgraded, UpgradedSounds = upgradedSounds, PartsAt = [.. offsets] };
		}

		delegate Buff ReadBuffOf( ref int at, string id, float radius, bool own, string[] only );
		readonly Dictionary<int, Dictionary<int, Buff>> buffsOf = [];

		/// <summary>
		/// What a behaviour that helps other towers does for them. Such a section holds what all kinds of
		/// help have of every object, then what its own kind has of each.
		/// </summary>
		Buff ReadBuff( Section section, int id, string family )
		{
			ReadBuffOf own = section?.Known switch
			{
				// How much further by a share and by so much, a name, a flag, a count and a flag.
				"RangeSupportModel" => ( ref int at, string _, float radius, bool self, string[] only ) =>
				{
					var (times, add) = (F32( at ), F32( at + 4 ));
					at += 8;
					string name = Text( ref at, true );
					at += 6;
					return new( name, radius, self, only, times, add, 1, 0, false );
				},
				// How much as long between attacks, a flag, a name, and two numbers.
				"RateSupportModel" => ( ref int at, string _, float radius, bool self, string[] only ) =>
				{
					float times = F32( at );
					at += 5;
					string name = Text( ref at, true );
					at += 8;
					return new( name, radius, self, only, 0, 0, times, 0, false );
				},
				// How many more bloons, a name and a flag.
				"PierceSupportModel" => ( ref int at, string _, float radius, bool self, string[] only ) =>
				{
					float more = F32( at );
					at += 4;
					string name = Text( ref at, true );
					at++;
					return new( name, radius, self, only, 0, 0, 1, more, false );
				},
				// How much more damage, a name and a flag.
				"DamageSupportModel" => ( ref int at, string _, float radius, bool self, string[] only ) =>
				{
					float more = F32( at );
					at += 4;
					string name = Text( ref at, true );
					at++;
					return new( name, radius, self, only, 0, 0, 1, 0, false, more );
				},
				// A flag and a name.
				"VisibilitySupportModel" => ( ref int at, string _, float radius, bool self, string[] only ) =>
				{
					at++;
					return new( Text( ref at, true ), radius, self, only, 0, 0, 1, 0, true );
				},
				_ => null
			};
			if ( own is null ) return null;
			try
			{
				if ( !buffsOf.TryGetValue( section.First, out var all ) )
				{
					// Which towers, whether all of them or those within a distance of its own, whether itself,
					// then the names it is shown by and three more numbers.
					var shared = new (float Radius, bool Own, int Filters)[section.Count];
					int at = section.Body;
					for ( int i = 0; i < section.Count; i++ )
					{
						shared[i] = (data[at + 4] != 0 ? -1 : data[at + 5] != 0 ? F32( at + 6 ) : 0, data[at + 10] != 0, I32( at ));
						at += 12;
						Text( ref at, true );
						Text( ref at, true );
						at += 6;
					}
					all = [];
					for ( int i = 0; i < section.Count; i++ ) all[section.First + i] = own( ref at, null, shared[i].Radius, shared[i].Own, shared[i].Filters > 0 ? [shared[i].Filters.ToString()] : null );
					if ( at != section.End ) throw new InvalidDataException( $"{section.Known} isn't laid out as expected." );
					buffsOf[section.First] = all;
				}
				var buff = all[id];
				if ( buff.Only is null ) return buff with { Id = buff.Id ?? section.Known };

				// One for only some towers is for those of the kinds it names. Told any other way, it is taken
				// to be for its own kind.
				return buff with { Id = buff.Id ?? section.Known, Only = Kinds( int.Parse( buff.Only[0] ), family ) };
			}
			catch ( InvalidDataException e )
			{
				complaints.Add( e.Message );
				return null;
			}
		}

		/// <summary>
		/// More damage to some kinds of bloon: the kinds as text and as a list, how many times as much, how
		/// much more, whether a bloon must be all the kinds, and two flags.
		/// </summary>
		Bonus? ReadBonus( Section section, int id )
		{
			try
			{
				return Uneven( section, id, Pass, ( ref int next ) =>
				{
					string tags = Text( ref next, true );
					var bonus = new Bonus( tags?.Split( ',', StringSplitOptions.RemoveEmptyEntries ) ?? [], data[next + 12] != 0, F32( next + 4 ), F32( next + 8 ) );
					next += 15;
					return bonus.Tags.Length > 0 ? bonus : (Bonus?)null;
				} );
			}
			catch ( InvalidDataException e )
			{
				complaints.Add( e.Message );
				return null;
			}
		}

		readonly Dictionary<int, Discount> discountsOf = [];

		/// <summary>
		/// A discount. The section holds two names, a count and whether it is everywhere of every object, then
		/// of each: the share, a count, a name, whether for itself, the furthest step and the least, the kinds
		/// of tower as text and as a list, a flag, an upgrade, two flags and filters.
		/// </summary>
		Discount ReadDiscount( Section section, int id )
		{
			try
			{
				if ( discountsOf.Count == 0 )
				{
					int at = section.Body;
					var everywhere = new bool[section.Count];
					for ( int i = 0; i < section.Count; i++ )
					{
						Text( ref at, true );
						Text( ref at, true );
						everywhere[i] = data[at + 4] != 0;
						at += 5;
					}
					for ( int i = 0; i < section.Count; i++ )
					{
						float share = F32( at );
						at += 8;
						string name = Text( ref at, true );
						bool own = data[at] != 0;
						int furthest = I32( at + 1 );
						at += 9;
						Text( ref at, true );
						int kinds = I32( at );
						at += 5;
						Text( ref at, true );
						everywhere[i] |= data[at + 1] != 0;
						at += 6;
						discountsOf[section.First + i] = new( name ?? section.Known, share, furthest, kinds > 0 && Strings( kinds ) is { Length: > 0 } only ? only : null, everywhere[i], own );
					}
					if ( at != section.End )
					{
						discountsOf.Clear();
						throw new InvalidDataException( "DiscountZoneModel isn't laid out as expected." );
					}
				}
				return discountsOf.GetValueOrDefault( id );
			}
			catch ( Exception e ) when ( e is InvalidDataException or IndexOutOfRangeException )
			{
				complaints.Add( e.Message );
				return null;
			}
		}

		/// <summary>
		/// A zone bloons are slow in: how far it reaches, a name, a flag, filters, the share of their speed
		/// they keep and a change to it, whether it reaches as far as the tower and how much further, the kind
		/// of bloon as text and as a list, whether those or all others, an angle and a flag.
		/// </summary>
		SlowZone ReadSlow( Section section, int id )
		{
			try
			{
				return Uneven( section, id, 0, ( ref int at ) =>
				{
					float radius = F32( at );
					at += 4;
					Text( ref at, true );
					float speed = F32( at + 5 );
					bool bound = data[at + 13] != 0;
					float further = F32( at + 14 );
					at += 18;
					string tag = Text( ref at, true );
					bool has = data[at + 4] != 0;
					at += 10;
					return new SlowZone( bound ? 0 : radius, bound ? further : 0, speed, tag is { Length: > 0 } ? tag : null, has );
				} );
			}
			catch ( InvalidDataException e )
			{
				complaints.Add( e.Message );
				return null;
			}
		}

		// The kinds of tower a list of filters lets through, or null if all.
		string[] Kinds( int filters, string family )
		{
			var kinds = new List<string>();
			bool told = true;
			foreach ( int filter in Objects( filters ) )
			{
				if ( Holding( filter ) is { Known: "FilterInBaseTowerIdModel" } named && Strings( I32( Fields( named, filter, 0, 4 ) ) ) is { } names ) kinds.AddRange( names );
				// Or the set of towers it is for, after a list of sets.
				else if ( Holding( filter ) is { Known: "FilterInSetModel" } set ) kinds.Add( SetOf + I32( Fields( set, filter, 0, 8 ) + 4 ) );
				else told = false;
			}
			return told ? (kinds.Count > 0 ? [.. kinds] : null) : [family];
		}

		readonly Dictionary<int, Dictionary<int, (Buff Does, float For, int Filters)>> zonesOf = [];

		// How far a help that reaches every tower is said to reach.
		const float EveryTower = 9999;

		/// <summary>
		/// What an ability does for the towers near for a while. Such a section holds two names of every
		/// object, then of each: how far it reaches, what it does, how many towers at most, a name, two flags,
		/// how long it lasts and which towers.
		/// </summary>
		(Buff Does, float For)? ReadZone( Section section, int id, string family )
		{
			try
			{
				if ( !zonesOf.TryGetValue( section.First, out var all ) )
				{
					int at = section.Body;
					for ( int i = 0; i < section.Count; i++ )
					{
						at += 2;
						Text( ref at, true );
						Text( ref at, true );
					}
					all = [];
					for ( int i = 0; i < section.Count; i++ )
					{
						float range = F32( at ), rate = 1, pierce = 0, damage = 0;
						at += 4;
						switch ( section.Known )
						{
							case "ActivateRateSupportZoneModel": rate = F32( at ); at += 4; break;
							case "ActivatePierceSupportZoneModel": pierce = I32( at ); at += 4; break;
							case "ActivateTowerDamageSupportZoneModel": damage = F32( at ); at += 4; break;
						}
						at += 4;
						string name = Text( ref at, true );
						at += 2;
						float lasts = F32( at );
						at += 4;
						// Then what it is shown by and which towers, among flags and numbers that differ by kind.
						int filters = 0;
						switch ( section.Known )
						{
							case "ActivateRateSupportZoneModel": filters = I32( at + 4 ); at += 10; break;
							case "ActivatePierceSupportZoneModel": filters = I32( at + 8 ); at += 13; break;
							case "ActivateVisibilitySupportZoneModel": filters = I32( at + 4 ); at += 9; break;
							default: at += 14; break;
						}
						float radius = range >= EveryTower ? -1 : range;
						all[section.First + i] = (new( name ?? section.Known, radius, true, null, 0, 0, rate, pierce, section.Known == "ActivateVisibilitySupportZoneModel", damage ), lasts, filters);
					}
					if ( at != section.End ) throw new InvalidDataException( $"{section.Known} isn't laid out as expected." );
					zonesOf[section.First] = all;
				}
				var (does, time, which) = all[id];
				return (which > 0 ? does with { Only = Kinds( which, family ) } : does, time);
			}
			catch ( InvalidDataException e )
			{
				complaints.Add( e.Message );
				return null;
			}
		}

		// What follows a fan club's seven pictures: the pierce, size and damage it adds, its effects and where they come from.
		const int FanClubRest = 48;

		/// <summary>
		/// What was read of an object in a section of things an ability does that are shown on the towers
		/// they are done for: it begins with two flags and two names of every object.
		/// </summary>
		T Buffed<T>( Section section, int id, ReadOne<T> read )
		{
			if ( !uneven.TryGetValue( section.First, out var known ) )
			{
				var all = new Dictionary<int, T>();
				int at = section.Body;
				for ( int i = 0; i < section.Count; i++ )
				{
					at += 2;
					Text( ref at, true );
					Text( ref at, true );
				}
				for ( int i = 0; i < section.Count; i++ ) all[section.First + i] = read( ref at );
				if ( at != section.End ) throw new InvalidDataException( $"{section.Known ?? section.Class} isn't laid out as expected." );
				uneven[section.First] = known = all;
			}
			return ((Dictionary<int, T>)known)[id];
		}

		// How far an attack that reaches everywhere reaches, how long the mount has attacks the game counts the
		// uses of last, and how long it gives each attack of a count.
		const float AnyRange = 10000, CountedFor = 10, CountedAttack = 0.5f;

		// What follows an ability's names, picture and behaviours, and where in it is how long it takes to be ready again.
		// and whether it is ready as soon as the tower has it.
		const int AbilityRest = 49, AbilityCooldown = 45, AbilityStartsReady = 28, AbilityOnLivesLost = 19;

		// An attack an ability turns on: the attacks, seven flags, of which the third turns the tower's own
		// attacks off, and how long they stay on.
		const int TurnedOnSize = 15, TurnedOnInstead = 6, TurnedOnFor = 11;

		/// <summary>
		/// An ability, from the behaviours it holds: those that attack, make something or are seen and heard.
		/// </summary>
		Ability ReadAbility( Section section, int id, string family )
		{
			try
			{
				var (name, picture, behaviours, cooldown, startsReady, onLeak) = Uneven( section, id, 0, ( ref int at ) =>
				{
					// Its class's name, the name it is shown by and what it is said to do, then its picture.
					Text( ref at, true );
					string shown = Text( ref at, true );
					Text( ref at, true );
					string icon = Text( ref at, false );
					int holds = I32( at );
					// Whether it goes off by itself as a bloon is about to get away, or as one does.
					bool preLeak = data[at + 4] != 0, leak = data[at + 5] != 0;
					at += 6;
					Text( ref at, true );
					at += AbilityRest;
					// ... or as lives are lost.
					return (shown, icon, holds, F32( at - AbilityRest + AbilityCooldown ), data[at - AbilityRest + AbilityStartsReady] != 0,
						preLeak || leak || data[at - AbilityRest + AbilityOnLivesLost] != 0);
				} );

				var attacks = new List<Attack>();
				var once = new List<Weapon>();
				var makes = new List<Tower>();
				float lasts = 0;
				bool instead = false;
				int hurts = 0;
				Effect? effect = null;
				bool effectEnds = false;
				string[] sounds = [];
				var helps = new List<(Buff, float)>();
				Morph becomes = null;
				var gives = new List<Gift>();
				float cash = 0, owed = 0, repaid = 0, mostCash = 0, lives = 0;
				float[] cashPer = [];
				string[] cashFor = [];
				string guise = null, slowsTag = null;
				float guiseFor = 0, slowsTo = 0, slowsFor = 0, slowWithin = 0;
				bool readies = false;
				Effect? ends = null;
				float endsAfter = 0;
				(float, float, float, int)? barrage = null;
				(float, float)? faster = null;
				float shields = 0;
				(Effect?, Effect?, float)? jumps = null;
				// Something an ability puts where the bloons are: it is there at once.
				void Lands( int projectile, int emission, int times = 1 )
				{
					if ( ReadProjectile( projectile, 0 ) is not { Useful: true } landed ) return;
					landed.Instant = true;
					var let = emission > 0 ? ReadEmission( emission, out _ ) : new( Emit.Single, 1, 0 );
					for ( int i = 0; i < times; i++ ) once.Add( new( 0, let, landed, null, [] ) );
				}
				foreach ( int behaviour in Objects( behaviours ) )
				{
					var held = Holding( behaviour );
					int at;
					switch ( held?.Known )
					{
						case "ActivateAttackModel":
							at = Fields( held, behaviour, 0, TurnedOnSize );
							foreach ( int turned in Objects( I32( at ) ) )
							{
								if ( ReadAttack( turned ) is { } attack ) attacks.Add( attack );
								// An attack that reaches nowhere is used the once, where the bloons are.
								else if ( Holding( turned ) is { Known: "AttackModel" or "AttackAirUnitModel" } unranged )
								{
									int nowhere = unranged.Known == "AttackModel" ? Fields( unranged, turned, 0, AttackSize ) : unranged.Body + AttackSize * (turned - unranged.First);
									if ( F32( nowhere + 8 ) > 0 ) continue;
									foreach ( int weapon in Objects( I32( nowhere ) ) )
									{
										var (emission, projectile, _, _, _) = WeaponFields( weapon );
										Lands( projectile, emission );
									}
								}
							}
							lasts = MathF.Max( lasts, F32( at + TurnedOnFor ) );
							instead |= data[at + TurnedOnInstead] != 0;
							break;
						case "CreateProjectileOnAbilityActivateModel":
							at = Fields( held, behaviour, 0, 13 );
							if ( ReadProjectile( I32( at ), 0 ) is { Useful: true } thrown ) once.Add( new( 0, ReadEmission( I32( at + 4 ), out _ ), thrown, null, [] ) );
							break;
						case "AbilityCreateTowerModel":
							if ( Builds( I32( Fields( held, behaviour, 0, 15 ) ) ) is { } made ) makes.Add( made );
							break;
						case "AbilityDamageAllModel":
							hurts = Math.Max( hurts, I32( Fields( held, behaviour, 0, 9 ) ) );
							break;
						case "ActivateRateSupportZoneModel" or "ActivatePierceSupportZoneModel" or "ActivateVisibilitySupportZoneModel" or "ActivateTowerDamageSupportZoneModel":
							if ( ReadZone( held, behaviour, family ) is { } zone ) helps.Add( zone );
							break;
						// For how many sixtieths of a second it reaches further, by what share and by how much.
						case "IncreaseRangeModel":
							at = Fields( held, behaviour, 0, 13 );
							helps.Add( (new( held.Known, 0, true, [Itself], F32( at + 4 ) - 1, F32( at + 8 ), 1, 0, false ), I32( at ) / 60f) );
							break;
						// How much as long between its attacks, what it then throws looks like, a flag, for how long,
						// how much more damage, how much bigger and a flag.
						case "TurboModel":
							at = Fields( held, behaviour, 0, 22 );
							helps.Add( (new( held.Known, 0, true, [Itself], 0, 0, F32( at ), 0, false, I32( at + 13 ) ), F32( at + 9 )) );
							break;
						// For how many sixtieths of a second what it throws is changed, the change's name, how much
						// more damage, a flag and an order, what is added to what it throws, a projectile, a
						// picture and an effect.
						case "MutateProjectileOnAbilityModel":
							var changed = Uneven( held, behaviour, 0, ( ref int next ) =>
							{
								float seconds = I32( next ) / 60f;
								next += 4;
								string change = Text( ref next, true );
								int more = I32( next );
								int adds = I32( next + 9 );
								next += 17;
								Text( ref next, false );
								next += 4;
								var bonus = adds > 0 && Holding( adds ) is { Known: "DamageModifierForTagModel" } tagged ? ReadBonus( tagged, adds ) : null;
								return (new Buff( change ?? held.Known, 0, true, [Itself], 0, 0, 1, 0, false, more ) { Bonuses = bonus is { } one ? [one] : [] }, seconds);
							} );
							if ( changed.Item1.Damage > 0 || changed.Item1.Bonuses.Length > 0 ) helps.Add( changed );
							break;
						// Three flags and an order, the tower to turn into and another, two effects, the furthest
						// step, the most cost and the most towers, the kinds as text and as a list, a flag, what
						// stops it as text and as a list, two flags, two numbers, a list, how long and how soon.
						case "MorphTowerModel":
							becomes = Uneven( held, behaviour, 0, ( ref int next ) =>
							{
								bool self = data[next + 6] != 0;
								int into = I32( next + 7 ) > 0 ? I32( next + 7 ) : I32( next + 11 );
								int tier = I32( next + 23 ), most = I32( next + 31 );
								next += 35;
								string kinds = Text( ref next, true );
								next += 5;
								Text( ref next, true );
								float seconds = F32( next + 18 );
								next += 26;
								return new Morph( into > 0 ? Builds( into ) : null, MathF.Max( seconds, 0 ), self, most, tier, kinds?.Split( ',', StringSplitOptions.RemoveEmptyEntries ) ?? [] );
							} );
							break;
						// Its name, a flag, how much further the towers reach by a share and by so much, how far it
						// reaches, how many towers, a flag, how long and which towers.
						case "ActivateRangeSupportZoneModel":
							helps.Add( Buffed( held, behaviour, ( ref int next ) =>
							{
								string zone = Text( ref next, true );
								next += 27;
								float radius = F32( next - 18 );
								return (new Buff( zone ?? held.Known, radius >= EveryTower ? -1 : radius, data[next - 10] != 0, null, F32( next - 26 ), F32( next - 22 ), 1, 0, false ), F32( next - 9 ));
							} ) );
							break;
						// Its name, a flag, how far it reaches, a flag, how many towers, two flags, how long, the
						// damage it adds against some bloons, and which towers.
						case "ActivateDamageModifierSupportZoneModel":
							var against = Buffed( held, behaviour, ( ref int next ) =>
							{
								string zone = Text( ref next, true );
								next += 24;
								float radius = F32( next - 23 );
								int adds = I32( next - 8 );
								var bonus = adds > 0 && Holding( adds ) is { Known: "DamageModifierForTagModel" } tagged ? ReadBonus( tagged, adds ) : null;
								return (new Buff( zone ?? held.Known, radius >= EveryTower ? -1 : radius, data[next - 14] != 0, null, 0, 0, 1, 0, false ) { Bonuses = bonus is { } one ? [one] : [] }, F32( next - 12 ));
							} );
							if ( against.Item1.Bonuses.Length > 0 ) helps.Add( against );
							break;
						// How many times as often the towers it reaches attack, a flag, three names and how long.
						case "CallToArmsModel":
							helps.Add( Uneven( held, behaviour, 0, ( ref int next ) =>
							{
								float times = F32( next );
								next += 5;
								Text( ref next, true );
								Text( ref next, true );
								string call = Text( ref next, true );
								next += 4;
								return (new Buff( call ?? held.Known, 0, true, null, 0, 0, 1 / MathF.Max( times, 0.01f ), 0, false ), F32( next - 4 ));
							} ) );
							break;
						// How many times as far it reaches, what it then throws looks like and how much bigger it
						// is, the bloons it can't pop, how much more damage, its name and how long.
						case "LongArmOfLightModel":
							helps.Add( Uneven( held, behaviour, 0, ( ref int next ) =>
							{
								float times = F32( next );
								int more = I32( next + 16 ), cannot = I32( next + 12 );
								next += 20;
								string arm = Text( ref next, true );
								next += 4;
								return (new Buff( arm ?? held.Known, 0, true, [Itself], times - 1, 0, 1, 0, false, more, cannot == 0 ), F32( next - 4 ));
							} ) );
							break;
						// For how many sixtieths of a second it does how much more damage, and what it throws looks like.
						case "DamageUpModel":
							at = Fields( held, behaviour, 0, 12 );
							helps.Add( (new( held.Known, 0, true, [Itself], 0, 0, 1, 0, false, I32( at + 4 ) ), I32( at ) / 60f) );
							break;
						// For how many sixtieths of a second the towers it reaches reach how many times as far, how
						// much less they spread, two pictures, an effect, three names and an order.
						case "TakeAimModel":
							helps.Add( Uneven( held, behaviour, 0, ( ref int next ) =>
							{
								float seconds = I32( next ) / 60f, times = F32( next + 4 );
								next += 12;
								Text( ref next, false );
								Text( ref next, false );
								next += 4;
								Text( ref next, true );
								Text( ref next, true );
								Text( ref next, true );
								next += 4;
								return (new Buff( held.Known, 0, true, null, times - 1, 0, 1, 0, false ), seconds);
							} ) );
							break;
						// For how many sixtieths of a second a tower takes how much as long between attacks, a
						// village's reach, two names, how many at once, two pictures, an effect, two names, then
						// what a paragon's does.
						case "OverclockModel":
							gives.Add( Uneven( held, behaviour, 0, ( ref int next ) =>
							{
								float seconds = I32( next ) / 60f, rate = F32( next + 4 );
								next += 12;
								string clock = Text( ref next, true );
								Text( ref next, true );
								next += 4;
								Text( ref next, false );
								Text( ref next, false );
								next += 4;
								Text( ref next, true );
								Text( ref next, true );
								next += 17;
								return new Gift( new Buff( clock ?? held.Known, -1, false, null, 0, 0, rate, 0, false ), seconds, 1, int.MaxValue, false );
							} ) );
							break;
						// How long, how much more damage, how many towers, what they then do, which towers and an effect.
						case "BiohackModel":
							gives.Add( Buffed( held, behaviour, ( ref int next ) =>
							{
								next += 24;
								return new Gift( new Buff( held.Known, 0, false, null, 0, 0, 1, 0, false, F32( next - 20 ) ), F32( next - 24 ), I32( next - 16 ), int.MaxValue, false );
							} ) );
							break;
						// How long, the furthest step and how many towers of its kind, how far, and how much as
						// long they take between attacks: then what it looks like.
						case "MonkeyFanClubModel":
							gives.Add( Uneven( held, behaviour, 0, ( ref int next ) =>
							{
								int numbers = next;
								next += 24;
								for ( int i = 0; i < 7; i++ ) Text( ref next, false );
								var club = new Gift( new Buff( held.Known, F32( numbers + 12 ), true, [family], 0, 0, F32( numbers + 16 ), F32( next ), false, I32( next + 8 ) ), F32( numbers ), I32( numbers + 8 ), I32( numbers + 4 ), true );
								next += FanClubRest;
								Text( ref next, true );
								next += 4;
								return club;
							} ) );
							break;
						// The cash lent, the share of what is earned after that pays it back, a picture and how long it shows.
						case "ImfLoanModel":
							(cash, repaid) = Uneven( held, behaviour, 0, ( ref int next ) =>
							{
								var loan = (F32( next ), F32( next + 4 ));
								next += 8;
								Text( ref next, false );
								next += 8;
								return loan;
							} );
							owed = cash;
							break;
						// The towers that count, the cash, how much more for each by its step, how much further it
						// looks for them, the most cash, then how the sum is shown.
						case "CashPerTowerInRangeModel":
							(cash, cashFor, cashPer, mostCash) = Uneven( held, behaviour, 0, ( ref int next ) =>
							{
								var pays = (F32( next + 4 ), Strings( I32( next ) ) ?? [], Floats( I32( next + 8 ) ) ?? [], F32( next + 16 ));
								next += 20;
								Text( ref next, false );
								next += 12;
								return pays;
							} );
							break;
						case "BonusLivesOnAbilityModel":
							lives = F32( Fields( held, behaviour, 0, 4 ) );
							break;
						// For how many sixtieths of a second what it throws pops every kind of bloon, or all but some.
						case "ChangeDamageTypeModel":
							at = Fields( held, behaviour, 0, 9 );
							if ( I32( at + 5 ) == 0 ) helps.Add( (new( held.Known, 0, true, [Itself], 0, 0, 1, 0, false, 0, true ), I32( at ) / 60f) );
							break;
						// What it looks like meanwhile, a flag, an effect, a flag, an animation and how long.
						case "SwitchDisplayModel":
							(guise, guiseFor) = Uneven( held, behaviour, 0, ( ref int next ) =>
							{
								string looks = Text( ref next, false );
								next += 14;
								return (looks, F32( next - 4 ));
							} );
							break;
						// What sacrificing a tower earns, a picture, an effect, two sounds, how much faster and
						// further the hero then is and for how long, a picture, two names, and what more it adds.
						case "BloodSacrificeModel":
							helps.Add( Uneven( held, behaviour, 0, ( ref int next ) =>
							{
								next += 4;
								Text( ref next, false );
								next += 4;
								Text( ref next, false );
								Text( ref next, false );
								float faster = F32( next ), reaches = F32( next + 4 ), seconds = F32( next + 8 );
								next += 16;
								Text( ref next, false );
								Text( ref next, true );
								Text( ref next, true );
								next += 12;
								return (new Buff( held.Known, 0, true, [Itself], reaches, 0, 1 - faster, 0, false ), seconds);
							} ) );
							break;
						// How far it reaches and how long it lasts, its name, a flag, which bloons, how fast they
						// then go, three numbers, the tag of the bloons it slows, as text and a list, and a flag.
						case "ActivateSlowZoneOnAbilityModel":
							(slowWithin, slowsFor, slowsTo, slowsTag) = Uneven( held, behaviour, 0, ( ref int next ) =>
							{
								float radius = F32( next ), seconds = F32( next + 4 );
								next += 8;
								Text( ref next, true );
								float speed = F32( next + 5 );
								next += 18;
								string tag = Text( ref next, true );
								next += 5;
								return (radius >= EveryTower ? -1 : radius, seconds, speed, tag);
							} );
							break;
						case "ArtilleryCommandModel":
							Fields( held, behaviour, 0, 9 );
							readies = true;
							break;
						// What it gives what the tower throws, and for how many sixtieths no bloon costs lives.
						case "AbilityCancelLeakModel":
							shields = I32( Fields( held, behaviour, 0, 8 ) + 4 ) / 60f;
							break;
						// How long, which bloons it isn't for, and what is shown.
						case "ImmunityModel":
							at = Fields( held, behaviour, 0, 12 );
							shields = F32( at );
							// What it shows is shown for as long as the bloons can't get through.
							if ( effect is null && EffectOf( I32( at + 8 ) ) is { } shielding ) (effect, effectEnds) = (shielding, true);
							break;
						// How long between its strikes, their damage, how many bloons a strike goes on through,
						// how long between them, for how long, what strikes and how.
						case "ActivateLightningRodZapModel":
							at = Fields( held, behaviour, 0, 28 );
							if ( ReadProjectile( I32( at + 20 ), 0 ) is { Useful: true } struck && F32( at ) > 0 )
							{
								attacks.Add( new( AnyRange, [new( F32( at ), ReadEmission( I32( at + 24 ), out bool atOnce ), struck, null, [] )], true ) );
								if ( atOnce ) struck.Instant = true;
								lasts = MathF.Max( lasts, F32( at + 16 ) );
							}
							break;
						// The attacks, six flags and how many times they are used: the mount has them for a while.
						case "ActivateAttackUntillXAttacksModel":
							at = Fields( held, behaviour, 0, 14 );
							foreach ( int turned in Objects( I32( at ) ) )
							{
								if ( ReadAttack( turned ) is not { } counted ) continue;
								attacks.Add( counted );
								lasts = MathF.Max( lasts, CountedFor );
							}
							break;
						// A wait and how long between, a picture, what is thrown and how, from where, three effects,
						// four animations, two sounds and a number.
						case "FinalStrikeModel":
							at = Fields( held, behaviour, 0, 101 );
							Lands( I32( at + 41 ), I32( at + 45 ) );
							effect ??= EffectOf( I32( at + 65 ) );
							break;
						// The towers it is for, how many bursts, how fast, how and what bursts.
						case "FrozenCascadeModel":
							at = Fields( held, behaviour, 0, 37 );
							Lands( I32( at + 33 ), I32( at + 29 ) );
							break;
						// Bloons are sent a rank lower for so long: those out lose a layer.
						case "SyphonFundingModel":
							Fields( held, behaviour, 0, 4 );
							hurts = Math.Max( hurts, 1 );
							break;
						// A name, how many times it can be had at once, how long each lasts, how many are lost at
						// a time and how much as long between attacks each makes it, then pictures' names.
						case "OverchargeModel":
							helps.Add( Uneven( held, behaviour, 0, ( ref int next ) =>
							{
								string charge = Text( ref next, true );
								int most = I32( next );
								float each = F32( next + 4 ), rate = F32( next + 12 );
								next += 20;
								Text( ref next, true );
								Text( ref next, true );
								// They are lost one by one: over the whole time it has about half of them.
								return (new Buff( charge ?? held.Known, 0, true, [Itself], 0, 0, MathF.Pow( rate, most / 2f ), 0, false ), each * most);
							} ) );
							break;
						// A name and a picture, how much more it goes through, how much longer it lasts and how
						// many times the damage, a flag, what it then can't pop, for how many attacks, for how
						// long, a flag, how far and how many towers, a kind, a flag, which steps, a flag, a wait,
						// two lists, two pictures' names, two effects and a flag.
						case "SniperAmmoSwapBehaviorModel":
							helps.Add( Uneven( held, behaviour, 0, ( ref int next ) =>
							{
								string swap = Text( ref next, true );
								Text( ref next, false );
								int pierce = I32( next ), shots = I32( next + 17 );
								float times = F32( next + 8 ), seconds = F32( next + 21 );
								next += 34;
								Text( ref next, true );
								next += 18;
								Text( ref next, true );
								Text( ref next, true );
								next += 9;
								// The game counts its attacks: the mount gives each of them so long.
								return (new Buff( swap ?? held.Known, 0, true, [Itself], 0, 0, 1, pierce, false ) { Bonuses = times > 1 ? [new Bonus( [], true, times, 0 )] : [] }, seconds > 0 ? seconds : shots * CountedAttack);
							} ) );
							break;
						// How long, a tower that looks and the tower that attacks, and what is shown as it goes.
						case "UCAVModel":
							at = Fields( held, behaviour, 0, 16 );
							if ( Builds( I32( at + 8 ) ) is { } craft ) makes.Add( craft with { Lasts = F32( at ) } );
							break;
						// How long, the drones, and how near they end.
						case "DroneSwarmModel":
							at = Fields( held, behaviour, 0, 16 );
							if ( Holding( I32( at + 4 ) ) is { Known: "DroneSupportModel" } drones )
							{
								int swarm = Fields( drones, I32( at + 4 ), 0, DronesSize );
								if ( Builds( I32( swarm ) ) is { } drone ) makes.AddRange( Enumerable.Repeat( drone with { Lasts = F32( at ) }, I32( swarm + DronesCount ) ) );
							}
							break;
						// Two waits, how many times, what lands, how, two effects, a wait and two sounds.
						case "SwordChargeModel":
							at = Fields( held, behaviour, 0, 40 );
							Lands( I32( at + 12 ), I32( at + 16 ), Math.Max( I32( at + 8 ), 1 ) );
							effect ??= EffectOf( I32( at + 20 ) );
							break;
						// Two waits, what lands and what it leaves, three effects, how, a wait and a sound.
						case "LeapingSwordModel":
							at = Fields( held, behaviour, 0, 40 );
							Lands( I32( at + 8 ), I32( at + 28 ) );
							Lands( I32( at + 12 ), I32( at + 28 ) );
							effect ??= EffectOf( I32( at + 20 ) );
							break;
						// What is put down and how, where it may be, how near, a circle, a wait, two effects, a
						// sound, a tower, a place, a flag and a picture.
						case "PlaceProjectileAtModel":
							at = Fields( held, behaviour, 0, 57 );
							Lands( I32( at ), I32( at + 4 ) );
							effect ??= EffectOf( I32( at + 28 ) );
							break;
						// How far it looks, how long between throws, for how long, how far a throw goes, what is
						// thrown and how, and the times again in sixtieths.
						case "WarcryModel":
							at = Fields( held, behaviour, 0, 32 );
							if ( ReadProjectile( I32( at + 16 ), 0 ) is { Useful: true } cried && F32( at + 4 ) > 0 )
							{
								attacks.Add( new( F32( at ), [new( F32( at + 4 ), ReadEmission( I32( at + 20 ), out _ ), cried, null, [] )], true ) );
								lasts = MathF.Max( lasts, F32( at + 8 ) );
							}
							break;
						// The attack that marks and the attack that follows, and how long each takes in sixtieths.
						case "MarkedToPopModel":
							at = Fields( held, behaviour, 0, 16 );
							if ( ReadAttack( I32( at + 4 ) ) is { } follows )
							{
								attacks.Add( follows );
								lasts = MathF.Max( lasts, (I32( at + 8 ) + I32( at + 12 )) / 60f );
							}
							break;
						// For how many sixtieths, what it does to a blimp, how many blimps, and a name.
						case "MoabBarrageModel":
							at = Fields( held, behaviour, 0, 25 );
							if ( Holding( I32( at + 4 ) ) is { Known: "MoabBarrageBloonBehaviorModel" } worn )
							{
								// The damage, what it gets past, a wait and how long between.
								int wears = worn.Body + (worn.End - worn.Body) / worn.Count * (I32( at + 4 ) - worn.First);
								barrage = (I32( wears ), F32( wears + 16 ), I32( at ) / 60f, I32( at + 8 ));
							}
							break;
						// How long, in seconds and sixtieths, how much faster, two effects and an animation.
						case "FlightBoostAbilityModel":
							at = Fields( held, behaviour, 0, 24 );
							faster = (F32( at + 8 ), F32( at ));
							effect ??= EffectOf( I32( at + 12 ) );
							break;
						// A flag, how far, a name, a height, a wait, a flag, a wait, a flag, a picture, a sound,
						// what is shown where it leaves and where it comes, and what it throws on coming, and how.
						case "DarkshiftModel":
							var shift = Uneven( held, behaviour, 0, ( ref int next ) =>
							{
								float within = data[next] != 0 ? F32( next + 1 ) : 0;
								next += 5;
								Text( ref next, true );
								next += 14;
								var read = (Leaves: EffectOf( I32( next + 8 ) ), Arrives: EffectOf( I32( next + 12 ) ), within, Throws: I32( next + 16 ), How: I32( next + 20 ));
								next += 24;
								return read;
							} );
							jumps = (shift.Leaves, shift.Arrives, shift.within);
							// What it throws where it comes: Masked Dan's smash, that stuns what it lands among.
							if ( ReadProjectile( shift.Throws, 0 ) is { Useful: true } landed ) once.Add( new( 0, ReadEmission( shift.How, out _ ), landed, null, [] ) );
							break;
						// Two pictures, what is shown, a wait, two messages, three sounds and a flag.
						case "RedeployModel":
							jumps = Uneven( held, behaviour, 0, ( ref int next ) =>
							{
								Text( ref next, false );
								Text( ref next, false );
								var shown = EffectOf( I32( next ) );
								next += 8;
								Text( ref next, true );
								Text( ref next, true );
								next += 13;
								return ((Effect?, Effect?, float)?)(shown, shown, 0f);
							} );
							break;
						case "CreateEffectOnAbilityEndModel":
							at = Fields( held, behaviour, 0, 8 );
							(ends, endsAfter) = (EffectOf( I32( at ) ), F32( at + 4 ));
							break;
						case "CreateEffectOnAbilityModel":
							if ( effect is null && EffectOf( I32( Fields( held, behaviour, 0, 9 ) ) ) is { } onAbility )
							{
								effect = onAbility;
								effectEnds = data[Fields( held, behaviour, 0, 9 ) + 6] != 0;
							}
							break;
						case "CreateSoundOnAbilityModel":
							if ( sounds.Length == 0 ) sounds = SoundsAt( Fields( held, behaviour, 0, 12 ), 1 );
							break;
					}
				}
				// What the game ends as the ability does lasts only as long as it.
				if ( effectEnds && MathF.Max( lasts, shields ) is > 0 and var over && effect is { } ending ) effect = ending with { Lifespan = MathF.Min( ending.Lifespan, over ) };
				return new( name ?? "Ability", cooldown, [.. attacks], lasts, instead, [.. once], [.. makes], hurts, effect, sounds ) { StartsReady = startsReady, OnLeak = onLeak, Icon = picture, Helps = [.. helps], Becomes = becomes, Gives = [.. gives], Cash = cash, Owed = owed, Repaid = repaid, CashFor = cashFor, CashPer = cashPer, MostCash = mostCash, Lives = lives, Guise = guise, GuiseFor = guiseFor, SlowsTo = slowsTo, SlowsFor = slowsFor, SlowWithin = slowWithin, SlowsTag = slowsTag, Readies = readies, Ends = ends, EndsAfter = endsAfter, Barrage = barrage, Faster = faster, Jumps = jumps, Shields = shields };
			}
			catch ( InvalidDataException e )
			{
				complaints.Add( e.Message );
				return null;
			}
		}

		// A tower made by another: the tower, then a flag.
		const int CreatedSize = 5;

		// The drones a tower keeps: the drone, how many of them, and where in the record that ends.
		const int DronesSize = 50, DronesCount = 4;

		// How fast a drone goes, which the game's model doesn't say: as fast as a spirit.
		const float DroneSpeed = 100;

		// An attack that reaches this far reaches the whole map.
		const float Everywhere = 10000;

		/// <summary>
		/// The towers an attack sends out and keeps: a weapon that makes a tower, and only so many of it, keeps
		/// that many, as a carrier does its planes.
		/// </summary>
		IEnumerable<Tower> Sent( Section section, int id )
		{
			if ( section?.Known != "AttackModel" ) yield break;
			foreach ( int weapon in Objects( I32( Fields( section, id, 0, AttackSize ) ) ) )
			{
				var (_, projectile, _, behaviours, _) = WeaponFields( weapon );
				int most = 0;
				foreach ( int behaviour in Objects( behaviours ) )
				{
					if ( Holding( behaviour ) is not { Known: "SubTowerFilterModel" } filter ) continue;
					// A flag and the name of the tower, the names of others, then how many there may be.
					most = (int)Uneven( filter, behaviour, 0, ( ref int at ) =>
					{
						at++;
						Text( ref at, false );
						at += 9;
						return F32( at - 5 );
					} );
				}
				if ( most <= 0 || ReadProjectile( projectile, 0 ) is not { Builds.Length: > 0 } thrown ) continue;
				for ( int i = 0; i < most; i++ ) yield return thrown.Builds[0];
			}
		}

		// A beast handler's leash, and where in it its second beast is. Its first is at the start.
		const int LeashSize = 247, LeashSecond = 8;

		/// <summary>
		/// The towers a behaviour has its tower keep by it.
		/// </summary>
		int[] Kept( Section section, int id )
		{
			if ( section?.Known == "TowerCreateTowerModel" )
			{
				if ( section.End - section.Body != (long)CreatedSize * section.Count ) throw new InvalidDataException( "TowerCreateTowerModel isn't laid out as expected." );
				return [I32( section.Body + CreatedSize * (id - section.First) )];
			}
			// The totem a mermonkey stands where it can play to: the game puts it down where the mermonkey is.
			// Whether it must stand within its reach, what shows where it may and may not go, and how long until another.
			if ( section?.Known == "TranceTotemSpawnerModel" ) return [(int)Row( section, id, "obssf" )[0]];
			if ( section?.Known == "BeastHandlerLeashModel" )
			{
				if ( section.End - section.Body != (long)LeashSize * section.Count ) throw new InvalidDataException( "BeastHandlerLeashModel isn't laid out as expected." );
				int at = section.Body + LeashSize * (id - section.First);
				return [I32( at ), I32( at + LeashSecond )];
			}
			if ( section?.Known == "DroneSupportModel" )
			{
				if ( section.End - section.Body != (long)DronesSize * section.Count ) throw new InvalidDataException( "DroneSupportModel isn't laid out as expected." );
				int at = section.Body + DronesSize * (id - section.First);
				return [.. Enumerable.Repeat( I32( at ), I32( at + DronesCount ) )];
			}
			return [];
		}

		// Where in a leash its three kinds of beast are, and what follows a beast's numbers: the name of its picture.
		const int LeashPets = 231, PetSize = 59;

		/// <summary>
		/// How strong the beasts of a leash are: those of the kinds it has, in their order.
		/// </summary>
		Pet[] Pets( Section section, int id )
		{
			try
			{
				int leash = section.Body + LeashSize * (id - section.First);
				var pets = new List<Pet>();
				for ( int kind = 0; kind < 3; kind++ )
				{
					int pet = I32( leash + LeashPets + kind * 4 );
					if ( Holding( pet ) is not { Known: "BeastHandlerPetModel" } held ) continue;
					// How far along and which kind, how strong and how strong at most, then what that adds.
					var (tier, read) = Uneven( held, pet, 0, ( ref int at ) =>
					{
						var one = (I32( at ), new Pet( I32( at + 4 ), I32( at + 14 ), I32( at + 18 ), F32( at + 23 ), I32( at + 27 ), I32( at + 31 ) ));
						at += PetSize;
						Text( ref at, false );
						return one;
					} );
					if ( tier > 0 ) pets.Add( read );
				}
				return [.. pets.OrderBy( p => p.Path )];
			}
			catch ( InvalidDataException e )
			{
				complaints.Add( e.Message );
				return null;
			}
		}

		// How what goes round the middle of the map does: its speed, then a flag.
		const int CircledSize = 5;

		// A falcon's swoop, after a byte for the class it derives from, and where in it are how near it comes to
		// what it goes for, how long it waits between swoops, and the damage it does as it lands on a bloon. Its
		// speed is at the start. Then the damage it goes on doing to a bloon it holds, and how often.
		const int SwoopBase = 1, SwoopSize = 217, SwoopNear = 16, SwoopWait = 20, SwoopDamage = 28, SwoopHeld = 32, SwoopHurts = 40;
		// Where in it is how much more of its grab a lead, a ceramic, a MOAB, a BFB, a ZOMG and a DDT take, and how
		// far round where it lands and how much it grabs.
		const int SwoopCosts = 114, SwoopGrabs = 205, SwoopTakes = 209;

		/// <summary>
		/// How a falcon attacks, which has no weapon: it flies at a bloon no further from its handler than its
		/// attack reaches, hurts it as it lands on it, and holds it still, hurting it again and again, until it
		/// swoops next.
		/// </summary>
		(Flight Flies, Attack Strikes)? Swoops( int id )
		{
			var section = Holding( id );
			if ( section?.Known != "AttackAirUnitModel" ) return null;
			int at = section.Body + AttackSize * (id - section.First);
			foreach ( int behaviour in Objects( I32( at + 4 ) ) )
			{
				if ( Holding( behaviour ) is not { Known: "GyrfalconPatternModel" } pattern ) continue;
				int own = Fields( pattern, behaviour, SwoopBase, SwoopSize );
				// It takes hold of as many of the bloons round where it lands as it can grab, the heavier taking more of that.
				string[] heavy = ["Lead", "Ceramic", "Moab", "Bfb", "Zomg", "Ddt"];
				var talons = new Projectile
				{
					Id = "Talons", Display = "", Pierce = Math.Max( I32( own + SwoopTakes ), 1 ), Radius = MathF.Max( F32( own + SwoopGrabs ), 0 ), Instant = true, Carries = true, WearsTargetOnly = true,
					Costs = [.. heavy.Select( ( tag, i ) => (tag, I32( own + SwoopCosts + 4 * i )) ).Where( c => c.Item2 > 0 )]
				};
				int damage = I32( own + SwoopDamage );
				ReadBehaviour( talons, Holding( damage ), damage, 0 );
				if ( !talons.Damages ) return null;
				var grip = new Projectile();
				int held = I32( own + SwoopHeld );
				ReadBehaviour( grip, Holding( held ), held, 0 );
				float wait = F32( own + SwoopWait ), every = F32( own + SwoopHurts );
				if ( grip.Damages && every > 0 )
				{
					(talons.SlowTo, talons.SlowFor) = (0, wait);
					(talons.WearDamage, talons.WearEvery, talons.WearFor) = (grip.Damage, every, wait);
				}
				return (new( true, F32( own ), 0, F32( at + 8 ) ), new( F32( own + SwoopNear ), [new( F32( own + SwoopWait ), Emission.One, talons, null, [] )], true ));
			}
			return null;
		}

		// A spirit's movement, and where in it is the fastest it goes. How far it goes from its tower is at the start.
		const int RoamSize = 72, RoamSpeed = 28;

		/// <summary>
		/// How a spirit moves: to what it attacks, no further from its tower than it is let.
		/// </summary>
		Flight Roams( Section section, int id )
		{
			if ( section.End - section.Body != (long)RoamSize * section.Count ) throw new InvalidDataException( "SpiritTowerMovementModel isn't laid out as expected." );
			int at = section.Body + RoamSize * (id - section.First);
			return new( true, F32( at + RoamSpeed ), 0, F32( at ) );
		}

		/// <summary>
		/// How an aircraft moves, from the behaviours it holds: a plane's path or a helicopter's movement.
		/// </summary>
		Flight Flies( int behaviours )
		{
			foreach ( int behaviour in Objects( behaviours ) )
			{
				var section = Holding( behaviour );
				if ( section?.Known == "HeliMovementModel" )
				{
					if ( section.End - section.Body != (long)HeliSize * section.Count ) throw new InvalidDataException( "HeliMovementModel isn't laid out as expected." );
					int at = section.Body + HeliSize * (behaviour - section.First);
					// A helicopter goes right to where it is going: within this far it only strafes, side to side.
					return new( true, F32( at ), 0, Strafe: F32( at + HeliStrafe ) );
				}
				// Slowest and fastest, the turn it slows for, its slowest and fastest turns, how fast it speeds up and slows,
				// how far it tips, whether it keeps within its tower's reach, then how it charges and speeds up on pops.
				if ( section?.Known == "HoverMovementModel" )
				{
					var hover = Row( section, behaviour, "ffffffffb" + "ffffffffffff" );
					return new( true, (float)hover[1], 0, (bool)hover[8] ? -1 : 0 );
				}
				if ( section?.Known != "PathMovementModel" ) continue;
				if ( paths is null )
				{
					var all = new Dictionary<int, float>();
					int at = section.Body;
					for ( int i = 0; i < section.Count; i++ )
					{
						all[section.First + i] = F32( at );
						at += PathSize;
						Text( ref at, true );
					}
					if ( at != section.End ) throw new InvalidDataException( "PathMovementModel isn't laid out as expected." );
					paths = all;
				}
				return new( false, paths.GetValueOrDefault( behaviour ), 0 );
			}
			return null;
		}

		/// <summary>
		/// The model of what a tower flies. These hold the model's name, so they aren't all the same size.
		/// </summary>
		string Aircraft( Section section, int id )
		{
			if ( aircraft is null )
			{
				var all = new Dictionary<int, string>();
				int at = section.Body;
				for ( int i = 0; i < section.Count; i++ )
				{
					flown[section.First + i] = I32( at );
					at += 4;
					all[section.First + i] = Text( ref at, false );
					at += 18;
				}
				if ( at != section.End ) throw new InvalidDataException( "AirUnitModel isn't laid out as expected." );
				aircraft = all;
			}
			return aircraft.GetValueOrDefault( id );
		}

		// An attack's own fields, and those an aircraft's attack adds to them.
		const int AttackSize = 42, AirAttackSize = 4;

		/// <summary>
		/// Where an attack stands from the middle of its tower, in the game's units: right, ahead and up.
		/// Its fields after its weapons, behaviours and range: what picks its targets, then these.
		/// </summary>
		Vector3 AttackOffset( int id )
		{
			var section = Holding( id );
			if ( section?.Known is not ("AttackModel" or "AttackAirUnitModel") ) return Vector3.Zero;
			int at = section.Body + AttackSize * (id - section.First);
			var off = new Vector3( F32( at + 16 ), F32( at + 20 ), F32( at + 24 ) );
			return float.IsFinite( off.x + off.y + off.z ) ? off : Vector3.Zero;
		}

		/// <summary>
		/// The model an attack turns to aim, if it has one of its own apart from its tower's.
		/// </summary>
		string Aims( int id )
		{
			var section = Holding( id );
			if ( section?.Known is not ("AttackModel" or "AttackAirUnitModel") ) return null;
			foreach ( int behaviour in Objects( I32( section.Body + AttackSize * (id - section.First) + 4 ) ) )
			{
				if ( Holding( behaviour ) is { Known: "DisplayModel" } display && Shown( display, behaviour ) is { Length: > 0 } shown ) return shown;
			}
			return null;
		}

		Attack ReadAttack( int id )
		{
			var section = Holding( id );
			int at;
			if ( section?.Known == "AttackModel" ) at = Fields( section, id, 0, AttackSize );
			else if ( section?.Known == "AttackAirUnitModel" ) at = section.Body + AttackSize * (id - section.First);
			else return null;
			if ( section.End - section.Body != (long)(AttackSize + (section.Known == "AttackModel" ? 0 : AirAttackSize)) * section.Count ) throw new InvalidDataException( $"{section.Known} isn't laid out as expected." );

			float range = F32( at + 8 );
			bool seesCamo = true;
			var aims = new List<BloonFilter>();
			Effect? meanwhile = null, ending = null;
			float lingers = 0;
			float? turned = null;
			PointAim aimPoint = null;
			(float, float, float, float)? spotted = null;
			bool closest = false;
			(float, float, bool)? sector = null;
			bool passesFrozen = false;
			float nearest = 0;
			bool pursues = false, passesMarked = false;
			string leavesTo = null;
			float offTrack = 0;
			Effect? onParent = null;
			foreach ( int behaviour in Objects( I32( at + 4 ) ) )
			{
				// The effect, the one shown as it ends, and whether not while its tower is hidden.
				if ( Holding( behaviour ) is { Known: "CreateEffectOnParentOnAttackModel" } parental && Row( parental, behaviour, "oob" ) is var parent )
					onParent = EffectOf( (int)parent[0] );
				// Whether it is on a sub-tower; then how near and how far, how wide a spot, its square, whether it can be
				// picked, how far apart, whether it leaves the tower's place out, the ground it looks for (by name), two flags,
				// how near the track it would rather be, and the towers it is for (by name).
				// Whether it is on a sub-tower; then whether it can be picked, how far off the track's middle it aims,
				// and whether only the paths with bloons on them.
				if ( Holding( behaviour ) is { Known: "TargetTrackModel" } tracked && Row( tracked, behaviour, "b|bfb" ) is var track )
					offTrack = (float)track[2];
				// How far round it looks, a flag and how far off the track: it lays on the track where it comes nearest.
				if ( Holding( behaviour ) is { Known: "CloseTargetTrackModel" } ) closest = true;
				// How near is too near.
				if ( Holding( behaviour ) is { Known: "AttackMinimumRangeModel" } minimum ) nearest = (float)Row( minimum, behaviour, "f" )[0];
				if ( Holding( behaviour ) is { Known: "PursuitSettingModel" } ) pursues = true;
				if ( Holding( behaviour ) is { Known: "RandomPositionModel" } spots && Row( spots, behaviour, RandomPositionLayout ) is var spot )
					spotted = ((float)spot[1], (float)spot[2], (float)spot[11], (float)spot[6]);
				if ( Holding( behaviour ) is { Known: "AttackFilterModel" } filter )
				{
					if ( HidesCamo( I32( Fields( filter, behaviour, 0, 4 ) ) ) ) seesCamo = false;
					aims.AddRange( FiltersOf( Objects( I32( Fields( filter, behaviour, 0, 4 ) ) ) ) );
					// How wide, how far round, and whether round the map.
					foreach ( int each in Objects( I32( Fields( filter, behaviour, 0, 4 ) ) ) )
						if ( Holding( each ) is { Known: "FilterTargetAngleModel" } angle && Row( angle, each, "ffb" ) is var slice && (float)slice[0] is > 0 and < 360 )
							sector = ((float)slice[0], (float)slice[1], (bool)slice[2]);
						else if ( Holding( each ) is { Known: "FilterFrozenBloonsModel" } ) passesFrozen = true;
						else if ( Holding( each ) is { Known: "FilterMutatedTargetModel" } mutated && Row( mutated, each, "zob" ) is var by && !(bool)by[2]
							&& (Strings( (int)by[1] ) is { Length: > 0 } ids ? ids : [(string)by[0] ?? ""]).Contains( "DesperadoMark" ) ) passesMarked = true;
						// The attack whose having a target holds this one back.
						else if ( Holding( each ) is { Known: "FilterIfAttackHasTargetModel" } other ) leavesTo = (string)Row( other, each, "z" )[0];
				}
				// Whether the tower turns to what it attacks, and how far round past it: a ship turns its side to it.
				if ( Holding( behaviour ) is { Known: "RotateToTargetModel" } rotates && Row( rotates, behaviour, "bbbibbb" ) is var rotation && (bool)rotation[4] ) turned = (int)rotation[3];
				if ( Holding( behaviour ) is { Known: "RotateToPointerModel" } ) turned = 0;
				// What fires at a spot the player picks, not at a bloon.
				if ( Holding( behaviour ) is { Known: "TargetSelectedPointModel" } picked && Row( picked, behaviour, "b|bsfzbbsbobbf" ) is var point )
					aimPoint = new( (string)point[2], (float)point[3], (bool)point[5], (bool)point[6] );
				// How long until it is over, what is shown meanwhile and what as it ends.
				if ( Holding( behaviour ) is { Known: "CreateEffectWhileAttackingModel" } during && meanwhile is null )
				{
					meanwhile = EffectOf( I32( Fields( during, behaviour, 0, 12 ) + 4 ) );
					ending = EffectOf( I32( Fields( during, behaviour, 0, 12 ) + 8 ) );
					lingers = F32( Fields( during, behaviour, 0, 12 ) );
				}
			}

			var weapons = new List<Weapon>();
			// Each weapon's place among the attack's own, and the place of the one each fires after it.
			var places = new List<int>();
			int place = -1;
			foreach ( int weapon in Objects( I32( at ) ) )
			{
				place++;
				var (emission, projectile, rate, behaviours, eject) = WeaponFields( weapon );
				// A weapon that stands in for another, firing from its side of the tower when the target is there, isn't one more weapon.
				bool standsIn = Array.Exists( Objects( behaviours ), b => Holding( b ) is { Known: "FireWhenAlternateWeaponIsReadyModel" } other && Fields( other, b, 0, 4 ) > 0 );
				if ( !(rate > 0) || ReadProjectile( projectile, 0 ) is not { } thrown || !thrown.Useful ) continue;
				var let = ReadEmission( emission, out bool instant );
				if ( instant ) thrown.Instant = true;
				Effect? fired = null;
				string[] sounds = [];
				int perRound = 0;
				float spin = 0;
				var alternates = new List<Alternate>();
				Effect? second = null;
				(int From, int To, bool Random)? cycle = null;
				bool aloft = false;
				(string, int)? limit = null;
				bool overTrack = false;
				(float Every, int Count)? bursts = null;
				int aircraftState = -1, alsoFires = -1;
				(int States, int From)? turns = null;
				foreach ( int behaviour in Objects( behaviours ) )
				{
					var held = Holding( behaviour );
					if ( held?.Known == "FireFromAirUnitModel" ) aloft = true;
					// It lets go only while its aircraft is over the track.
					if ( held?.Known == "CheckAirUnitOverTrackModel" ) overTrack = true;
					// What it may have out at once: the projectile's name, how many, a wait in frames and two flags.
					if ( held?.Known == "LimitProjectileModel" && Row( held, behaviour, "ziibb" ) is var most && most[0] is string { Length: > 0 } limited ) limit = (limited, (int)most[1]);
					// The weapon of the attack that stands in for it.
					if ( held?.Known == "FireAlternateWeaponModel" ) alsoFires = (int)Row( held, behaviour, "i" )[0];
					// The state its aircraft plays as it fires.
					if ( held?.Known == "AnimateAirUnitOnFireModel" ) aircraftState = (int)Row( held, behaviour, "i" )[0];
					// How long between shots, the same in frames, how many shots a burst, and whether the clip empties.
					if ( held?.Known == "BurstWeaponBehaviorModel" && Row( held, behaviour, "fiib" ) is var burst ) bursts = ((float)burst[0], (int)burst[2]);
					try
					{
						if ( held?.Known == "EmissionsPerRoundFilterModel" ) perRound = I32( Fields( held, behaviour, 0, 4 ) );
						if ( held?.Known == "SpinModel" ) spin = F32( Fields( held, behaviour, 0, 4 ) );
						if ( held?.Known == "EjectEffectModel" ) fired ??= EffectOf( I32( Fields( held, behaviour, 0, 16 ) ) );
						// The projectile, how it is let go, on every how many throws, the animation it is thrown with
						// and its priority.
						else if ( held?.Known == "CycleAnimationModel" )
						{
							var row = Row( held, behaviour, CycleLayout );
							cycle = ((int)row[0], (int)row[1], (bool)row[3]);
						}
						// How many states it goes between, from which one past its own: two hands taking turns.
						else if ( held?.Known == "AlternateAnimationModel" )
						{
							var row = Row( held, behaviour, "ii" );
							turns = ((int)row[0], (int)row[1]);
						}
						else if ( held?.Known == "AlternateProjectileModel" )
						{
							var row = Row( held, behaviour, AlternateLayout );
							if ( (int)row[2] > 0 && ReadProjectile( (int)row[0], 0 ) is { Useful: true } other )
							{
								var how = ReadEmission( (int)row[1], out bool now );
								if ( now ) other.Instant = true;
								alternates.Add( new( other, how, (int)row[2], (int)row[4] ) { Animation = (int)row[3] } );
							}
						}
						// An eject effect's fields, then the second effect shown by turns with the first.
						else if ( held?.Known == "AlternatingEjectEffectModel" )
						{
							var row = Row( held, behaviour, AlternatingEjectLayout );
							fired ??= EffectOf( (int)row[0] );
							second ??= EffectOf( (int)row[^2] );
						}
						// The beam a line is drawn as, when the line has none of its own: its picture, how long that is in
						// the game's units, the effects at its end and its start, then flags.
						else if ( held?.Known == "LineEffectModel" && let.Kind == Emit.Line && let.Beam is null )
						{
							int line = Fields( held, behaviour, 0, 32 );
							if ( AssetPath( I32( line ) ) is { Length: > 0 } beam )
								let = let with { Beam = beam, BeamLength = F32( line + 4 ), BeamFor = rate, AtEnd = let.AtEnd ?? EffectOf( I32( line + 8 ) ), AtStart = let.AtStart ?? EffectOf( I32( line + 12 ) ) };
						}
						// Five sounds, five more for another kind of projectile, and which kinds those are.
						else if ( held?.Known == "CreateSoundOnProjectileCreatedModel" && sounds.Length == 0 ) sounds = SoundsAt( Uneven( held, behaviour, 0, ( ref int next ) =>
						{
							int start = next;
							next += 40;
							for ( int i = 0; i < 3; i++ ) Text( ref next, true );
							return start;
						} ), 5 );
					}
					catch ( InvalidDataException e )
					{
						complaints.Add( e.Message );
					}
				}
				if ( bursts is null && let.OverTime is { } overTime ) bursts = (overTime.Every, overTime.Count);
				weapons.Add( new( rate, let, thrown, fired, sounds ) { PerRound = perRound, Eject = eject, Spin = spin, Alternates = [.. alternates.OrderByDescending( a => a.Priority )], SecondFired = second, Animation = weaponAnimations.GetValueOrDefault( weapon, -1 ), Cycle = cycle ?? Taking( turns, weaponAnimations.GetValueOrDefault( weapon, -1 ) ), FromAircraft = aloft, OverTrack = overTrack, Limit = limit, Burst = bursts, AircraftState = aircraftState, AlsoFires = alsoFires, Follows = standsIn } );
				places.Add( place );
			}
			// A weapon with another to stand in for it has that one fire instead, from its own side, when the target is there.
			for ( int i = 0; i < weapons.Count; i++ )
			{
				int other = weapons[i].AlsoFires >= 0 ? places.IndexOf( weapons[i].AlsoFires ) : -1;
				if ( other >= 0 && other != i && weapons[other].Follows ) weapons[i] = weapons[i] with { Then = weapons[other] };
			}
			return weapons.Count == 0 || !(range > 0) ? null : new( range, [.. weapons], seesCamo ) { While = meanwhile, WhileEnds = ending, WhileFor = lingers, Filters = [.. aims], Turned = turned, Places = spotted, ClosestTrack = closest, Sector = sector, PassesFrozen = passesFrozen, Nearest = nearest, LeavesTo = leavesTo, Pursues = pursues, PassesMarked = passesMarked, Name = section.Names?[id - section.First], OffTrack = offTrack, OnParent = onParent, Point = aimPoint };
		}

		// AlternateProjectileModel: projectile, emission, interval, animation, priority. AlternatingEjectEffectModel:
		// an EjectEffectModel's effect, lifespan, fullscreen and four flags, then the second asset (a byte when empty), effect and lifespan.
		// CycleAnimationModel: the first and last animation state it goes through, how it loops (by name), and whether at random.
		const string RandomPositionLayout = "b|ffffbfbzbbfz";
		const string AlternateLayout = "ooiii", AlternatingEjectLayout = "ofibbbb|yof", CycleLayout = "iizb";

		readonly Dictionary<int, object[][]> decoded = [];

		/// <summary>
		/// One object of a section read by its layout (see <see cref="Decode"/>); the section is read whole, once.
		/// </summary>
		object[] Row( Section section, int id, string layout )
		{
			if ( !decoded.TryGetValue( section.First, out var rows ) ) decoded[section.First] = rows = Decode( section, layout );
			return rows[id - section.First];
		}

		/// <summary>
		/// The rules among a list of filters for which bloons can be touched by their tags, or for being blimps.
		/// </summary>
		BloonFilter[] FiltersOf( IEnumerable<int> filters )
		{
			var rules = new List<BloonFilter>();
			foreach ( int filter in filters )
			{
				var section = Holding( filter );
				switch ( section?.Known )
				{
					// A tag, and the support that turns the filter off, which nothing here gives.
					case "FilterOutTagModel":
						if ( Row( section, filter, "zo" )[0] is string tag ) rules.Add( new( BloonFilter.WithoutTag, [tag], false ) );
						break;
					// Tags, and whether those with them are the ones left out.
					case "FilterWithTagsModel":
					{
						var row = Row( section, filter, "ob" );
						if ( Strings( (int)row[0] ) is { Length: > 0 } tags ) rules.Add( new( BloonFilter.WithTags, tags, (bool)row[1] ) );
						break;
					}
					// A single tag: whether it is a blimp's, a camo's, a regrow's or a fortified's, the tag, and, as above,
					// whether those with it are the ones left out. An anti-blimp missile goes only for blimps.
					case "FilterWithTagModel":
					{
						var row = Row( section, filter, "bbbbzbb" );
						if ( row[4] is string { Length: > 0 } only ) rules.Add( new( BloonFilter.WithTags, [only], (bool)row[5] ) );
						break;
					}
					case "FilterMoabModel":
						rules.Add( new( BloonFilter.Blimps, [], (bool)Row( section, filter, "b" )[0] ) );
						break;
				}
			}
			return [.. rules];
		}

		/// <summary>
		/// Whether a list of filters keeps camo bloons from being seen.
		/// </summary>
		bool HidesCamo( int filters )
		{
			foreach ( int filter in Objects( filters ) )
			{
				var section = Holding( filter );
				if ( section?.Known == "FilterInvisibleModel" && data[Fields( section, filter, 0, 2 )] != 0 ) return true;
				// A submarine sees camo bloons only where another tower does.
				if ( section?.Known == "FilterInvisibleSubIntelModel" ) return true;
			}
			return false;
		}

		Dictionary<int, (int Emission, int Projectile, float Rate, int Behaviours, Vector3 Eject)> weaponFields;

		(int Emission, int Projectile, float Rate, int Behaviours, Vector3 Eject) WeaponFields( int id )
		{
			if ( weaponFields is null )
			{
				var section = Class( "WeaponModel" );
				var all = new Dictionary<int, (int, int, float, int, Vector3)>();
				int at = section.Body;
				for ( int i = 0; i < section.Count; i++ )
				{
					all[section.First + i] = (I32( at + 8 ), I32( at + 24 ), F32( at + 34 ), I32( at + 30 ), new Vector3( F32( at + 12 ), F32( at + 16 ), F32( at + 20 ) ));
					weaponAnimations[section.First + i] = I32( at );
					at += 47;
					Text( ref at, true );
				}
				if ( at != section.End ) throw new InvalidDataException( "WeaponModel isn't laid out as expected." );
				weaponFields = all;
			}
			return weaponFields.TryGetValue( id, out var weapon ) ? weapon : throw new InvalidDataException( "A weapon is missing." );
		}

		// The animation state each weapon plays as it attacks: its place in the tower's animation controller.
		readonly Dictionary<int, int> weaponAnimations = [];

		// States taken in turn from one past the weapon's own, as a cycle through them.
		static (int From, int To, bool Random)? Taking( (int States, int From)? turns, int animation ) =>
			turns is { States: > 1 } taken && animation > 0 ? (animation + taken.From, animation + taken.From + taken.States - 1, false) : null;

		Dictionary<int, (string Display, string Id, float Pierce, float Radius, int Behaviours, int Filters, bool Unchecked)> projectileFields;
		readonly Dictionary<int, Projectile> projectiles = [];

		// A projectile can make another, which can make another: never this many deep.
		const int Deepest = 6;

		Projectile ReadProjectile( int id, int depth )
		{
			if ( projectiles.TryGetValue( id, out var known ) ) return known;
			if ( depth > Deepest ) return null;
			if ( projectileFields is null )
			{
				var section = Class( "ProjectileModel" );
				var all = new Dictionary<int, (string, string, float, float, int, int, bool)>();
				int at = section.Body;
				for ( int i = 0; i < section.Count; i++ )
				{
					string display = Text( ref at, false );
					var name = Text( ref at, true );
					// ... and whether it touches no bloons on its way, doing what it does only through what it makes.
					all[section.First + i] = (display, name, F32( at + 4 ), F32( at + 28 ), I32( at + 19 ), I32( at + 15 ), data[at + 37] != 0);
					at += 44;
					Text( ref at, true );
					at += 5;
				}
				if ( at != section.End ) throw new InvalidDataException( "ProjectileModel isn't laid out as expected." );
				projectileFields = all;
			}
			if ( !projectileFields.TryGetValue( id, out var fields ) ) return null;

			var projectile = new Projectile { Id = fields.Id, Display = fields.Display, Pierce = fields.Pierce, Radius = fields.Radius, Unchecked = fields.Unchecked, SeesCamo = !HidesCamo( fields.Filters ), Filters = FiltersOf( Objects( fields.Filters ) ) };
			projectiles[id] = projectile;
			// How far to either side it touches, and whether that far is in.
			foreach ( int filter in Objects( fields.Filters ) )
				if ( Holding( filter ) is { Known: "FilterConeAngleModel" } cone ) projectile.Cone = (float)Row( cone, filter, "fb" )[0];
			foreach ( int behaviour in Objects( fields.Behaviours ) )
			{
				var section = Holding( behaviour );
				try
				{
					ReadBehaviour( projectile, section, behaviour, depth );
				}
				catch ( InvalidDataException e )
				{
					complaints.Add( e.Message );
				}
			}
			// An acid splash is over at once where it lands on bloons; one that misses them lies there as a pool, if any.
			if ( projectile.Pool is { } acid )
			{
				projectile.Missed = acid.MissLife > 0 ? projectile with { Age = acid.MissLife, Radius = acid.MissRadius, Pierce = acid.MissPierce, Pool = null, Missed = null } : null;
				projectile.Age = acid.HitLife;
			}
			return projectile;
		}

		// Every projectile behaviour starts with which pass of collisions it takes part in.
		const int Pass = 4;

		// What Psi's hold on a bloon is written in, after the passes and the overlays' names.
		const int PsiSize = 52;

		void ReadBehaviour( Projectile projectile, Section section, int id, int depth )
		{
			int at;
			switch ( section?.Known )
			{
				case "DamageModel":
					at = Fields( section, id, Pass, 21 );
					projectile.Damages = true;
					projectile.Damage = F32( at );
					projectile.CantPop = I32( at + 11 );
					break;
				case "DamageModifierForTagModel":
					if ( ReadBonus( section, id ) is { } bonus ) projectile.Bonuses = [.. projectile.Bonuses, bonus];
					break;
				// More damage to bloons of some kinds: the kind, the kinds, how many times as much, how much more, and a flag.
				// How many times as much, how much more, from how much cash, and what those that don't add up go by.
				case "DamageModifierForCashAmountModel":
				{
					var row = Row( section, id, "i|fffz" );
					projectile.ForCash = [.. projectile.ForCash, ((float)row[1], (float)row[2], (float)row[3], (string)row[4] ?? "")];
					break;
				}
				case "DamageModifierForBloonTypeModel":
				{
					var row = Row( section, id, "i|zoffb" );
					var kinds = Strings( (int)row[2] ) is { Length: > 0 } listed ? listed : row[1] is string { Length: > 0 } single ? [single] : [];
					if ( kinds.Length > 0 ) projectile.Bonuses = [.. projectile.Bonuses, new Bonus( kinds, false, (float)row[3], (float)row[4], Kinds: true )];
					break;
				}
				case "DamageModifierWrathModel":
				{
					// The bloons' strength on the field for each step, what a step adds, and the most it adds.
					var wrath = Row( section, id, "i|iii" );
					if ( (int)wrath[1] > 0 ) projectile.Wrath = ((int)wrath[1], (int)wrath[2], (int)wrath[3]);
					break;
				}
				case "CreateTowerModel":
					if ( Builds( I32( Fields( section, id, Pass, BuildSize ) ) ) is { } one ) projectile.Builds = [one];
					break;
				case "CreateTypedTowerModel":
					// Four towers, for four kinds of bloon, then a model for each.
					projectile.Builds = [.. Uneven( section, id, Pass, ( ref int next ) =>
					{
						int[] kinds = [I32( next ), I32( next + 4 ), I32( next + 8 ), I32( next + 12 )];
						next += 16;
						for ( int i = 0; i < 4; i++ ) Text( ref next, false );
						return kinds;
					} ).Select( Builds ).Where( t => t is not null )];
					break;
				case "TravelStraitModel":
					at = Fields( section, id, Pass, 8 );
					projectile.Speed = F32( at );
					projectile.Lifespan = F32( at + 4 );
					break;
				// What flies straight out as far as somewhere between two lengths, at its speed: a cluster bomb's bomblets.
				case "RandomRangeTravelStraitModel":
				{
					var flies = Row( section, id, "i|fff" );
					projectile.Speed = (float)flies[3];
					projectile.Flies = ((float)flies[1], (float)flies[2]);
					break;
				}
				// Whether it then forgets the bloons it has hit, and whether it turns to face its new way.
				case "ProjectileBlockerCollisionReboundModel":
					projectile.Rebounds = true;
					projectile.HitsAgain = data[Fields( section, id, Pass, 2 )] != 0;
					break;
				// Whether it turns to face its new way, and whether it then forgets the bloons it has hit.
				case "ZeroRotationModel":
					projectile.Unturned = true;
					break;
				// How fast bloons and blimps go round, for how long, how far out, how much further for a bigger
				// bloon, how long until again, then the damage it counts and the most, and its mutator.
				// The tags of what it leaves, a list of them made from that, whether it makes scrap, how much a
				// layer, and whether it gives scrap as it hurts.
				case "AddToScrapperModel":
				{
					var row = Row( section, id, "i|zbib" );
					projectile.SucksBut = ((string)row[1] ?? "").Split( ',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries );
					break;
				}
				case "TranceBloonModel":
				{
					int trance = Fields( section, id, Pass, 32 );
					projectile.Trance = new( F32( trance ), F32( trance + 4 ), F32( trance + 8 ), F32( trance + 12 ), F32( trance + 20 ) );
					break;
				}
				case "MapBorderReboundModel":
					projectile.KeepsToMap = true;
					projectile.HitsAgainOffEdge = data[Fields( section, id, Pass, 2 ) + 1] != 0;
					break;
				// How big it is through its flight, as a list and as a curve.
				case "ScaleProjectileModel":
					projectile.Scales = Floats( I32( Fields( section, id, Pass, 8 ) ) ) ?? [];
					break;
				// The size it starts at, the most it grows to and how much a second, then what it does when grown.
				case "ScaleProjectileOverTimeModel":
					at = Fields( section, id, Pass, 28 );
					(projectile.GrowFrom, projectile.GrowTo, projectile.GrowBy) = (F32( at ), F32( at + 4 ), F32( at + 8 ));
					break;
				case "ProjectileCreateEffectOnEmitModel":
					projectile.Emitted = EffectOf( I32( Fields( section, id, Pass, 4 ) ) );
					break;
				case "AgeModel":
					projectile.Age = F32( Fields( section, id, Pass, 13 ) + 5 );
					break;
				// How much of the bloons' worth it takes and how many times that it pays, what it leaves once full and how
				// that comes, the animation states open and shut, how long it takes to shut, an effect, two sounds and a flag.
				case "EatBloonModel":
				{
					var eat = Row( section, id, "i|ffooiifooob" );
					projectile.Eats = ((float)eat[1], (float)eat[2], ReadProjectile( (int)eat[3], depth + 1 ), (float)eat[7]);
					break;
				}
				// It goes when the tower that threw it does.
				case "DestroyProjectileIfTowerDestroyedModel":
					projectile.GoesWithTower = true;
					break;
				// The bloon it turns what it touches into: the Bloon Master Alchemist's shrink potion makes them red.
				case "MorphBloonModel":
					projectile.MorphsTo = Row( section, id, "i|z" )[1] as string;
					break;
				// How long an acid splash lasts if it lands on bloons, and if it misses: how long, how wide and with what pierce.
				case "AcidPoolModel":
				{
					var pool = Row( section, id, "i|ffff" );
					projectile.Pool = ((float)pool[1], (float)pool[2], (float)pool[3], (float)pool[4]);
					break;
				}
				// The least and the most it is worth, which are the same, among how it is shared out.
				case "CashModel":
					projectile.Cash = F32( Fields( section, id, Pass, 26 ) );
					break;
				// How near it is picked up from, and how long after it lands.
				case "PickupModel":
					projectile.Collects = F32( Fields( section, id, Pass, 9 ) );
					break;
				// A brew for a tower: how many throws it lasts, the towers it isn't for, its name, how long it
				// lasts, how much more damage and how many more bloons, the shares faster and further, a time
				// and three lists, then a picture and four names.
				case "AddBerserkerBrewToProjectileModel":
					(projectile.Brew, projectile.BrewFor) = Uneven( section, id, Pass, ( ref int next ) =>
					{
						next += 4;
						Text( ref next, true );
						string name = Text( ref next, true );
						var brew = (new Buff( name ?? section.Known, -1, false, null, F32( next + 16 ), 0, 1 - F32( next + 12 ), F32( next + 8 ), false, F32( next + 4 ) ), MathF.Max( F32( next ), 0 ));
						next += 36;
						Text( ref next, false );
						Text( ref next, true );
						Text( ref next, true );
						Text( ref next, true );
						next += 4;
						return brew;
					} );
					break;
				// A mixture for a tower, with which it pops lead: its name, how many throws it lasts, three
				// lists, a picture, the towers it isn't for and two names.
				case "AddAcidicMixtureToProjectileModel":
					projectile.Brew = Uneven( section, id, Pass, ( ref int next ) =>
					{
						string name = Text( ref next, true );
						next += 16;
						Text( ref next, false );
						Text( ref next, true );
						Text( ref next, true );
						Text( ref next, true );
						return new Buff( name ?? section.Known, -1, false, null, 0, 0, 1, 0, false, 0, true );
					} );
					break;
				case "CreateSoundOnPickupModel":
					Sounds( projectile, When.Spent, SoundsAt( Fields( section, id, Pass, 4 ), 1 ) );
					break;
				case "InstantModel":
					Fields( section, id, Pass, 3 );
					projectile.Instant = true;
					break;
				case "ArriveAtTargetModel":
					projectile.Lobbed = true;
					at = Fields( section, id, Pass, 30 );
					projectile.LobTime = F32( at );
					projectile.LobSpeed = F32( at + 10 );
					break;
				case "DisplayModel":
					// What it looks like, where the projectile itself doesn't say.
					if ( string.IsNullOrEmpty( projectile.Display ) && Shown( section, id ) is { Length: > 0 } shown ) projectile.Display = shown;
					break;
				// How far it looks for the next bloon and how near it may be, how many times, a wait, how it
				// picks (by name, and a flag) and whether it is spent when there is none.
				case "RetargetOnContactModel":
				{
					var row = Row( section, id, "i|ffifsbb" );
					projectile.Ricochets = ((float)row[1], (float)row[2], (int)row[3], (bool)row[7]);
					break;
				}
				// What it lets go and how, every so many frames, whether only at a bloon, how far it reaches, how it picks (by name, and a flag),
				// whether the tower's rate speeds it, whether it goes by the weapon's rate, whether only once, an effect.
				case "CreateProjectileOnIntervalModel":
				{
					var row = Row( section, id, "i|ooibfsbbbbo" );
					if ( depth < Deepest && ReadProjectile( (int)row[1], depth + 1 ) is { Useful: true } pulsed )
						projectile.Pulses = (pulsed, ReadEmission( (int)row[2], out _ ), (int)row[3] / 60f, (bool)row[4], (float)row[5], (bool)row[10]);
					break;
				}
				// What it shows as it is made, how long, and whether at the tower instead: cash or lives coming in.
				case "CreateTextEffectModel":
				{
					var row = Row( section, id, "i|sfb" );
					if ( row[1] is string { Length: > 0 } asset ) projectile.Pops = (new Effect( asset, (float)row[2], 1 ), (bool)row[3]);
					break;
				}
				// How high it is drawn through its flight, as a list and as a curve.
				case "HeightOffsetProjectileModel":
					projectile.Heights = Floats( (int)Row( section, id, "i|oo" )[1] ) ?? [];
					break;
				// What it lets go from the bloon it hurts, how, and how long before it may again.
				case "EmitOnDamageModel":
				{
					var row = Row( section, id, "i|oof" );
					if ( depth < Deepest && ReadProjectile( (int)row[1], depth + 1 ) is { Useful: true } shrapnel )
						projectile.OnDamage = (shrapnel, ReadEmission( (int)row[2], out _ ), (float)row[3]);
					break;
				}
				// How often it forgets the bloons it has hit, so it can hit them again.
				case "ClearHitBloonsModel":
					projectile.Forgets = (float)Row( section, id, "i|f" )[1];
					break;
				// How often it gets its pierce back, and whether the tower's rate speeds that.
				case "RefreshPierceModel":
					projectile.Refreshes = (float)Row( section, id, "i|fb" )[1];
					break;
				// How old it is when it begins to fade out.
				case "FadeProjectileModel":
					projectile.FadesAt = (float)Row( section, id, "i|f" )[1];
					break;
				// How long it takes to fall from where it was let go to the ground: a plane's pineapple.
				case "FallToGroundModel":
					projectile.FallsFor = (float)Row( section, id, "i|fbf" )[1];
					break;
				// How fast it speeds up and to what, how fast its turning speeds up and to what, and whether it slows instead.
				case "AccelerateModel":
				{
					var row = Row( section, id, "i|ffffb" );
					projectile.Speeds = ((bool)row[5] ? -(float)row[1] : (float)row[1], (float)row[2]);
					break;
				}
				// Light, heavy and blimp shares, a name, how long and a count of frames.
				case "KnockbackModel":
				{
					var row = Row( section, id, "i|fffzf" );
					projectile.Knocks = ((float)row[3], (float)row[2], (float)row[1], (float)row[5]);
					break;
				}
				// The overlay, then the least and most far, the chance, whether blimps are blown, more for some tags,
				// those tags, how fast, which tags only, whether those are let or left, and a speed it keeps.
				case "WindModel":
				{
					var row = Row( section, id, "i|z|fffbfzofobf" );
					projectile.Blows = ((float)row[2], (float)row[3], (float)row[4], (bool)row[5]);
					if ( row[7] is string { Length: > 0 } tag ) (projectile.BlowsTag, projectile.BlowsShare) = (tag, (float)row[6]);
					projectile.BlowsOnly = Strings( (int)row[10] ) ?? [];
					projectile.BlowsOnlyThose = (bool)row[11];
					break;
				}
				// How far, the tag it shoves, a share for each blimp and whether only what it has hurt.
				case "PushBackModel":
				{
					var row = Row( section, id, "i|fzffffb" );
					projectile.Shoves = ((float)row[1], (float)row[3], (float)row[4], (float)row[5], (float)row[6]);
					projectile.ShovesOnlyBlimps = row[2] is "Moabs";
					break;
				}
				case "TravelStraitSlowdownModel":
					Sized( section, Pass + 8 + 21 );
					at = section.Body + Pass * section.Count + 8 * (id - section.First);
					projectile.Speed = F32( at );
					projectile.Lifespan = F32( at + 4 );
					break;
				case "TravelCurvyModel":
					Sized( section, Pass + 8 + 8 );
					at = section.Body + Pass * section.Count + 8 * (id - section.First);
					projectile.Speed = F32( at );
					projectile.Lifespan = F32( at + 4 );
					projectile.Homing = true;
					break;
				case "TravelAlongPathModel":
					// How fast and how long the path it follows is flown.
					at = Fields( section, id, Pass, 18 );
					projectile.Speed = F32( at + 6 );
					projectile.Lifespan = F32( at + 10 );
					break;
				case "AdoraTrackTargetModel":
					at = Fields( section, id, Pass, 29 );
					projectile.Homing = true;
					projectile.Speed = F32( at + 8 );
					projectile.Lifespan = F32( at + 25 );
					break;
				case "SilasTrackTargetModel":
					at = Fields( section, id, Pass, 33 );
					projectile.Homing = true;
					projectile.Speed = F32( at + 8 );
					projectile.Lifespan = F32( at + 16 );
					break;
				case "LightningModel":
					at = Fields( section, id, Pass, 17 );
					projectile.Instant = true;
					projectile.Jumps = I32( at );
					projectile.JumpRange = F32( at + 8 );
					break;
				case "CreateLightningEffectModel":
					at = Fields( section, id, Pass, 12 );
					projectile.BoltFor = F32( at );
					projectile.Bolts = Models( I32( at + 4 ) );
					projectile.BoltLengths = Floats( I32( at + 8 ) );
					break;
				case "SetSpriteFromPierceModel":
					// The models, then how they are gone through.
					projectile.Worn = Models( Uneven( section, id, Pass, ( ref int next ) =>
					{
						int models = I32( next );
						next += 4;
						Text( ref next, true );
						return models;
					} ) );
					break;
				case "CreateEffectOnContactModel":
					Shows( projectile, When.Contact, EffectOf( I32( Fields( section, id, Pass, 4 ) ) ) );
					break;
				case "CreateEffectOnExhaustFractionModel":
					Shows( projectile, When.Spent, EffectOf( I32( Fields( section, id, Pass, 21 ) + 17 ) ) );
					break;
				case "CreateEffectOnExhaustedModel":
					// Its effect, or else a prefab and a lifespan of its own.
					Shows( projectile, When.Spent, Uneven( section, id, Pass, ( ref int next ) =>
					{
						var effect = EffectOf( I32( next ) );
						next += 4;
						string asset = Text( ref next, false );
						effect ??= asset.Length > 0 ? new Effect( asset, F32( next ), 1 ) : null;
						next += 9;
						return effect;
					} ) );
					break;
				case "CreateEffectOnExpireModel":
					Shows( projectile, When.Spent, Uneven( section, id, Pass, ( ref int next ) =>
					{
						string asset = Text( ref next, false );
						var effect = EffectOf( I32( next + 9 ) ) ?? (asset.Length > 0 ? new Effect( asset, F32( next ), 1 ) : null);
						next += 14;
						return effect;
					} ) );
					break;
				case "CreateSoundOnProjectileCollisionModel":
					Sounds( projectile, When.Contact, SoundsAt( Fields( section, id, Pass, 20 ), 5 ) );
					break;
				case "CreateSoundOnProjectileExhaustModel":
					Sounds( projectile, When.Spent, SoundsAt( Fields( section, id, Pass, 20 ), 5 ) );
					break;
				case "CreateSoundOnProjectileExpireModel":
					Sounds( projectile, When.Spent, SoundsAt( Fields( section, id, Pass, 24 ), 5 ) );
					break;
				// How far it looks, flags, how far round it looks, flags, and how fast it turns, in degrees a second.
				case "TrackTargetModel":
				{
					int track = Fields( section, id, Pass, 18 );
					projectile.Homing = true;
					projectile.TurnRate = F32( track + 14 );
					break;
				}
				case "FollowPathModel":
					projectile.Returns = true;
					break;
				case "RotateModel":
					projectile.Spin = F32( Fields( section, id, Pass, 4 ) );
					break;
				case "ProjectileFilterModel":
					if ( HidesCamo( I32( Fields( section, id, Pass, 4 ) ) ) ) projectile.SeesCamo = false;
					// What leaves alone bloons that are frozen: what they are frozen by, all of them, and whether it is only those.
					foreach ( int each in Objects( I32( Fields( section, id, Pass, 4 ) ) ) )
						if ( Holding( each ) is { Known: "FilterMutatedTargetModel" } mutated && Row( mutated, each, "zob" ) is var by && !(bool)by[2]
							&& (Strings( (int)by[1] ) is { Length: > 0 } ids ? ids : [(string)by[0] ?? ""]).Any( m => m.StartsWith( "Ice" ) || m == "AbsoluteZero" ) )
							projectile.PassesFrozen = true;
					if ( Objects( I32( Fields( section, id, Pass, 4 ) ) ).Any( f => Holding( f )?.Known == "FilterFrozenBloonsModel" ) ) projectile.PassesFrozen = true;
					projectile.Filters = [.. projectile.Filters, .. FiltersOf( Objects( I32( Fields( section, id, Pass, 4 ) ) ) )];
					break;
				case "AddBehaviorToBloonModel":
				{
					// Its pass, its overlay, then its own: a name, through how many layers and for how long it
					// lasts, a filter and a list of them, what it gives the bloon, and the rest of its switches.
					var row = Row( section, id, "i|z|zifooobbbbibibofb" );
					int[] single = (int)row[5] > 0 ? [(int)row[5]] : [];
					var filters = FiltersOf( [.. single, .. Objects( (int)row[6] )] );
					foreach ( int given in Objects( (int)row[7] ) )
					{
						// What the bloon lets go when it pops while it has this: a projectile, how, and a pierce in place of its own.
						if ( Holding( given ) is { Known: "EmitOnPopModel" } emits && Row( emits, given, "oofb" ) is var emit && depth < Deepest && ReadProjectile( (int)emit[0], depth + 1 ) is { Useful: true } shards )
							projectile.OnPop = [.. projectile.OnPop, new( (float)row[4], shards with { Pierce = (float)emit[2] > 0 ? (float)emit[2] : shards.Pierce }, ReadEmission( (int)emit[1], out _ ), 0, null )];
						// Cash it gives when it pops while it has this: so much, and so many times what it is worth, with what is shown.
						if ( Holding( given ) is { Known: "GiveCashOnPopModel" } pays && Row( pays, given, "ffsfb" ) is var pay )
							projectile.OnPop = [.. projectile.OnPop, new( (float)row[4], null, null, (float)pay[1], pay[2] is string { Length: > 0 } cashShown ? new Effect( cashShown, (float)pay[3], 1 ) : null, (float)pay[0] )];
						// What the bloon carries while it has this: a projectile, and how it is let go.
						if ( Holding( given ) is { Known: "CarryProjectileModel" } carry && depth < Deepest && ReadProjectile( (int)Row( carry, given, "oo" )[0], depth + 1 ) is { } carried && carried.Damages )
							projectile.GivesCarry = (carried, (float)row[4]);
						// How many times as much the tower that marked it hurts it.
						if ( Holding( given ) is { Known: "DesperadoMarkModel" } mark ) projectile.MarksFor = ((float)Row( mark, given, "f" )[0], (float)row[4]);
						if ( Holding( given ) is not { Known: "DamageOverTimeModel" } dots ) continue;
						// Damage, how many at a time, what stops it (and stopped it at first), how often, what is
						// shown and for how long, whether it starts at once, whether that turns with the bloon,
						// a wait first, three switches of how it spreads, its bonuses, and whether it is fire.
						var dot = Row( dots, given, "fiiifsfbbfbbbob" );
						var bonuses = Objects( (int)dot[13] ).Select( b => Holding( b ) is { Known: "DamageModifierForTagModel" } bonus ? ReadBonus( bonus, b ) : null ).OfType<Bonus>().ToArray();
						Effect? sight = dot[5] is string { Length: > 0 } display ? new Effect( display, (float)dot[6], 1 ) : null;
						projectile.Dots = [.. projectile.Dots, new( (string)row[2] ?? "", (float)dot[0], (float)dot[4], (float)row[4], (int)dot[2], (int)row[3], (bool)dot[7], (float)dot[9], filters, (float)row[17], (bool)row[13], bonuses, sight, (string)row[1] )];
					}
					break;
				}
				case "CreateProjectileOnContactModel":
					Makes( projectile, When.Contact, Fields( section, id, Pass, 16 ), depth );
					break;
				case "CreateProjectileOnExhaustFractionModel":
				{
					// What it makes when so much of its pierce is used or of its life gone: whole is when it is spent.
					at = Fields( section, id, Pass, 19 );
					float pierced = F32( at + 8 ), lived = F32( at + 12 );
					bool midway = pierced < 1 || (lived >= 0 && lived < 1);
					Makes( projectile, midway ? When.Midway : When.Spent, at, depth, pierced, lived );
					break;
				}
					break;
				// The same, and then how far apart it makes them on its way: here it makes them where it ends.
				case "CreateDistanceProjectileOnExhaustFractionModel":
					Makes( projectile, When.Spent, Fields( section, id, Pass, 31 ), depth );
					break;
				case "CreateProjectileOnExpireModel":
					Makes( projectile, When.Spent, Fields( section, id, Pass, 10 ), depth );
					break;
				case "CreateProjectileOnExhaustPierceModel":
					if ( MadeOnPierce( section, id ) is { } made ) Makes( projectile, When.Contact, made, depth );
					break;
				case "PsiEffectModel":
				{
					// After the passes come the names of what is laid over the bloon, then what it does to it:
					// its damage and how often, and far on, the longest it keeps at one bloon.
					int own = section.Body + Pass * section.Count;
					for ( int i = 0; i < section.Count; i++ ) Text( ref own, true );
					if ( section.End - own != PsiSize * section.Count ) throw new InvalidDataException( "PsiEffectModel isn't laid out as expected." );
					own += PsiSize * (id - section.First);
					projectile.WearDamage = I32( own );
					projectile.WearEvery = F32( own + 4 );
					projectile.WearFor = F32( own + 44 );
					break;
				}
				case "SilasApplyRimeModel":
				{
					// Rime slows a bloon, and does the damage the projectile itself doesn't.
					var (rimeSlows, rimeDamage, rimeLasts) = Uneven( section, id, Pass, ( ref int next ) =>
					{
						float speed = F32( next );
						next += 20;
						Text( ref next, true );
						Text( ref next, true );
						next += 17;
						Text( ref next, true );
						int damages = I32( next + 5 );
						float lifespan = F32( next + 16 );
						next += 20;
						Text( ref next, true );
						next += 8;
						return (speed, damages, lifespan);
					} );
					if ( rimeDamage >= 0 && Holding( rimeDamage ) is { Known: "DamageModel" } hurts )
					{
						int at2 = Fields( hurts, rimeDamage, Pass, 21 );
						projectile.Damages = true;
						projectile.Damage = F32( at2 );
						projectile.CantPop = I32( at2 + 11 );
					}
					if ( !projectile.Freezes && rimeLasts > 0 ) (projectile.SlowTo, projectile.SlowFor) = (rimeSlows, rimeLasts);
					break;
				}
				case "FreezeModel":
					if ( Holds( section, id ) is var (frozenFor, _, blimps, frost) )
					{
						projectile.HoldOverlay = frost;
						projectile.SlowTo = 0;
						projectile.SlowFor = frozenFor;
						projectile.Freezes = true;
						projectile.SlowsBlimps = blimps;
					}
					break;
				case "SlowModel":
					if ( Holds( section, id ) is var (slowFor, slowTo, _, slows) && !projectile.Freezes )
					{
						projectile.HoldOverlay = slows;
						projectile.SlowTo = slowTo;
						projectile.SlowFor = slowFor;
					}
					break;
			}
		}

		static void Shows( Projectile projectile, When when, Effect? effect )
		{
			if ( effect is { } shown ) projectile.Effects.Add( new( when, shown ) );
		}

		static void Sounds( Projectile projectile, When when, string[] takes )
		{
			if ( takes.Length > 0 ) projectile.Sounds.Add( new( when, takes ) );
		}

		void Sized( Section section, int each )
		{
			if ( section.End - section.Body != (long)each * section.Count ) throw new InvalidDataException( $"{section.Known ?? section.Class} isn't laid out as expected." );
		}

		void Makes( Projectile projectile, When when, int at, int depth, float pierced = 1, float lived = -1 )
		{
			if ( ReadProjectile( I32( at ), depth + 1 ) is not { Useful: true } made ) return;
			projectile.Makes.Add( new( when, ReadEmission( I32( at + 4 ), out _ ), made ) { Pierced = pierced, Lived = lived } );
		}

		Dictionary<int, string> shownAs;

		/// <summary>
		/// The brambles a tower grows: four looks each for far, nearer and nearest, their three zones of damage, then
		/// how near is nearer and nearest, how far apart, how big, how far turned and off the middle, how far from
		/// the tower they grow and how near one hurts, how long they take to cover it, how many a frame, and their growth.
		/// </summary>
		Brambles Brambled( Section section, int id )
		{
			const string Layout = "ssssossssossssoooo" + "ffffffffffff" + "fffff" + "ffffff";
			var row = Row( section, id, Layout );
			string[] Looks( int first ) => [.. Enumerable.Range( first, 4 ).Select( i => row[i] as string ).Where( l => !string.IsNullOrEmpty( l ) )];
			// Each zone hurts with a damage over time: so much, how often, and more to what has the tags it names.
			Dot Hurt( int zone )
			{
				if ( Holding( zone ) is not { Known: "DamageOverTimeZoneModel" } zoned ) return null;
				var z = Row( zoned, zone, "ofbbbzf" );
				int given = (int)z[0];
				if ( Holding( given ) is not { Known: "DamageOverTimeCustomModel" } custom ) return null;
				var dot = Row( custom, given, "fiiifsfbbfbbbob|off" );
				var tags = Strings( (int)dot[15] ) ?? [];
				Bonus[] bonuses = tags.Length > 0 ? [new( tags, false, (float)dot[16], (float)dot[17] )] : [];
				return new( (string)z[5] ?? "", (float)dot[0], (float)dot[4], 0, (int)dot[2], int.MaxValue, (bool)dot[7], (float)dot[9], [], 0, false, bonuses, null, null );
			}
			// The game counts how many grow in frames of its own.
			const float FramesASecond = 60;
			// Nearer and nearest, how far apart, how big, how far turned and put off the middle, how far from the tower
			// and how near one hurts, then how long they take to cover it, how many grow a frame, and how long one grows.
			return new( [Looks( 0 ), Looks( 5 ), Looks( 10 )], (float)row[18], (float)row[19], (float)row[20], (float)row[21], (float)row[22], (float)row[23],
				(float)row[24], (float)row[25], (float)row[26], (float)row[27], (float)row[28], (float)row[29], (float)row[31] * FramesASecond, (float)row[34],
				[Hurt( (int)row[15] ), Hurt( (int)row[16] ), Hurt( (int)row[17] )] );
		}

		/// <summary>
		/// The model a display behaviour names. These hold the model's name, so they aren't all the same size.
		/// </summary>
		string Shown( Section section, int id )
		{
			if ( shownAs is null )
			{
				var all = new Dictionary<int, string>();
				int at = section.Body;
				for ( int i = 0; i < section.Count; i++ )
				{
					all[section.First + i] = Text( ref at, false );
					at += DisplaySize;
				}
				if ( at != section.End ) throw new InvalidDataException( "DisplayModel isn't laid out as expected." );
				shownAs = all;
			}
			return shownAs.GetValueOrDefault( id );
		}

		// What follows a display's model: its layer, offset, scale, and how and when it is revealed.
		const int DisplaySize = 33;

		Dictionary<int, int> madeOnPierce;

		/// <summary>
		/// Where the projectile and emission are of one made as pierce runs out. These hold a model's name,
		/// so they aren't all the same size.
		/// </summary>
		int? MadeOnPierce( Section section, int id )
		{
			if ( madeOnPierce is null )
			{
				var all = new Dictionary<int, int>();
				int at = section.Body + Pass * section.Count;
				for ( int i = 0; i < section.Count; i++ )
				{
					all[section.First + i] = at;
					at += 21;
					Text( ref at, false );
					at += 6;
				}
				if ( at != section.End ) throw new InvalidDataException( $"{section.Known} isn't laid out as expected." );
				madeOnPierce = all;
			}
			return madeOnPierce.TryGetValue( id, out int found ) ? found : null;
		}

		readonly Dictionary<Section, Dictionary<int, (float Lasts, float Speed, bool Blimps, string Overlay)>> holds = [];

		/// <summary>
		/// What a freeze or a slow does: how long it lasts, what it leaves of a bloon's speed, and whether
		/// it takes a blimp, and the overlay it lays over the bloon. Their objects aren't all the same size, so the
		/// section is read through once.
		/// </summary>
		(float Lasts, float Speed, bool Blimps, string Overlay)? Holds( Section section, int id )
		{
			if ( !holds.TryGetValue( section, out var all ) )
			{
				holds[section] = all = [];
				bool freeze = section.Known == "FreezeModel";
				// The pass of each comes first, then the overlay each shows, then the rest of each.
				int at = section.Body + Pass * section.Count;
				var overlays = new string[section.Count];
				for ( int i = 0; i < section.Count; i++ ) overlays[i] = Text( ref at, true );
				for ( int i = 0; i < section.Count; i++ )
				{
					if ( freeze )
					{
						at += 8;
						Text( ref at, true );
						bool blimps = data[at + 9] != 0;
						all[section.First + i] = (F32( at + 17 ), 0, blimps, overlays[i]);
						at += 21;
					}
					else
					{
						at += 21;
						Text( ref at, true );
						all[section.First + i] = (F32( at + 1 ), F32( at + 5 ), false, overlays[i]);
						at += 15;
					}
				}
				if ( at != section.End )
				{
					all.Clear();
					throw new InvalidDataException( $"{section.Known} isn't laid out as expected." );
				}
			}
			return all.TryGetValue( id, out var hold ) ? hold : null;
		}

		/// <summary>
		/// How many projectiles a weapon lets go at once, and how they are spread. A way of letting go that
		/// isn't read lets go of one.
		/// </summary>
		// The GUID an asset path names.
		string AssetPath( int id )
		{
			if ( id <= 0 || Holding( id ) is not { Known: "AssetPathModel" } section ) return null;
			return Uneven( section, id, 0, ( ref int next ) => Text( ref next, false ) ) is { Length: > 0 } guid ? guid : null;
		}

		Emission ReadEmission( int id, out bool instant )
		{
			var section = Holding( id );
			instant = section?.Known == "InstantDamageEmissionModel";
			try
			{
				// Every emission starts with its behaviours.
				const int Start = 4;
				int at;
				switch ( section?.Known )
				{
					case "ArcEmissionModel":
						at = Fields( section, id, Start, 14 );
						return new( Emit.Arc, I32( at + 10 ), F32( at ) );
					// Its behaviours, how far from the target each lands, and the marks it is thrown from.
					case "RandomTargetSpreadModel":
						return Emission.One with { Scatter = (float)Row( section, id, "o|fo" )[1] };
					// Its behaviours, and another projectile let go with each.
					case "MultiEmissionModel":
						return Emission.One with { Also = ReadProjectile( (int)Row( section, id, "o|o" )[1], 1 ) is { Useful: true } also ? also : null };
					// Its behaviours, how many one after another and how long between, an effect, and a wait first.
					case "EmissionOverTimeModel":
					{
						var row = Row( section, id, "o|ifof" );
						return (int)row[1] > 1 ? Emission.One with { OverTime = ((int)row[1], (float)row[2]) } : Emission.One;
					}
					case "RandomArcEmissionModel":
						if ( section.End - section.Body != (Start + 14 + 8) * (long)section.Count ) break;
						at = section.Body + Start * section.Count + 14 * (id - section.First);
						return new( Emit.Random, I32( at + 10 ), F32( at ) );
					case "RandomEmissionModel":
						at = Fields( section, id, Start, 26 );
						return new( Emit.Random, I32( at + 4 ), F32( at ) );
					case "ParallelEmissionModel":
						at = Fields( section, id, Start, 17 );
						return new( Emit.Parallel, I32( at + 8 ), F32( at ) ) { Ahead = F32( at + 4 ), InLine = data[at + 12] != 0, FirstAt = F32( at + 13 ) };
					// Whether it ends at what is aimed at, its picture, how long that is and how long it is shown,
					// a flag, the effects at its end and its start, and more that isn't used.
					case "LineProjectileEmissionModel":
						at = Fields( section, id, Start, 63 );
						return new( Emit.Line, 1, 0 )
						{
							ToTarget = data[at] != 0,
							Beam = AssetPath( I32( at + 1 ) ),
							BeamLength = F32( at + 5 ),
							BeamFor = F32( at + 9 ),
							AtEnd = EffectOf( I32( at + 14 ) ),
							AtStart = EffectOf( I32( at + 18 ) )
						};
					case "AdoraEmissionModel":
						// So many, each this far round from the next.
						at = Fields( section, id, Start, 8 );
						return new( Emit.Arc, I32( at ), F32( at + 4 ) * Math.Max( I32( at ) - 1, 0 ) );
					case "EmissionWithOffsetsModel":
						// The places they leave from, how many, a flag, how far round they scatter, and whether they are shared out among the places.
						at = Fields( section, id, Start, 14 );
						var markers = new List<(Vector3, float)>();
						foreach ( int marker in Objects( I32( at ) ) )
						{
							if ( Holding( marker ) is not { Known: "ThrowMarkerOffsetModel" } placed ) continue;
							int offset = Fields( placed, marker, 0, 16 );
							markers.Add( (new Vector3( F32( offset ), F32( offset + 4 ), F32( offset + 8 ) ), F32( offset + 12 )) );
						}
						return new( Emit.Parallel, Math.Max( I32( at + 4 ), 1 ), 0 ) { Markers = [.. markers], AcrossMarkers = data[at + 13] != 0 };
				}
			}
			catch ( InvalidDataException e )
			{
				complaints.Add( e.Message );
			}
			return Emission.One;
		}

		/// <summary>
		/// Finds the bloons by how each starts: its name, the bloon it is a kind of, and its model.
		/// </summary>
		public List<Bloon> Skipped = [];

		public List<Bloon> ReadBloons()
		{
			byte[] red = [0, 3, .. "Red"u8, 0, 3, .. "Red"u8, 32];
			int anchor = data.AsSpan().IndexOf( red );
			if ( anchor < 0 ) throw new InvalidDataException( "The bloons are missing." );

			// Bloons follow one another. Each is found by its model, which the two names come before.
			const int Reach = 1 << 18, Fixed = 116;
			var found = new List<(Bloon Bloon, int Tags)>();
			int end = Math.Min( anchor + Reach, data.Length - Fixed - 64 );
			for ( int at = Math.Max( anchor - Reach, 64 ); at < end; at++ )
			{
				if ( data[at] != 32 || !IsModel( at + 1 ) ) continue;
				if ( NameBefore( at ) is not { } baseId || NameBefore( at - baseId.Length - 2 ) is not { } id ) continue;
				int fields = at + 33;
				Text( ref fields, false );
				float speed = F32( fields + 97 );
				int health = I32( fields + 54 );
				// The Diamondback's segments and the Lych's tombstones don't go anywhere of themselves.
				if ( !(speed >= 0 && speed < 10000) || health <= 0 ) continue;
				found.Add( (new( id, baseId, speed, health, I32( fields + 24 ), [], [] ) { Behaviours = I32( fields + 8 ), OverlayClass = I32( fields ) }, I32( fields + 4 )) );
				at = fields + Fixed - 1;
			}

			var ids = new HashSet<string>();
			foreach ( var (bloon, _) in found ) ids.Add( bloon.Id );
			var tagArrays = new HashSet<int>();
			foreach ( var (_, tags) in found ) tagArrays.Add( tags );

			var bloons = new List<Bloon>();
			foreach ( var (bloon, tagsId) in found )
			{
				var tags = Strings( tagsId );
				// A bloon's first tag is the bloon it is a kind of. Bosses are tagged otherwise.
				if ( tags is null || tags.Length == 0 ) continue;
				if ( tags[0] != bloon.BaseId && !IsBossBloon( bloon, tags ) )
				{
					Skipped.Add( bloon with { Tags = tags } );
					continue;
				}

				// What a bloon lets out is listed right after its tags, if it lets anything out.
				var children = tagArrays.Contains( tagsId + 1 ) ? null : Strings( tagsId + 1 );
				if ( children is not null && !Array.TrueForAll( children, ids.Contains ) ) children = null;
				var moves = IsBossBloon( bloon, tags ) ? MovesOf( bloon.Behaviours ) : [];
				bloons.Add( bloon with { Tags = tags, Children = children ?? [], Moves = moves } );
			}
			if ( !bloons.Exists( b => b.Id == "Red" ) ) throw new InvalidDataException( "The bloons aren't laid out as expected." );
			return bloons;
		}

		/// <summary>
		/// A boss, or a bloon a boss makes: what they do is read with them.
		/// </summary>
		static bool IsBossBloon( Bloon bloon, string[] tags ) => Array.IndexOf( tags, BossTag ) >= 0 || bloon.BaseId.StartsWith( "Undead", StringComparison.Ordinal );

		/// <summary>
		/// The fields of each kind of thing a boss does, as <see cref="Decode"/> reads them, each with the name it
		/// goes by in <see cref="BossMove"/>: the classes it derives from first. An action's first is the name
		/// the boss's triggers call it by. Fields the game makes as it plays aren't kept.
		/// </summary>
		static readonly Dictionary<string, string> MoveLayouts = new()
		{
			["AnimDamageStateModel"] = "i:states",
			["SpawnDeathAnimModel"] = "z:spawn f:spawnTime z:death f:deathTime",
			["HealthPercentTriggerModel"] = "b:repeatFirst b:preventFallthrough F:percents S:actions",
			["TimeTriggerModel"] = "f:interval b:immediately S:actions",
			["SellTriggerModel"] = "S:actions",
			["SpawnBloonsActionModel"] = "z:id|z:boss z:bloon i:count f:overTime f:ahead f:min f:max f:animation b:invulnerable f:healthPercent f:health S:curves S:moabCurves",
			["PlayAnimTriggerActionModel"] = "z:id|z:animation f:pause",
			["SetInvulnerableActionModel"] = "z:id|b:set b:sound",
			["StunTowersInRadiusActionModel"] = "z:id|f:radius f:duration f:paragon s:effect b:blockSelling",
			["SetSpeedPercentActionModel"] = "z:id|f:percent b:revert f:time f:distance",
			["CreateEffectActionModel"] = "z:id|s:effect f:scale f:lifespan b:follow",
			["DestroyProjectilesInRadiusActionModel"] = "z:id|f:radius s:effect f:effectTime b:ignorePower",
			["ReflectProjectilesInRadiusActionModel"] = "z:id|f:lifespan f:inner f:outer f:damper b:onlyIfImmune",
			// Its two numbers are its bloons' speed and how far it reaches: the other way about, the speed would be
			// forty times and the reach not past its own skin.
			["BuffBloonsInRadiusActionModel"] = "f:speed f:radius z:id",
			["CreateSoundOnActionModel"] = "z:id|N:sounds f:delay",
			["WaitForSecondsActionModel"] = "z:id|f:delay S:actions",
			["DamageReductionModel"] = "f:amount",
			["GenerateArmourActionModel"] = "z:id|z:armour S:tags f:amount i:properties f:speed",
			["ApplyTowerSetImmunityModel"] = "z:id|z:immunity I:immunities",
			["SpawnBloonsUntilArmourBreaksActionModel"] = "z:id|b:onSpawn z:bloon f:every b:inherit i:pack",
			["CreateSoundOnDamageArmourModel"] = "N:sounds i:limit",
			["CreateSoundOnBreakArmourModel"] = "N:sounds",
			["RedirectBloonSpawnActionModel"] = "z:id|f:duration i:rounds s:portal b:rotate E:expiry",
			["DashForwardsActionModel"] = "z:id|f:speed f:distance S:actions z:animation b:setSpeed",
			["GenerateShieldActionModel"] = "z:id|z:shield f:amount z:tags",
			["PhayzeBehaviorModel"] = "F:powers f:shieldSpeed z:enterCamo z:enterImmunity z:exitImmunity z:exitCamo s:towerDisplay o:towerDisplayModel",
			["PhayzeTimerActionModel"] = "z:id|b:restore",
			["ThrowBloonsActionModel"] = "z:id|b:camo f:speed f:min f:max",
			["LychBossSuperScriptModel"] = "b:preventFallthrough f:drainInterval f:drainFirst f:drainEthereal S:drainActions f:regrowInterval f:regrowFirst f:regrowDrain f:regrowEthereal S:regrowActions f:tombstoneInterval f:tombstoneFirst f:tombstoneEthereal S:tombstoneActions f:tombstoneHealth f:tombstoneMoab f:tombstoneBfb f:tombstoneZomg f:tombstoneSpeed F:ethereal S:etherealEnter S:etherealExit i:kills",
			["AbsorbTowerBuffsActionModel"] = "z:id|f:freeze f:radius S:ignored S:alwaysRemoved S:dontHeal S:destroyed s:freezeDisplay z:animation",
			["RemoveAllMutatorsActionModel"] = "z:id|S:keep",
			["HealSelfActionModel"] = "z:id|f:amount f:percent f:skull",
			["LychTombstoneSpawnActionModel"] = "z:id|z:boss z:bloon i:count f:overTime f:ahead f:min f:max",
			["WorthReductionModel"] = "f:worth",
			["SpawnTombstoneBloonsActionModel"] = "z:id|z:boss S:bloons i:count f:overTime f:ahead f:min f:max f:animation b:invulnerable S:curves S:moabCurves",
			["RangeReductionZoneModel"] = "f:range",
			["AbilityCooldownZoneModel"] = "f:cooldown",
			["FireballActionModel"] = "z:id|s:stunEffect s:fireball s:magma N:sounds f:speed f:stun f:magmaTime f:magmaRadius f:rate f:range z:curve S:actions S:targets F:heat",
			["CreatePropsOnBloonActionModel"] = "z:id|f:radius i:count f:duration o:prop s:expire f:expireTime f:scale",
			["AddHeatActionModel"] = "z:id|f:heat",
			["RemoveAllDotActionModel"] = "z:id|s:effect f:height f:lifespan",
			["DiamondbackBehaviorModel"] = "z:head z:middle z:tail i:middles f:spacing f:headSpacing f:tailSpacing f:shieldRegrow z:shieldBroken z:shieldRegrown s:repair f:skullInvulnerable f:bleed z:skull S:shieldStates f:shieldHealth f:tailDamage b:intro",
			["BloonDeathEffectModel"] = "E:effect",
			["BloonSpawnEffectModel"] = "E:effect",
			["OverheatTriggerModel"] = "s:explosion s:stun s:fullscreen N:sounds f:maxHeat f:effectCooldown f:effectTime f:immuneHeat f:damagedHeat f:idleDelay f:abilityCooldown f:passive f:idle f:ice f:burn f:decay f:stun f:abilityHeat S:abilityTowers z:animation b:fillOnSpawn",
			["BadImmunityModel"] = "",
			["MinibossImmunityModel"] = "",
		};

		readonly Dictionary<int, Dictionary<string, object>[]> movesRead = [];

		/// <summary>
		/// What a boss does, from its behaviours: those of kinds that aren't known are left out.
		/// </summary>
		BossMove[] MovesOf( int behaviours )
		{
			var moves = new List<BossMove>();
			foreach ( int id in Objects( behaviours ) )
			{
				if ( Holding( id ) is not { Known: { } kind } section || !MoveLayouts.TryGetValue( kind, out var layout ) ) continue;
				try
				{
					if ( !movesRead.TryGetValue( section.First, out var all ) ) movesRead[section.First] = all = ReadMoves( section, layout );
					moves.Add( new BossMove( kind, all[id - section.First] ) );
				}
				catch ( InvalidDataException e )
				{
					complaints.Add( e.Message );
				}
			}
			return [.. moves];
		}

		Dictionary<string, object>[] ReadMoves( Section section, string layout )
		{
			var fields = layout.Split( '|' ).Select( level => level.Split( ' ', StringSplitOptions.RemoveEmptyEntries ) ).ToArray();
			// The arrays and effects it names are read as what they hold.
			string kinds = string.Join( "|", fields.Select( level => string.Concat( level.Select( f => f[0] switch { 'S' or 'F' or 'E' or 'N' or 'I' => 'o', var k => k } ) ) ) );
			var rows = Decode( section, kinds );
			var names = fields.SelectMany( level => level ).ToArray();
			return [.. rows.Select( row =>
			{
				var values = new Dictionary<string, object>( StringComparer.Ordinal );
				for ( int i = 0; i < names.Length; i++ )
				{
					string name = names[i][2..];
					values[name] = names[i][0] switch
					{
						'S' => Strings( (int)row[i] ) ?? [],
						'F' => Floats( (int)row[i] ),
						'E' => EffectOf( (int)row[i] ),
						'N' => SoundsOf( (int)row[i] ),
						'I' => ImmunitiesOf( (int)row[i] ),
						_ => row[i],
					};
				}
				return values;
			} )];
		}

		/// <summary>
		/// The sounds of a sound, or of a list of them.
		/// </summary>
		string[] SoundsOf( int id )
		{
			if ( id <= 0 ) return [];
			// Bosses name theirs by GUID, a few to pick from.
			if ( GuidsOf( id ) is { } named ) return named;
			if ( Holding( id ) is not { Known: "SoundModel" } && !IsObjectArray( id ) ) return [];
			int[] each = Holding( id ) is { Known: "SoundModel" } ? [id] : Objects( id );
			var takes = new List<string>();
			foreach ( int one in each )
			{
				if ( Holding( one ) is not { Known: "SoundModel" } section ) continue;
				if ( Uneven( section, one, 0, ( ref int next ) => Text( ref next, false ) ) is { Length: > 0 } sound ) takes.Add( sound );
			}
			return [.. takes];
		}

		bool IsModel( int at )
		{
			for ( int i = 0; i < 32; i++ )
			{
				byte c = data[at + i];
				if ( !(c is >= (byte)'0' and <= (byte)'9' or >= (byte)'a' and <= (byte)'f') ) return false;
			}
			return true;
		}

		/// <summary>
		/// The name that ends right before a place, if one does.
		/// </summary>
		string NameBefore( int end )
		{
			for ( int length = 1; length <= 48 && end - length - 2 >= 0; length++ )
			{
				byte c = data[end - length];
				if ( !(c is >= (byte)'0' and <= (byte)'9' or >= (byte)'A' and <= (byte)'Z' or >= (byte)'a' and <= (byte)'z') ) return null;
				if ( data[end - length - 1] == length && data[end - length - 2] == 0 ) return Encoding.ASCII.GetString( data, end - length, length );
			}
			return null;
		}
	}
}
