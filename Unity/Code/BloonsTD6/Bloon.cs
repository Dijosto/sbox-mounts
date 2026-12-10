using Sandbox;
using Sandbox.Npcs;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Unity.BloonsTD6;

/// <summary>
/// A bloon. It floats along a track to the exit, and pops into the bloons inside it when hit.
/// </summary>
[Title( "Bloon" ), Category( "Bloons TD 6" ), Icon( "circle" )]
public sealed partial class Bloon : BaseNpc
{
	// The engine's faction of things that are hostile to all: its friendly NPCs attack them on sight.
	public const string BloonFaction = Factions.Monster;

	/// <summary>
	/// How much of a weapon's damage is one point of the game's: what pops one layer.
	/// </summary>
	internal const float DamagePerLayer = 10;

	// A bloon placed by hand takes to a track this near.
	const float JoinRange = 512;

	// The bloons a popped one lets out follow each other this far apart, in the game's units.
	const float Spacing = 4;

	// A track can lead back into itself: a bloon gives up after this many.
	const int MostTracks = 64;

	// A regrow bloon grows a layer back this often, until it is the bloon it started as.
	const float RegrowSeconds = 3;
	const string RegrowTag = "Grow";

	// The game draws a ceramic or a blimp more broken at each of this many steps down its health.
	const int DamageStates = 4;

	[Property] public string Kind { get; set; }
	[Property] public float Radius { get; set; }

	/// <summary>
	/// The renderer that shows the bloon. Its model is the game's for the bloon it is, as damaged as it is.
	/// </summary>
	[Property] public ModelRenderer Art { get; set; }

	/// <summary>
	/// The bloon this is in the game's model, where it isn't the plain one of its kind: a camo one, say.
	/// </summary>
	[Property, Sync( SyncFlags.FromHost )]
	public string Variant
	{
		get;
		set
		{
			field = value;
			stats = null;
		}
	}

	/// <summary>
	/// The track the bloon is on, and how far along it.
	/// </summary>
	public BloonTrack Track { get; set; }
	public float Distance { get; set; }

	/// <summary>
	/// How far the bloon has come in all, for telling which bloon is first.
	/// </summary>
	public float Travelled { get; private set; }

	internal GameModel.Bloon Stats => stats ??= string.IsNullOrEmpty( Variant ) ? BloonKind.Find( Kind )?.Placed : BloonKind.Stats( Variant );
	GameModel.Bloon stats;

	const string FortifiedTag = "Fortified";

	/// <summary>
	/// Whether it is a camo bloon, which only some towers see.
	/// </summary>
	[Property, ClientEditable, Group( "Bloon" )]
	public bool Camo
	{
		get => IsCamo;
		set { if ( value != IsCamo ) Become( Regrows, Fortified, value ); }
	}

	/// <summary>
	/// Whether it is a regrow bloon, which grows its layers back.
	/// </summary>
	[Property, ClientEditable, Group( "Bloon" ), Title( "Regrow" )]
	public bool Regrows
	{
		get => Stats?.Has( RegrowTag ) ?? false;
		set { if ( value != Regrows ) Become( value, Fortified, Camo ); }
	}

	/// <summary>
	/// Whether it is a fortified bloon, which takes more to pop: of the kinds that can be.
	/// </summary>
	[Property, ClientEditable, Group( "Bloon" )]
	public bool Fortified
	{
		get => Stats?.Has( FortifiedTag ) ?? false;
		set { if ( value != Fortified ) Become( Regrows, value, Camo ); }
	}

	/// <summary>
	/// Makes it the bloon of its kind that is or isn't regrow, fortified and camo, if the game has one, whole again.
	/// </summary>
	[Rpc.Host]
	void Become( bool regrow, bool fortified, bool camo )
	{
		if ( Stats is not { } now ) return;
		string id = now.BaseId + (regrow ? "Regrow" : "") + (fortified ? "Fortified" : "") + (camo ? "Camo" : "");
		if ( id == now.Id || BloonKind.Stats( id ) is not { } becomes ) return;
		Variant = id;
		MaxHealth = becomes.Health * DamagePerLayer;
		Health = MaxHealth;
		grownFrom = becomes.Has( RegrowTag ) ? becomes.Id : null;
		sinceGrew = 0;
	}

	/// <summary>
	/// How many times as fast as the game has it go.
	/// </summary>
	[Property, ClientEditable, Group( "Bloon" ), Range( 0.25f, 4 ), Step( 0.25f ), Sync( SyncFlags.FromHost )] public float Speed { get; set; } = 1;

	/// <summary>
	/// Whether it goes along its track. One that doesn't stays where it is, to be shot at.
	/// </summary>
	[Property, ClientEditable, Group( "Bloon" ), Sync( SyncFlags.FromHost )] public bool Moves { get; set; } = true;

	/// <summary>
	/// Ticking it pops a layer of it: a button.
	/// </summary>
	[Property, ClientEditable, Group( "Bloon" ), Title( "Pop A Layer Now" )]
	public bool PopNow
	{
		get => false;
		set { if ( value ) AskPop(); }
	}

	[Rpc.Host]
	void AskPop() => Hurt( 1, 0, null );

	/// <summary>
	/// The bloon it is, and how many pops it and all it holds take.
	/// </summary>
	[Property, ReadOnly, Group( "Bloon" ), Title( "Is" )]
	public string Is => Stats is { } now ? $"{now.Id} · {MathF.Ceiling( BloonKind.Strength( now ) )} pops" : "";

	public bool IsBlimp => Stats?.Has( BloonKind.BlimpTag ) ?? false;
	public bool IsCamo => (Stats?.Has( BloonKind.CamoTag ) ?? false) || Phased;

	// The health a bloon let out of another starts with, where a hit carried over into it.
	float startingHealth;
	int tracks;

	// When it came to the end and towers were asked to use their abilities on it, and how long it waits for them.
	TimeSince? warned;
	const float LeakWait = 0.2f;

	// The bloon a regrow bloon grows back to, by the game's name for it.
	string grownFrom;
	TimeSince sinceGrew;
	string shown;

	// What is left of its speed while something holds it, and whether that is ice.
	float held = 1;
	TimeUntil let;
	bool frozen;

	/// <summary>
	/// Whether ice holds it still. A frozen bloon can't be popped by anything sharp.
	/// </summary>
	public bool IsFrozen => frozen && !let;

	/// <summary>
	/// Leaves it a part of its speed for a time. A stronger hold replaces a weaker one.
	/// </summary>
	// The share of its speed a tower's zone leaves it, until the tower says so again or it is out of it.
	float zoned = 1;
	TimeUntil unzoned;

	/// <summary>
	/// Slows it to a share of its speed for a moment, as a zone it is in does over and over.
	/// </summary>
	internal void Zone( float speed, float seconds )
	{
		if ( Unstoppable ) return;
		zoned = unzoned ? speed : MathF.Min( zoned, speed );
		unzoned = seconds;
	}

	// How much further back it is still to go, and how fast.
	float pushed, pushPace;

	/// <summary>How far it goes along the track in a second, as it is, unslowed.</summary>
	internal float Pace => Stats is null ? 0 : Stats.Speed * Speed * BloonsTD6Mount.Scale;

	/// <summary>
	/// Sends it back along the track so far, so fast: knocked back, blown back, shoved.
	/// </summary>
	internal void Push( float distance, float pace )
	{
		if ( Unstoppable || IsTieredBoss || distance <= 0 ) return;
		pushed = MathF.Max( pushed, distance );
		pushPace = MathF.Max( pace, 1 );
	}

	public void Slow( float speed, float seconds, bool freezes, string overlay = null )
	{
		if ( Unstoppable ) return;
		if ( !let && held < speed ) return;
		held = Math.Clamp( speed, 0, 1 );
		let = seconds;
		frozen = freezes;
		heldOverlay = overlay;
	}

	// The overlay of what holds it: glue, ice.
	string heldOverlay;

	/// <summary>
	/// The game's overlays laid over it while something is on it, by the game's names for them, a comma between
	/// each: what burns it, glues it or freezes it.
	/// </summary>
	[Sync( SyncFlags.FromHost )] public string Overlays { get; set; } = "";

	// The overlays drawn on it, by name, and what they were drawn for.
	readonly Dictionary<string, GameObject> overlaid = [];
	string overlaysShown = "";
	int overlayClassShown = -1;

	void Overlay()
	{
		if ( Networking.IsHost )
		{
			string now = "";
			if ( !let && !string.IsNullOrEmpty( heldOverlay ) ) now = heldOverlay;
			foreach ( var wear in wears )
			{
				if ( string.IsNullOrEmpty( wear.Overlay ) || ("," + now + ",").Contains( "," + wear.Overlay + ",", StringComparison.Ordinal ) ) continue;
				now = now.Length == 0 ? wear.Overlay : $"{now},{wear.Overlay}";
			}
			if ( now != Overlays ) Overlays = now;
		}

		// Each kind of bloon has a picture of each overlay of its own, so a bloon that becomes another is drawn anew.
		string want = Overlays ?? "";
		int kind = Stats.OverlayClass;
		if ( want == overlaysShown && kind == overlayClassShown ) return;
		if ( kind != overlayClassShown ) ClearOverlays();
		(overlaysShown, overlayClassShown) = (want, kind);
		var names = want.Split( ',', StringSplitOptions.RemoveEmptyEntries );
		foreach ( var (name, made) in overlaid.ToArray() )
		{
			if ( Array.IndexOf( names, name ) >= 0 ) continue;
			if ( made.IsValid() ) made.Destroy();
			overlaid.Remove( name );
			overlayLayers.Remove( name );
		}
		foreach ( var name in names )
		{
			if ( overlaid.ContainsKey( name ) ) continue;
			var overlay = BloonsTD6Mount.OverlayOf( name, kind );
			overlaid[name] = overlay is { } found ? GameEffect.Make( found.Guid, Art.GameObject ) : null;
			overlayLayers[name] = overlay?.Layer ?? 0;
		}
	}

	readonly Dictionary<string, int> overlayLayers = [];

	// How much nearer the camera than a flat bloon its lowest overlay is put, and each layer above that.
	const float OverlayLift = 0.4f, OverlayLayerLift = 0.1f;

	/// <summary>
	/// The game sorts a flat bloon's overlays over it by their layers. Here they are drawn in its plane, translucent,
	/// and what is translucent is drawn furthest first, by how near the camera its bounds come: the bloon's, tilted
	/// to face the camera, can come nearer than a smaller overlay's, which would then be hidden under it. So each
	/// overlay is put just far enough in front of the bloon, toward the camera it faces, for its bounds to come
	/// nearer than the bloon's, and the overlay of a higher layer nearer still.
	/// </summary>
	protected override void OnPreRender()
	{
		base.OnPreRender();
		if ( overlaid.Count == 0 || !Art.IsValid() || Art.GetComponent<FaceCamera>() is null || !Scene.Camera.IsValid() ) return;
		var eye = Scene.Camera.WorldPosition;
		float bloon = Nearest( Art.Bounds, eye );
		foreach ( var (name, made) in overlaid )
		{
			if ( !made.IsValid() ) continue;
			float want = bloon - OverlayLift - overlayLayers.GetValueOrDefault( name ) * OverlayLayerLift, behind = 0;
			foreach ( var drawn in made.GetComponentsInChildren<ModelRenderer>() ) behind = MathF.Max( behind, Nearest( drawn.Bounds, eye ) - want );
			// Moved toward the camera, its bounds come about as much nearer; what is left is made up the next frame.
			float lift = MathF.Max( made.LocalPosition.x + behind, OverlayLift );
			if ( behind < 0 ) lift = MathF.Max( made.LocalPosition.x + behind / 2, OverlayLift );
			made.LocalPosition = Vector3.Forward * lift;
		}
	}

	// How near a camera the bounds of something come.
	static float Nearest( BBox bounds, Vector3 eye ) => (Vector3.Max( (eye - bounds.Center).Abs() - bounds.Size / 2, Vector3.Zero )).Length;

	void ClearOverlays()
	{
		foreach ( var made in overlaid.Values ) if ( made.IsValid() ) made.Destroy();
		overlaid.Clear();
		overlayLayers.Clear();
	}

	// What has hold of it and carries it off its track, and when it lets go.
	GameObject carrier;
	TimeUntil dropped;

	/// <summary>
	/// Whether something has it off its track: a falcon.
	/// </summary>
	internal bool IsCarried => carrier.IsValid() && !dropped;

	/// <summary>
	/// Something takes it off its track and carries it for a time. Let go, it is back where it was taken from.
	/// </summary>
	internal void Carry( GameObject by, float seconds )
	{
		if ( Unstoppable || IsTranced || IsScrapped ) return;
		carrier = by;
		dropped = seconds;
	}

	// A trance it is in: what it goes round, how far out and how high, how fast and which way it now faces it, until
	// when, and when it can be put in one again.
	Vector3 trancedAround;
	float tranceRadius, tranceHeight, trancePace, tranceAngle;
	bool tranced;
	TimeUntil tranceEnds, untranced;

	/// <summary>
	/// Whether a trance has it off its track.
	/// </summary>
	internal bool IsTranced => tranced && !tranceEnds;

	/// <summary>
	/// The bloonscrapper drawing it in or holding it to shred: off its track, it goes where that puts it.
	/// </summary>
	internal Tower Scrapper;
	internal bool IsScrapped => Scrapper.IsValid();

	/// <summary>
	/// Puts it in a trance: off its track, it goes round a place for a time, then is back where it was taken
	/// from. One just out of a trance can't be put back in one for a while.
	/// </summary>
	internal void Entrance( Vector3 around, GameModel.Trance trance )
	{
		if ( !Networking.IsHost || Unstoppable || IsCarried || IsTranced || IsScrapped || !untranced || trance.Seconds <= 0 ) return;
		tranced = true;
		trancedAround = around.WithZ( 0 );
		tranceHeight = WorldPosition.z;
		tranceRadius = trance.Radius * BloonsTD6Mount.Scale;
		trancePace = IsBlimp ? trance.BlimpPace : trance.Pace;
		var from = WorldPosition.WithZ( 0 ) - trancedAround;
		tranceAngle = from.IsNearZeroLength ? 0 : MathF.Atan2( from.y, from.x );
		tranceEnds = trance.Seconds;
		untranced = trance.Seconds + trance.Again;
	}

	// Damage that keeps coming for a time, each by its name: how much, how often, until when, what can't
	// pop, from whom, and through how many more of its layers.
	sealed class Wearing
	{
		public string Id;
		public float Damage, Every;
		public TimeUntil Ends;
		public TimeSince Since;
		public int CantPop, Layers;
		public GameObject From;
		public string Overlay;

		public Wearing Next() => new() { Id = Id, Damage = Damage, Every = Every, Ends = Ends.Relative, Since = Since, CantPop = CantPop, Layers = Layers - 1, From = From, Overlay = Overlay };
	}
	readonly List<Wearing> wears = [];

	/// <summary>
	/// Leaves it taking damage again and again for a time, after a wait or at once. One of a name takes the
	/// place of the last of that name. The bloons it lets out go on taking it, through so many layers. The
	/// game's overlay of it is drawn on it while it lasts.
	/// </summary>
	public void Wear( float damage, float every, float seconds, int cantPop, GameObject attacker, string id = null, int layers = int.MaxValue, float delay = 0, bool now = false, string overlay = null )
	{
		if ( !Networking.IsHost || damage <= 0 || every <= 0 || seconds <= 0 || layers <= 0 ) return;
		// Put on again, it lasts anew and keeps its own time between hurts.
		if ( wears.Find( w => w.Id == id ) is { } again )
		{
			(again.Damage, again.Every, again.Ends, again.CantPop, again.Layers, again.From, again.Overlay) = (damage, every, seconds, cantPop, layers, attacker, overlay);
			return;
		}
		wears.Add( new() { Id = id, Damage = damage, Every = every, Ends = seconds, Since = now ? every : -delay, CantPop = cantPop, Layers = layers, From = attacker, Overlay = overlay } );
	}

	/// <summary>
	/// Whether it is taking damage over time, and an end to all of it.
	/// </summary>
	internal bool Worn( bool stop )
	{
		bool any = wears.Count > 0;
		if ( stop ) wears.Clear();
		return any;
	}

	void Worn()
	{
		if ( wears.Count == 0 || !Networking.IsHost ) return;
		foreach ( var wear in wears.ToArray() )
		{
			if ( wear.Ends ) { wears.Remove( wear ); continue; }
			if ( wear.Since < wear.Every ) continue;
			wear.Since = 0;
			Hurt( wear.Damage, wear.CantPop, wear.From );
			if ( Health <= 0 ) return;
		}
	}

	// A hit in the game's own terms, while it is being taken.
	bool gameHit, shruggedOff;
	int stoppedBy;
	List<Bloon> born;

	protected override void OnStart()
	{
		if ( Networking.IsHost && Stats is not null )
		{
			Faction = BloonFaction;
			MaxHealth = Stats.Health * DamagePerLayer;
			Health = startingHealth > 0 ? startingHealth * DamagePerLayer : MaxHealth;
			if ( Stats.Has( RegrowTag ) ) grownFrom ??= Stats.Id;
			sinceGrew = 0;
		}
		base.OnStart();
		if ( !Networking.IsHost || Stats is null || Track.IsValid() ) return;

		BloonTrack nearest = null;
		float nearestGap = JoinRange, at = 0;
		foreach ( var track in Scene.GetAll<BloonTrack>() )
		{
			if ( track.Points.Count < 2 ) continue;
			float distance = track.NearestDistance( WorldPosition, out float gap );
			if ( gap >= nearestGap ) continue;
			(nearest, nearestGap, at) = (track, gap, distance);
		}
		(Track, Distance) = (nearest, at);
	}

	// How far below a bloon there must be ground for it to be seen, and how often that is looked for.
	const float Beneath = 2000, LookEvery = 0.15f;
	List<Renderer> offGround;
	TimeUntil lookDown;

	/// <summary>
	/// A track runs on past the map's ground, as the game's do past the edge of the screen: a bloon there is out
	/// of sight, in the sky beside the map, until it comes onto the ground or over water. It is only hidden.
	/// </summary>
	void ShowOverGround()
	{
		if ( lookDown > 0 ) return;
		lookDown = LookEvery;
		var top = WorldPosition + Vector3.Up * Radius;
		var below = WorldPosition + Vector3.Down * Beneath;
		bool over = Scene.Trace.Ray( top, below ).WithoutTags( "npc", "player", "projectile" ).IgnoreGameObjectHierarchy( GameObject ).Run().Hit
			|| Scene.Trace.Ray( top, below ).HitTriggersOnly().WithTag( "water" ).Run().Hit;
		if ( !over && offGround is null )
		{
			offGround = GetComponentsInChildren<Renderer>().Where( r => r.Enabled ).ToList();
			foreach ( var renderer in offGround ) renderer.Enabled = false;
		}
		else if ( over && offGround is not null )
		{
			foreach ( var renderer in offGround ) if ( renderer.IsValid() ) renderer.Enabled = true;
			offGround = null;
		}
	}

	OutlineMark outlineMark;

	protected override void OnUpdate()
	{
		base.OnUpdate();
		Worn();
		outlineMark ??= new( GameObject );
		outlineMark.Update();
		if ( !GameObject.IsValid() || Stats is null || !Art.IsValid() ) return;
		Overlay();
		ShowOverGround();
		ShowBoss();
		if ( IsTieredBoss ) return;

		int state = MaxHealth > 0 ? Math.Clamp( (int)((1 - Health / MaxHealth) * (DamageStates + 1)), 0, DamageStates ) : 0;
		string showing = $"{Stats.Id}/{state}";
		if ( showing == shown ) return;
		shown = showing;
		// A boss's bloon is drawn as its kind is at its tier, or as the blimp it was raised from.
		var model = BloonArt.Find( Stats.Id, IsBlimp, state ) ?? BloonArt.Find( Stats.Id.TrimEnd( "0123456789".ToCharArray() ), IsBlimp, state )
			?? BloonArt.Find( Stats.BaseId, IsBlimp, state ) ?? (Stats.BaseId.StartsWith( "Undead", StringComparison.Ordinal ) && Stats.Tags.Length > 0 ? BloonArt.Find( Stats.Tags[0], IsBlimp, state ) : null);
		if ( model is not null ) Art.Model = model;
	}

	sealed class Spike
	{
		public GameModel.Projectile Model;
		public GameObject Thrower;
		public TimeUntil Ends;
		public TimeSince Cleared;
		public float Pierce;
		public readonly HashSet<Bloon> Met = [];
	}

	readonly List<Spike> spikes = [];

	// The towers that have marked it, how many times as much each hurts it, and until when.
	readonly Dictionary<GameObject, (float Times, TimeUntil Ends)> markedBy = [];

	/// <summary>
	/// Marks it for a tower, which hurts it so many times as much while it lasts.
	/// </summary>
	internal void MarkBy( GameObject tower, float times, float lasts )
	{
		if ( tower.IsValid() && times > 0 ) markedBy[tower] = (times, lasts > 0 ? lasts : 1);
	}

	/// <summary>
	/// How many times as much a tower hurts it, for having marked it.
	/// </summary>
	internal float MarkedBy( GameObject tower ) => tower.IsValid() && markedBy.TryGetValue( tower, out var by ) && !by.Ends ? by.Times : 1;

	/// <summary>
	/// Has it carry something that hurts the bloons that run into it, for so long: one of a kind at a time.
	/// </summary>
	internal void Carry( GameModel.Projectile carried, float lasts, GameObject thrower )
	{
		spikes.RemoveAll( s => s.Model == carried );
		spikes.Add( new Spike { Model = carried, Thrower = thrower, Ends = lasts > 0 ? lasts : 1, Cleared = 0, Pierce = carried.Pierce } );
	}

	// What it carries hurts the bloons that come into it, so many in all, forgetting them now and then to hurt them again.
	void Prick()
	{
		for ( int i = spikes.Count - 1; i >= 0; i-- )
		{
			var spike = spikes[i];
			if ( spike.Ends || spike.Pierce <= 0 ) { spikes.RemoveAt( i ); continue; }
			if ( spike.Model.Forgets > 0 && spike.Cleared > spike.Model.Forgets ) { spike.Met.Clear(); spike.Cleared = 0; }
			float reach = spike.Model.Radius * BloonsTD6Mount.Scale + Radius;
			foreach ( var other in Scene.GetAll<Bloon>().ToList() )
			{
				if ( spike.Pierce <= 0 ) break;
				if ( other == this || spike.Met.Contains( other ) || !other.IsValid() ) continue;
				if ( other.WorldPosition.WithZ( 0 ).Distance( WorldPosition.WithZ( 0 ) ) > reach + other.Radius ) continue;
				if ( other.Stats is not { } kind || !Projectile.Prick( spike.Thrower, spike.Model, other ) ) continue;
				spike.Met.Add( other );
				spike.Pierce -= spike.Model.Cost( kind );
			}
		}
	}

	protected override void Think()
	{
		if ( Stats is null ) return;
		if ( spikes.Count > 0 && !Spent ) Prick();
		if ( grownFrom is not null && sinceGrew > RegrowSeconds ) Regrow();
		if ( !Track.IsValid() ) return;
		if ( IsCarried )
		{
			WorldPosition = carrier.WorldPosition - Vector3.Up * Radius;
			return;
		}
		if ( IsScrapped ) return;
		if ( IsTranced )
		{
			tranceAngle += trancePace * Time.Delta;
			WorldPosition = (trancedAround + new Vector3( MathF.Cos( tranceAngle ), MathF.Sin( tranceAngle ), 0 ) * tranceRadius).WithZ( tranceHeight );
			return;
		}
		BossThink();
		if ( !Moves ) return;
		float step = Stats.Speed * Speed * BloonsTD6Mount.Scale * Time.Delta * (let ? 1 : held) * (unzoned ? 1 : zoned) * (unhastened ? 1 : hastened) * BossPace() * BloonSpawner.Pace( Scene );
		if ( pushed > 0 )
		{
			// Knocked or blown back, it goes back the way it came, as far as the track goes.
			float back = MathF.Min( pushed, pushPace * Time.Delta );
			pushed -= back;
			step = -MathF.Min( back, Distance );
		}
		Distance += step;
		BossMoved();
		Travelled += step;
		while ( Distance >= Track.Length )
		{
			var next = Track.TakeNext();
			// As one is about to get away, towers whose ability the game sets off then, such as Bomb Blitz, use it if
			// ready: it waits a moment at the end for them, and gets away only if it lives through it.
			if ( next is null )
			{
				if ( warned is null && Tower.Leaking( Scene ) ) warned = 0;
				if ( warned is { } since && since < LeakWait )
				{
					Distance = Track.Length - 0.01f;
					break;
				}
			}
			if ( next is null || ++tracks > MostTracks )
			{
				if ( next is null ) BloonSpawner.Leaked( Scene, Stats );
				GameObject.Destroy();
				return;
			}
			Distance -= Track.Length;
			Track = next;
		}
		WorldPosition = OnTrack( out var heading );
		if ( IsBlimp ) WorldRotation = Rotation.LookAt( heading.WithZ( 0 ) );
	}

	// Where it goes so far along its track: as high off it as it is big.
	Vector3 OnTrack( out Vector3 heading ) => Track.PointAt( Distance, out heading ) + Vector3.Up * (Radius + BloonsTD6Mount.Scale * 2);

	// Whether what hurts it now goes through every layer of it, a blimp's too: a bloon trap's taking it.
	bool swallowing;

	/// <summary>
	/// How much this bloon is worth, as the game counts it: its own layers and everything inside it.
	/// </summary>
	internal float Worth => Stats is null ? 0 : Health / DamagePerLayer + Stats.Children.Sum( c => Whole( BloonKind.Stats( c ), 0 ) );

	static float Whole( GameModel.Bloon bloon, int depth ) => bloon is null || depth > 16 ? 0 : bloon.Health + bloon.Children.Sum( c => Whole( BloonKind.Stats( c ), depth + 1 ) );

	/// <summary>
	/// Is taken whole by a bloon trap, everything inside it too, as popped by what threw the trap. Returns
	/// how much it was worth.
	/// </summary>
	internal float Swallow( GameObject by )
	{
		if ( !Networking.IsHost || Spent || Stats is null ) return 0;
		float worth = Worth;
		swallowing = true;
		try
		{
			Hurt( worth + 1, 0, by );
		}
		finally
		{
			swallowing = false;
		}
		return worth;
	}

	/// <summary>
	/// Turns into another bloon, whole: a shrink potion's. Blimps and bosses don't.
	/// </summary>
	internal void Morph( string id )
	{
		if ( !Networking.IsHost || Spent || IsBlimp || Stats is null || BloonKind.Stats( id ) is not { } into || string.Equals( Stats.Id, into.Id, StringComparison.OrdinalIgnoreCase ) ) return;
		Variant = into.Id;
		MaxHealth = into.Health * DamagePerLayer;
		Health = MaxHealth;
	}

	/// <summary>
	/// Grows back into the bloon this one was let out of, on the way down from the one it started as.
	/// </summary>
	void Regrow()
	{
		sinceGrew = 0;
		if ( string.Equals( Stats.Id, grownFrom, StringComparison.OrdinalIgnoreCase ) ) return;
		if ( BloonKind.Stats( grownFrom ) is not { } top || Above( top, Stats.Id, 0 ) is not { } above )
		{
			grownFrom = null;
			return;
		}
		Variant = above.Id;
		MaxHealth = above.Health * DamagePerLayer;
		Health = MaxHealth;
	}

	static GameModel.Bloon Above( GameModel.Bloon from, string id, int depth )
	{
		if ( depth > 16 ) return null;
		foreach ( var child in from.Children )
		{
			if ( string.Equals( child, id, StringComparison.OrdinalIgnoreCase ) ) return from;
			if ( BloonKind.Stats( child ) is { } next && Above( next, id, depth + 1 ) is { } found ) return found;
		}
		return null;
	}

	/// <summary>
	/// Takes a hit of so many of the game's points of damage, from something that can't pop bloons with
	/// any of the given immunities. Returns false if the bloon shrugged it off. The bloons a pop lets out
	/// are added to <paramref name="born"/>, so what hit their parent can leave them be.
	/// </summary>
	// What it does if it pops before each runs out, and who gave it that.
	readonly List<(GameModel.PopMark Mark, TimeUntil Until, GameObject By)> marks = [];
	// When each projectile that throws shrapnel from it may next.
	readonly Dictionary<GameModel.Projectile, TimeUntil> shrapnel = [];

	/// <summary>
	/// Has it do something if it pops within so long: let a projectile go, or give cash.
	/// </summary>
	internal void Mark( GameModel.PopMark mark, GameObject by )
	{
		marks.RemoveAll( m => m.Mark == mark );
		marks.Add( (mark, mark.For > 0 ? mark.For : float.MaxValue, by) );
	}

	/// <summary>
	/// Whether a projectile may throw shrapnel from it now, and if so, not again until the wait is over.
	/// </summary>
	internal bool Shrapnel( GameModel.Projectile from, float wait )
	{
		if ( shrapnel.TryGetValue( from, out var next ) && !next ) return false;
		shrapnel[from] = wait;
		return true;
	}

	// What it was marked to do, as it pops.
	void Unmarked( int pops )
	{
		foreach ( var (mark, until, by) in marks )
		{
			if ( until <= 0 ) continue;
			if ( mark.Projectile is { } shards && mark.Emission is { } how ) Projectile.Release( by, shards, how, WorldPosition, WorldRotation.Forward, 1 );
			if ( mark.Times > 0 || mark.More > 0 ) BloonSpawner.Earn( Scene, pops * (BloonSpawner.Charging( Scene )?.CashPerPop ?? 0) * mark.Times + mark.More );
			if ( mark.Shown is { } shown ) GameEffect.Show( shown.Asset, WorldPosition, Rotation.Identity, shown.Lifespan, shown.Scale );
		}
		marks.Clear();
	}

	/// <summary>
	/// Whether it has popped: it stays until the frame ends, but nothing more can hit it, nor spend pierce on it.
	/// </summary>
	internal bool Spent { get; private set; }

	public bool Hurt( float damage, int cantPop, GameObject attacker, List<Bloon> born = null )
	{
		if ( !Networking.IsHost || Stats is null || Spent || !GameObject.IsValid() || damage <= 0 ) return false;
		(gameHit, shruggedOff, stoppedBy, this.born) = (true, false, cantPop, born);
		try
		{
			((IDamageable)this).OnDamage( new DamageInfo( damage * DamagePerLayer, attacker, attacker ) );
		}
		finally
		{
			(gameHit, this.born) = (false, null);
		}
		return !shruggedOff;
	}

	protected override void OnDamaging( IDamageable.DamageEvent e )
	{
		if ( Stats is null ) return;
		if ( Spent )
		{
			e.Cancelled = true;
			return;
		}

		// Any other weapon pops a layer at least, and a blast is stopped by what stops the game's.
		float damage = gameHit ? e.DamageInfo.Damage / DamagePerLayer : MathF.Max( 1, MathF.Ceiling( e.DamageInfo.Damage / DamagePerLayer ) );
		int cantPop = gameHit ? stoppedBy : e.DamageInfo.Tags.Has( "explosion" ) ? GameModel.Black : 0;
		if ( ((Stats.Immune | (IsFrozen ? GameModel.Frozen : 0)) & cantPop) != 0 )
		{
			e.Cancelled = true;
			shruggedOff = true;
			Resisted( WorldPosition );
			return;
		}

		int set = e.DamageInfo.Attacker is { } attacker && attacker.IsValid() ? attacker.GetComponentInParent<Tower>()?.Stats?.Set ?? 0 : 0;
		if ( !BossHit( ref damage, set ) )
		{
			e.Cancelled = true;
			shruggedOff = true;
			return;
		}

		sinceGrew = 0;
		float health = Health / DamagePerLayer;
		if ( damage < health )
		{
			e.AcceptedDamage = damage * DamagePerLayer;
			Dented( WorldPosition, IsBlimp );
			return;
		}

		Spent = true;
		var left = new List<(GameModel.Bloon Bloon, float Health)>();
		int pops = 1;
		foreach ( var child in Stats.Children ) Release( BloonKind.Stats( child ), IsBlimp && !swallowing ? 0 : damage - health, cantPop, left, ref pops, swallowing );
		BloonSpawner.Popped( Scene, pops );
		Unmarked( pops );
		if ( e.DamageInfo.Attacker is { } popper && popper.IsValid() ) popper.GetComponent<Tower>()?.Scored( pops );
		for ( int i = 0; i < left.Count; i++ )
		{
			if ( BloonKind.Showing( left[i].Bloon ) is not { } kind || GameObject.GetPrefab( kind.Prefab ) is not { } prefab ) continue;
			var child = prefab.Clone( new CloneConfig( WorldTransform, startEnabled: false ) );
			var bloon = child.GetComponent<Bloon>( true );
			bloon.Variant = left[i].Bloon.Id;
			bloon.startingHealth = left[i].Health;
			// Its health from the moment it is let out: another blast in the same moment hits what is left of it.
			(bloon.MaxHealth, bloon.Health) = (left[i].Bloon.Health * DamagePerLayer, left[i].Health * DamagePerLayer);
			bloon.Track = Track;
			bloon.Distance = MathF.Max( Distance - i * Spacing * BloonsTD6Mount.Scale, 0 );
			bloon.Travelled = Travelled - (Distance - bloon.Distance);
			bloon.tracks = tracks;
			(bloon.held, bloon.let, bloon.frozen, bloon.heldOverlay) = (held, let, frozen, heldOverlay);
			foreach ( var wear in wears ) if ( wear.Layers > 1 && !wear.Ends ) bloon.wears.Add( wear.Next() );
			if ( left[i].Bloon.Has( RegrowTag ) ) bloon.grownFrom = grownFrom ?? Stats.Id;
			child.Tags.Add( "removable" );
			child.Enabled = true;
			child.NetworkSpawn( true, null );
			born?.Add( bloon );
		}
		e.AcceptedDamage = Health;
	}

	/// <summary>
	/// What is left of a bloon let out by a pop, once the damage that popped its parent has carried over
	/// into it: itself, or what it lets out in turn. A blimp passes none of it on. As in the game, only the
	/// bloon hit is asked whether it can be popped: what carries over pops what is inside whatever it is.
	/// </summary>
	static void Release( GameModel.Bloon bloon, float damage, int cantPop, List<(GameModel.Bloon, float)> left, ref int pops, bool through = false )
	{
		if ( bloon is null ) return;
		if ( damage < bloon.Health )
		{
			left.Add( (bloon, bloon.Health - damage) );
			return;
		}
		pops++;
		foreach ( var child in bloon.Children ) Release( BloonKind.Stats( child ), bloon.Has( BloonKind.BlimpTag ) && !through ? 0 : damage - bloon.Health, cantPop, left, ref pops, through );
	}

	protected override void OnDeath( IDamageable.DeathEvent e ) => Popped( WorldPosition, Radius * 2, IsBlimp, Stats is { Health: > 1 } && !IsBlimp );

	protected override GameObject CreateRagdoll() => null;

	[Rpc.Broadcast( NetFlags.HostOnly | NetFlags.Unreliable )]
	static void Popped( Vector3 position, float size, bool blimp, bool ceramic )
	{
		var sounds = blimp ? Sounds.BlimpDestroyed : ceramic ? Sounds.CeramicDestroyed : Sounds.Pop;
		Sounds.Play( sounds, position );
		if ( !blimp ) PopEffect.Show( position, size );
	}

	[Rpc.Broadcast( NetFlags.HostOnly | NetFlags.Unreliable )]
	static void Dented( Vector3 position, bool blimp ) => Sounds.Play( blimp ? Sounds.BlimpHit : Sounds.CeramicHit, position );

	[Rpc.Broadcast( NetFlags.HostOnly | NetFlags.Unreliable )]
	static void Resisted( Vector3 position ) => Sounds.Play( Sounds.Resisted, position );
}
