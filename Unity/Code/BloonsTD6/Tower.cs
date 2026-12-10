using Sandbox;
using Unity.Base;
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
public abstract class Tower : BaseNpc, Component.IPressable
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

	// A tower kept by another that doesn't fly stands this far from it, in the game's units: the game has the
	// player say where.
	const float Leash = 20;

	// What is kept on the ground throws from this far up its height.
	const float ThrowFrom = 0.5f;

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

	internal GameModel.Tower Stats => Morphed >= 0 && Morphed < BloonsTD6Mount.Game.Built.Count ? BloonsTD6Mount.Game.Built[Morphed] : Own;

	// The tower it is when nothing has turned it into another.
	GameModel.Tower Own => TowerId is { } id ? BloonsTD6Mount.Game.Towers.GetValueOrDefault( id ) : null;

	/// <summary>
	/// The tower an ability has turned this one into, among those the game's model has made: none if -1.
	/// </summary>
	[Sync( SyncFlags.FromHost )] int Morphed { get; set; } = -1;

	/// <summary>
	/// What an ability has the tower look like for a while, if it does.
	/// </summary>
	[Sync( SyncFlags.FromHost )] string Guise { get; set; }
	TimeUntil unguised;
	TimeUntil itself;
	bool forGood;

	/// <summary>
	/// Turns the tower into another for a time, or for good if no time: or back, if into nothing.
	/// </summary>
	void Become( GameModel.Tower into, float seconds )
	{
		Morphed = into?.Built ?? -1;
		forGood = seconds <= 0;
		itself = seconds;
	}

	// How far along its paths a tower is: the furthest of the three.
	static int Tier( string id ) => id is not null && id.LastIndexOf( '-' ) is > 0 and var dash ? id[(dash + 1)..].Where( char.IsDigit ).Select( c => c - '0' ).DefaultIfEmpty( 0 ).Max() : 0;

	// When each weapon of the tower this is can next be used.
	readonly List<TimeUntil> ready = [];

	// When each of its abilities can next be used and till when it is in use, and when each weapon of one can be.
	readonly List<TimeUntil> cooled = [], used = [];
	readonly List<List<TimeUntil>> wielded = [];

	/// <summary>
	/// Which bloon in reach a tower attacks, as the game lets the player choose: the furthest along the
	/// track, the least far along, the nearest to the tower, or the strongest.
	/// </summary>
	public enum Priority { First, Last, Close, Strong, Submerge, Pursuit }

	[Property, ClientEditable, Group( "Tower" ), Sync( SyncFlags.FromHost )] public Priority Targeting { get; set; }

	/// <summary>
	/// The spot it fires at, once the player has set one, for a tower that can be aimed so: a mortar.
	/// </summary>
	[Sync( SyncFlags.FromHost )] public Vector3 AimPoint { get; set; }

	/// <summary>
	/// Whether the player has set the spot it fires at. Until then it aims at bloons as any tower does.
	/// </summary>
	[Sync( SyncFlags.FromHost )] public bool AimsAtPoint { get; set; }

	/// <summary>
	/// Whether the game lets the player pick a spot for it to fire at.
	/// </summary>
	public bool PicksPoint => (Stats?.Attacks.Any( a => a.AtPoint ) ?? false) || Stats is { Piloted: true };

	// The spot an attack fires at, if it fires at one now.
	Vector3? PointFor( GameModel.Attack attack ) => attack.ClosestTrack ? ClosestTrack( Reach( attack ) * BloonsTD6Mount.Scale ) : attack.AtPoint && AimsAtPoint ? AimPoint : null;

	/// <summary>
	/// Where a track comes nearest the tower, if it comes within a distance.
	/// </summary>
	Vector3? ClosestTrack( float range )
	{
		Vector3? best = null;
		float nearest = range;
		foreach ( var track in Scene.GetAll<BloonTrack>() )
		{
			if ( track.Points.Count < 2 ) continue;
			float along = track.NearestDistance( WorldPosition, out float away );
			if ( away > nearest ) continue;
			nearest = away;
			best = track.PointAt( along, out _ );
		}
		return best;
	}

	// Whether there are bloons about for what fires at a spot to fire at: it fires only while there are.
	bool BloonsAbout() => Scene.GetAll<Bloon>().Any( b => b.Stats is not null && !b.Spent && !b.Dying && b.Track.IsValid() );

	// Whether one bloon is to be attacked before another.
	bool Before( Bloon bloon, Bloon other, Vector3 from )
	{
		switch ( Targeting )
		{
			case Priority.Last: return bloon.Travelled < other.Travelled;
			case Priority.Close: return bloon.WorldPosition.WithZ( 0 ).DistanceSquared( from.WithZ( 0 ) ) < other.WorldPosition.WithZ( 0 ).DistanceSquared( from.WithZ( 0 ) );
			case Priority.Strong:
				float mine = BloonKind.Strength( bloon.Stats ), theirs = BloonKind.Strength( other.Stats );
				return mine > theirs || (mine == theirs && bloon.Travelled > other.Travelled);
			default: return bloon.Travelled > other.Travelled;
		}
	}

	/// <summary>
	/// Whether the tower uses what it can do now and then, such as call down a storm, as soon as it can and
	/// there is a bloon to use it on.
	/// </summary>
	[Property, ClientEditable, Group( "Abilities" ), Title( "Use By Itself" ), ShowIf( nameof( HasAbilities ), true ), Sync( SyncFlags.FromHost )] public bool UsesAbilities { get; set; } = true;

	/// <summary>
	/// Ticking one uses that ability now, if it is ready: a button. Pressing the tower uses the first that is.
	/// </summary>
	[Property, ClientEditable, Group( "Abilities" ), Title( "Use First Now" ), ShowIf( nameof( HasAbilities ), true )]
	public bool UseFirst { get => false; set => Ask( 0, value ); }

	[Property, ClientEditable, Group( "Abilities" ), Title( "Use Second Now" ), ShowIf( nameof( HasSecondAbility ), true )]
	public bool UseSecond { get => false; set => Ask( 1, value ); }

	[Property, ClientEditable, Group( "Abilities" ), Title( "Use Third Now" ), ShowIf( nameof( HasThirdAbility ), true )]
	public bool UseThird { get => false; set => Ask( 2, value ); }

	// Which of the ability rows apply: the inspector hides the others.
	[Hide] public bool HasAbilities => AbilityCount > 0;
	[Hide] public bool HasSecondAbility => AbilityCount > 1;
	[Hide] public bool HasThirdAbility => AbilityCount > 2;
	int AbilityCount => Stats?.Abilities.Count() ?? 0;

	/// <summary>
	/// Each ability and whether it is ready, or how many seconds until it is.
	/// </summary>
	[Property, ClientEditable, ReadOnly, Group( "Abilities" ), Title( "Ready" ), ShowIf( nameof( HasAbilities ), true ), Sync( SyncFlags.FromHost )]
	public string Readiness { get; set; } = "";

	// The abilities asked for by hand, a bit each, until they are used.
	int asked;

	void Ask( int ability, bool use )
	{
		if ( use && Networking.IsHost ) asked |= 1 << ability;
	}

	/// <summary>
	/// A bloon is about to get away: every tower with an ability the game sets off then, such as Bomb Blitz, uses it
	/// if it is ready. Whether any will.
	/// </summary>
	internal static bool Leaking( Scene scene )
	{
		if ( !Networking.IsHost ) return false;
		bool any = false;
		foreach ( var tower in scene.GetAll<Tower>() )
		{
			if ( tower.Stats is not { } stats ) continue;
			for ( int i = 0; i < stats.Abilities.Length && i < tower.cooled.Count; i++ )
			{
				if ( !stats.Abilities[i].OnLeak || !tower.cooled[i] ) continue;
				tower.asked |= 1 << i;
				any = true;
			}
		}
		return any;
	}

	[Rpc.Host]
	internal void AskFirstReady()
	{
		for ( int i = 0; i < cooled.Count; i++ )
		{
			if ( !cooled[i] ) continue;
			asked |= 1 << i;
			return;
		}
	}

	/// <summary>
	/// The layers of bloons it has popped.
	/// </summary>
	[Property, ClientEditable, ReadOnly, Group( "Tower" ), Sync( SyncFlags.FromHost )] public int Pops { get; set; }

	/// <summary>
	/// What selling it gives back, while a spawner charges for towers.
	/// </summary>
	[Property, ClientEditable, ReadOnly, Group( "Tower" ), Title( "Sells For" )]
	public string SellsFor
	{
		get => $"${Worth:n0}";
		set { }
	}

	/// <summary>
	/// Ticking it sells the tower: a button.
	/// </summary>
	[Property, ClientEditable, Group( "Tower" ), Title( "Sell Now" )]
	public bool SellNow
	{
		get => false;
		set { if ( value && Networking.IsHost ) AskSell(); }
	}

	/// <summary>
	/// The cash paid for its upgrades.
	/// </summary>
	[Sync( SyncFlags.FromHost )] public int Spent { get; set; }

	// The share of what a tower cost that the game gives back for it.
	const float SoldFor = 0.7f;

	/// <summary>
	/// The cash it sells for.
	/// </summary>
	internal int Worth => (int)MathF.Round( Spent * SoldFor );

	internal void Scored( int pops )
	{
		if ( Networking.IsHost && pops > 0 ) Pops += pops;
	}

	// What the game's menu for a tower asks of it, from whoever is looking at it.
	[Rpc.Host]
	internal void AskAbility( int ability )
	{
		if ( ability >= 0 && ability < cooled.Count ) asked |= 1 << ability;
	}

	[Rpc.Host]
	internal void AskTargeting( int step )
	{
		// Choosing whom to attack gives up the spot it was set to fire at.
		AimsAtPoint = false;
		// Only a submarine that can go down has going down among its choices, and only a helicopter that can chase, chasing.
		var kinds = Enum.GetValues<Priority>().Where( p => p switch { Priority.Submerge => Stats is { Submerges: true }, Priority.Pursuit => Stats is { Pursues: true }, _ => true } ).ToArray();
		int now = Math.Max( Array.IndexOf( kinds, Targeting ), 0 );
		Targeting = kinds[((now + step) % kinds.Length + kinds.Length) % kinds.Length];
	}

	/// <summary>
	/// Sets the spot it fires at, as the game's "Set Target" does: kept within its reach if the game keeps it so.
	/// </summary>
	[Rpc.Host]
	internal void AskPoint( Vector3 at )
	{
		// A helicopter is sent there, wherever that is.
		if ( Stats is { Piloted: true } && !Stats.Attacks.Any( a => a.AtPoint ) )
		{
			AimPoint = at;
			AimsAtPoint = true;
			return;
		}
		if ( Stats?.Attacks.FirstOrDefault( a => a.AtPoint ) is not { } attack ) return;
		if ( attack.Point.InReach )
		{
			float reach = Reach( attack ) * BloonsTD6Mount.Scale;
			var away = (at - WorldPosition).WithZ( 0 );
			if ( away.Length > reach ) at = (WorldPosition + away.Normal * reach).WithZ( at.z );
		}
		AimPoint = at;
		AimsAtPoint = true;
	}

	[Rpc.Host]
	internal void AskSell()
	{
		if ( BloonSpawner.Charging( Scene ) is { } spawner ) spawner.Cash += Worth;
		GameObject.Destroy();
	}

	// A tap of use is for the first ability that is ready; held, it frees the cursor for the tower's menu.
	bool IPressable.Press( IPressable.Event e ) => false;

	bool IPressable.CanPress( IPressable.Event e ) => false;

	IPressable.Tooltip? IPressable.GetTooltip( IPressable.Event e ) => null;

	/// <summary>
	/// What the game calls the abilities this has.
	/// </summary>
	[Property, ClientEditable, ReadOnly, Group( "Abilities" ), Title( "Has" ), ShowIf( nameof( HasAbilities ), true )]
	public string Abilities
	{
		get => Stats is { } tower ? string.Join( ", ", tower.Abilities.Select( a => a.Name ) ) : "";
		set { }
	}
	string armed, shown;
	OutlineMark outlineMark;
	int armedMorph = -1;
	string[] armedAbilities = [];
	// The time left on each ability of the forms it has morphed from, by name.
	readonly Dictionary<string, (TimeUntil Cooled, TimeUntil Used)> kept = [];
	string idle, attack, fall, placement;
	// The model's clips in the order of its animation controller's states, which the game's weapons name by number.
	string[] clips = [];
	// The clip each state the game names by number plays, as the model's controller has them.
	string[] states = [];

	/// <summary>
	/// Whether something has picked the tower up and is carrying it. It hangs as the game has it fall, and
	/// lands as the game has it placed.
	/// </summary>
	[Sync( SyncFlags.FromHost )] bool Lifted { get; set; }
	bool lifted;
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

	/// <summary>
	/// A tower this one keeps by it, which attacks for itself: a beast, a spirit.
	/// </summary>
	sealed class Helper
	{
		public GameModel.Tower Stats;
		public GameObject Shown;
		public SkinnedModelRenderer Body;
		public string Idle, Attack;
		public bool Attacking;

		// Whether it stands on the ground as an object of its own, which only the host makes.
		public bool Free;
		public float Round, Throws;
		public TimeSince Animated;
		public TimeUntil Falls;
		public readonly List<TimeUntil> Ready = [];

		// The tower it is kept by, the beast of another handler it has joined, and the strength others have
		// given it by joining it.
		// Where it waits about its tower while there is nothing for it to go for, and when it next moves.
		public Vector3 Waits;
		public TimeUntil Shifts;

		public Tower Of;
		public Helper LentTo;
		public int Given;
	}

	// How near a beast is brought to another of its kind to join it, in the game's units, and how much bigger
	// a beast at its strongest is shown.
	const float Joins = 8, Grows = 0.5f;

	static readonly Dictionary<(GameModel.Tower, int), GameModel.Tower> powered = [];

	// A beast as strong as those that joined it have made it.
	static GameModel.Tower Strong( Helper helper )
	{
		if ( helper.Given <= 0 || helper.Stats.Pet is not { } pet ) return helper.Stats;
		var key = (helper.Stats, pet.Base + helper.Given);
		if ( !powered.TryGetValue( key, out var stats ) ) powered[key] = stats = GameModel.Powered( helper.Stats, key.Item2 );
		return stats;
	}

	// Where a beast is: one that flies is where its handler is.
	static Vector3 Stands( Helper helper ) => helper.Free && helper.Shown.IsValid() ? helper.Shown.WorldPosition : helper.Of.WorldPosition;

	/// <summary>
	/// A beast brought to a stronger one of its kind, of another handler, joins it: it is gone, and the other
	/// is as much stronger as the game says, up to the most it can be. Its handler has it back when it is
	/// picked up, or when the other is gone.
	/// </summary>
	void Join()
	{
		foreach ( var mine in helpers )
		{
			if ( mine.Stats.Pet is not { } pet ) continue;
			if ( mine.LentTo is { } lent )
			{
				if ( Lifted || !lent.Of.IsValid() || !lent.Of.helpers.Contains( lent ) ) Unjoin( mine );
				continue;
			}
			if ( mine.Given > 0 || (mine.Free && !mine.Shown.IsValid()) ) continue;
			foreach ( var other in Scene.GetAllComponents<Tower>() )
			{
				if ( other == this || mine.LentTo is not null ) continue;
				foreach ( var theirs in other.helpers )
				{
					if ( theirs.Stats.Pet is not { } into || into.Path != pet.Path || theirs.LentTo is not null || (theirs.Free && !theirs.Shown.IsValid()) ) continue;
					if ( into.Base + theirs.Given >= into.Max || into.Base < pet.Base ) continue;
					// Of two as strong, one joins the other.
					if ( into.Base == pet.Base && other.GameObject.Id.CompareTo( GameObject.Id ) > 0 ) continue;
					if ( Stands( mine ).Distance( Stands( theirs ) ) > Joins * BloonsTD6Mount.Scale ) continue;
					mine.LentTo = theirs;
					theirs.Given += pet.Base;
					if ( mine.Free ) mine.Shown.Destroy();
					else if ( mine.Shown.IsValid() ) mine.Shown.Enabled = false;
					Size( theirs );
					break;
				}
			}
		}
	}

	void Unjoin( Helper mine )
	{
		var lent = mine.LentTo;
		mine.LentTo = null;
		lent.Given = Math.Max( lent.Given - mine.Stats.Pet.Base, 0 );
		Size( lent );
		if ( !mine.Free )
		{
			if ( mine.Shown.IsValid() ) mine.Shown.Enabled = true;
			return;
		}
		if ( BloonsTD6Mount.ModelOf( BloonsTD6Mount.BodyOf( mine.Stats ) ) is { } path && Model.Load( path ) is { IsError: false } model )
			mine.Shown = Companion.Stand( mine.Stats.Id, model, WorldPosition + WorldRotation.Forward * (Leash * BloonsTD6Mount.Scale), WorldRotation );
	}

	// The kind of beast that is a fish, how often a map is looked over for water, and how near water a fish is in it.
	const int Fish = 0;
	const float LooksForWater = 2, InWater = 8;
	static TimeUntil looked;
	static bool anyWater;

	/// <summary>
	/// Whether a beast is a fish out of water: the game has it placed in water, so where a map has any, it
	/// does nothing until it is put in some. A map with none lets it be anywhere.
	/// </summary>
	bool Dry( Helper beast )
	{
		if ( beast.Stats.Pet is not { Path: Fish } || !beast.Free || !beast.Shown.IsValid() ) return false;
		if ( looked )
		{
			looked = LooksForWater;
			anyWater = Scene.FindAllWithTag( "water" ).Any();
		}
		if ( !anyWater ) return false;
		var at = beast.Shown.WorldPosition;
		return !Scene.Trace.Sphere( InWater, at, at + Vector3.Up ).HitTriggersOnly().WithTag( "water" ).Run().Hit;
	}

	// When a tower next looks whether it stands on ice, and the ice it stands on.
	TimeUntil iceLooked;
	GameObject ice;
	string iceShown;

	/// <summary>
	/// A tower in water stands on ice where a tower that freezes water reaches it, or it is one: the ice of the one
	/// that shows first where two meet.
	/// </summary>
	void Freeze()
	{
		if ( !iceLooked ) return;
		iceLooked = LooksForWater;
		string wanted = null;
		float high = 0;
		if ( !lifted && Scene.FindAllWithTag( "water" ).Any() && Scene.Trace.Sphere( InWater, WorldPosition, WorldPosition + Vector3.Up ).HitTriggersOnly().WithTag( "water" ).Run().Hit )
		{
			int best = int.MinValue;
			foreach ( var other in Scene.GetAll<Tower>() )
			{
				if ( other.Stats?.Freezes is not { } freezes || other.lifted ) continue;
				if ( other != this && other.WorldPosition.WithZ( 0 ).Distance( WorldPosition.WithZ( 0 ) ) > freezes.Radius * BloonsTD6Mount.Scale ) continue;
				if ( freezes.Priority > best ) (best, wanted, high) = (freezes.Priority, freezes.Ice, freezes.Height);
			}
		}
		if ( wanted == iceShown && (wanted is null || ice.IsValid()) ) return;
		iceShown = wanted;
		if ( ice.IsValid() ) ice.Destroy();
		ice = wanted is null ? null : Wear( wanted, high * BloonsTD6Mount.Scale );
	}

	readonly List<(GameObject Ring, float Drawn)> ranged = [];
	float rangedAt;

	/// <summary>
	/// What is drawn round the tower as wide as it reaches is drawn wider as it reaches further: the Inferno Ring's
	/// fire, the ice round an Arctic Wind.
	/// </summary>
	void Widen()
	{
		if ( ranged.Count == 0 || Stats is not { } tower ) return;
		float reach = tower.Range * reaches + further;
		if ( MathF.Abs( reach - rangedAt ) < 0.01f ) return;
		rangedAt = reach;
		foreach ( var (ring, drawn) in ranged )
		{
			if ( ring.IsValid() ) ring.LocalScale = reach / drawn;
		}
	}

	// A beast is shown bigger the stronger others have made it.
	static void Size( Helper beast )
	{
		if ( !beast.Shown.IsValid() || beast.Stats.Pet is not { } pet || pet.Max <= pet.Base ) return;
		beast.Shown.WorldScale = 1 + Grows * Math.Clamp( beast.Given / (float)(pet.Max - pet.Base), 0, 1 );
	}

	readonly List<Helper> helpers = [];

	/// <summary>
	/// Where each tower this one keeps is from it, and the way it faces.
	/// </summary>
	[Sync( SyncFlags.FromHost )] NetList<Vector3> Kept { get; set; } = new();
	[Sync( SyncFlags.FromHost )] NetList<Rotation> Faced { get; set; } = new();

	/// <summary>
	/// The towers its projectiles have made, which follow those it keeps: which each is, among those the game's
	/// model has projectiles make.
	/// </summary>
	[Sync( SyncFlags.FromHost )] NetList<int> Raised { get; set; } = new();

	// How many of the towers it has are ones it keeps for good.
	int keeps;

	protected override void OnStart()
	{
		if ( Networking.IsHost ) Faction = MonkeyFaction;
		base.OnStart();
	}

	protected override void SetupRelationships()
	{
		base.SetupRelationships();
		SetRelationship( Bloon.BloonFaction, Disposition.Hostile );
		SetRelationship( Factions.Enemy, Disposition.Hostile );
	}

	/// <summary>
	/// Puts on the model of the tower this is, and finds the animations it stands and attacks with.
	/// </summary>
	void Show( GameModel.Tower tower )
	{
		shown = tower.Id + Guise;
		if ( !Renderer.IsValid() ) return;
		// A tower that turns apart from what it stands on is the part that turns: the rest stays as it was put.
		if ( BloonsTD6Mount.ModelOf( Guise ?? BloonsTD6Mount.BodyOf( tower ) ) is { } path && Model.Load( path ) is { IsError: false } model ) Renderer.Model = model;
		foreach ( var part in parts ) part.Destroy();
		parts.Clear();
		foreach ( var child in GameObject.Children.ToArray() )
		{
			if ( child.Name == Pictured && !child.Flags.Contains( GameObjectFlags.NotSaved ) ) child.Destroy();
		}
		still = null;
		if ( Guise is null && BloonsTD6Mount.BodyOf( tower ) != tower.Display ) still = Wear( tower.Display, 0 );
		for ( int i = 0; i < tower.Parts.Length; i++ )
		{
			// Right, ahead and up, as where it throws from is.
			var off = i < tower.PartsAt.Length ? tower.PartsAt[i] : Vector3.Zero;
			Wear( tower.Parts[i], 0, new Vector3( off.y, off.x, off.z ) * BloonsTD6Mount.Scale );
		}
		aircraft = Wear( tower.Aircraft, Flies * BloonsTD6Mount.Scale );
		ranged.Clear();
		foreach ( var (display, drawn) in tower.Ranged )
		{
			if ( Wear( display, 0 ) is { } ring ) ranged.Add( (ring, drawn) );
		}
		rangedAt = 0;
		Keep( tower );
		// What it is picked up and stands by takes in what it stands on, or it would sink into the ground by that much.
		if ( still.IsValid() && still.GetComponent<SkinnedModelRenderer>() is { Model: { } stood } && Renderer.Model is { } turned && GetComponent<BoxCollider>() is { } box )
		{
			var whole = turned.Bounds.AddBBox( stood.Bounds.Translate( still.LocalPosition ) );
			(box.Center, box.Scale) = (whole.Center, whole.Size);
		}
		if ( Renderer.Model is not { } worn ) return;

		var names = Enumerable.Range( 0, worn.AnimationCount ).Select( worn.GetAnimationName ).ToArray();
		attack = names.FirstOrDefault( n => Has( n, "Attack" ) && !Has( n, "Idle" ) );
		clips = names;
		states = worn.GetData<UnityMotions>()?.States ?? [];
		idle = Resting( worn );
		fall = names.FirstOrDefault( n => Has( n, "Fall" ) );
		placement = names.FirstOrDefault( n => Has( n, "Placement" ) );
		Renderer.UseAnimGraph = false;
		Rest();
		lifted = false;
	}

	/// <summary>
	/// Makes the towers this one keeps by it: what flies starts over the tower, what doesn't is stood round it.
	/// </summary>
	void Keep( GameModel.Tower tower )
	{
		foreach ( var old in helpers )
		{
			if ( old.LentTo is not null && old.Stats.Pet is { } pet )
			{
				old.LentTo.Given = Math.Max( old.LentTo.Given - pet.Base, 0 );
				Size( old.LentTo );
			}
			old.Shown?.Destroy();
		}
		helpers.Clear();
		if ( Networking.IsHost )
		{
			Kept.Clear();
			Faced.Clear();
			Raised.Clear();
		}
		keeps = tower.Helpers.Length;
		for ( int i = 0; i < tower.Helpers.Length; i++ )
		{
			var stats = tower.Helpers[i];
			var away = WorldRotation * Rotation.FromYaw( 360f * i / tower.Helpers.Length );
			if ( Networking.IsHost )
			{
				Kept.Add( Vector3.Zero );
				Faced.Add( away );
			}
			Add( stats, WorldPosition + away.Forward * (Leash * BloonsTD6Mount.Scale), away );
		}
	}

	protected override void OnDestroy()
	{
		base.OnDestroy();
		Uproot();
		LetGoScrap();
		if ( !Networking.IsHost ) return;
		foreach ( var helper in helpers )
		{
			if ( helper.LentTo is not null && helper.Stats.Pet is { } pet )
			{
				helper.LentTo.Given = Math.Max( helper.LentTo.Given - pet.Base, 0 );
				Size( helper.LentTo );
			}
			if ( helper.Free && helper.Shown.IsValid() ) helper.Shown.Destroy();
		}
	}

	/// <summary>
	/// Makes one more tower of this one's, and shows it: one that flies with this tower, one that stands on the
	/// ground as an object of its own, at a place, where it can be picked up and moved.
	/// </summary>
	Helper Add( GameModel.Tower stats, Vector3 at, Rotation facing )
	{
		// One that flies or goes round the tower is part of it, drawn with it and solid to nothing: one that circled as a
		// thing of its own (Adora's Ball of Light) swept its body through her and pushed her about whenever she was loose.
		var helper = new Helper { Stats = stats, Free = stats.Flies is null && stats.Circles is null, Of = this };
		helpers.Add( helper );
		if ( helper.Free && !Networking.IsHost ) return helper;
		if ( BloonsTD6Mount.ModelOf( stats.Aircraft ?? BloonsTD6Mount.BodyOf( stats ) ) is not { } path || Model.Load( path ) is not { IsError: false } model ) return helper;
		if ( helper.Free )
		{
			helper.Shown = Companion.Stand( stats.Id, model, at, facing );
			helper.Throws = Companion.Lift( model ) + model.Bounds.Mins.z + model.Bounds.Size.z * ThrowFrom;
			return helper;
		}
		helper.Shown = new GameObject( GameObject, true, "Helper" );
		helper.Shown.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		helper.Body = helper.Shown.AddComponent<SkinnedModelRenderer>();
		helper.Body.Model = model;
		helper.Body.UseAnimGraph = false;
		UnityMotionPlayer.Follow( helper.Body );
		helper.Throws = model.Bounds.Mins.z + model.Bounds.Size.z * ThrowFrom;
		var names = Enumerable.Range( 0, model.AnimationCount ).Select( model.GetAnimationName ).ToArray();
		helper.Attack = names.FirstOrDefault( n => Has( n, "Attack" ) && !Has( n, "Idle" ) );
		helper.Idle = Resting( model ) ?? names.FirstOrDefault();
		Rest( helper );
		return helper;
	}

	/// <summary>
	/// Stands a tower where a projectile of this one's made it, for as long as it lasts. Where the projectile
	/// can make one of several, it makes the first that can pop the bloon nearest where it ended: the one for
	/// bloons with a shell, if that bloon has one.
	/// </summary>
	internal void Raise( GameModel.Tower[] choices, Vector3 at )
	{
		if ( !Networking.IsHost || choices.Length == 0 ) return;
		var stats = choices[0];
		if ( choices.Length > 1 )
		{
			Bloon near = null;
			foreach ( var bloon in Scene.GetAll<Bloon>() )
			{
				if ( bloon.Stats is not null && !bloon.Spent && (near is null || bloon.WorldPosition.DistanceSquared( at ) < near.WorldPosition.DistanceSquared( at )) ) near = bloon;
			}
			if ( near is not null )
			{
				bool Pops( GameModel.Tower tower ) => tower.Attacks.Any( a => a.Weapons.Any( w => (Stopped( w.Projectile, 0 ) & near.Stats.Immune) == 0 ) );
				bool shelled = near.IsBlimp || near.Stats.Has( BloonKind.ShellTag );
				stats = (shelled && Pops( choices[0] ) ? choices[0] : null) ?? choices.Skip( 1 ).FirstOrDefault( Pops ) ?? choices.FirstOrDefault( Pops ) ?? choices[0];
			}
			else stats = choices[1];
		}
		if ( stats.Built < 0 ) return;
		Kept.Add( (at - WorldPosition).WithZ( 0 ) );
		Faced.Add( WorldRotation );
		Raised.Add( stats.Built );
		var helper = Add( stats, at.WithZ( WorldPosition.z ), WorldRotation );
		helper.Falls = stats.Lasts > 0 ? stats.Lasts : float.MaxValue;
	}

	/// <summary>
	/// Keeps the towers shown in step with those the host has made, and takes down those whose time is up.
	/// </summary>
	void Tend()
	{
		if ( Networking.IsHost )
		{
			for ( int i = helpers.Count - 1; i >= keeps; i-- )
			{
				// One that was taken away is gone for good.
				if ( !helpers[i].Falls && !(helpers[i].Free && !helpers[i].Shown.IsValid()) ) continue;
				helpers[i].Shown?.Destroy();
				helpers.RemoveAt( i );
				Kept.RemoveAt( i );
				Faced.RemoveAt( i );
				Raised.RemoveAt( i - keeps );
			}
			return;
		}

		var built = BloonsTD6Mount.Game.Built;
		bool same = helpers.Count == keeps + Raised.Count;
		for ( int i = 0; same && i < Raised.Count; i++ ) same = helpers[keeps + i].Stats.Built == Raised[i];
		if ( same ) return;
		for ( int i = helpers.Count - 1; i >= keeps; i-- )
		{
			helpers[i].Shown?.Destroy();
			helpers.RemoveAt( i );
		}
		foreach ( int made in Raised )
		{
			if ( made >= 0 && made < built.Count ) Add( built[made], WorldPosition, WorldRotation );
		}
	}

	static void Rest( Helper helper )
	{
		helper.Attacking = false;
		if ( helper.Idle is null ) return;
		helper.Body.Sequence.Name = helper.Idle;
		helper.Body.Sequence.Looping = true;
	}

	// How fast what goes round a tower goes, in degrees a second, and how often it hits what it is on: the game's
	// model gives neither, and its own code turns a Glaive Lord's glaives half a turn a second, each spinning the
	// other way four times as fast. They go round on the ground, raised only as far as their own prefab lifts them.
	const float OrbitTurns = 180, OrbitSpins = -4, OrbitHits = 0.1f;
	readonly List<GameObject> orbiting = [];
	GameModel.Projectile orbits;
	float orbitTurned;
	TimeUntil orbitHit;

	// Shows what goes round the tower, and has it hit the bloons it meets.
	void Orbit()
	{
		var round = Stats?.Orbited;
		if ( round?.Thrown != orbits )
		{
			orbits = round?.Thrown;
			foreach ( var gone in orbiting ) gone.Destroy();
			orbiting.Clear();
			for ( int i = 0; round is { } made && i < made.Count; i++ )
			{
				var one = new GameObject( GameObject, true, "Orbit" );
				one.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
				if ( BloonsTD6Mount.ModelOf( made.Thrown.Display ) is { } path && Model.Load( path ) is { IsError: false } drawn ) UnityMotionPlayer.Draw( one, drawn );
				else GameEffect.Make( made.Thrown.Display, one );
				orbiting.Add( one );
			}
		}
		if ( round is not { } goes ) return;
		orbitTurned += OrbitTurns * Time.Delta;
		bool hits = Networking.IsHost && orbitHit;
		if ( hits ) orbitHit = OrbitHits;
		for ( int i = 0; i < orbiting.Count; i++ )
		{
			var at = WorldPosition + Rotation.FromYaw( orbitTurned + 360f * i / orbiting.Count ).Forward * (goes.Out * BloonsTD6Mount.Scale);
			orbiting[i].WorldPosition = at;
			orbiting[i].WorldRotation = Rotation.FromYaw( orbitTurned * OrbitSpins );
			if ( hits && goes.Thrown.Damages ) Projectile.Graze( GameObject, goes.Thrown, at );
		}
	}

	/// <summary>
	/// Where a tower this one keeps is.
	Vector3 Where( int index ) => helpers[index] is { Free: true, Shown: var stood } ? (stood.IsValid() ? stood.WorldPosition : WorldPosition)
		: WorldPosition + (index < Kept.Count ? Kept[index] : Vector3.Zero) + Vector3.Up * (Flies * BloonsTD6Mount.Scale);

	/// <summary>
	/// What a projectile can't pop, or what the first thing it makes that does damage can't.
	/// </summary>
	static int Stopped( GameModel.Projectile projectile, int depth )
	{
		if ( projectile.Damages || depth > 4 ) return projectile.CantPop;
		foreach ( var made in projectile.Makes )
		{
			if ( made.Projectile.Damages || made.Projectile.Makes.Count > 0 ) return Stopped( made.Projectile, depth + 1 );
		}
		return projectile.CantPop;
	}

	/// <summary>
	/// Shows another of the game's models with the tower: one that moves by itself, or an effect that plays
	/// for as long as the tower stands.
	/// </summary>
	GameObject Wear( string guid, float height, Vector3 offset = default )
	{
		GameObject part = null;
		if ( BloonsTD6Mount.ModelOf( guid ) is { } path && Model.Load( path ) is { IsError: false } model )
		{
			part = new GameObject( GameObject, true, "Part" );
			part.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
			var body = part.AddComponent<SkinnedModelRenderer>();
			body.Model = model;
			body.UseAnimGraph = false;
			UnityMotionPlayer.Follow( body );
			if ( model.AnimationCount > 0 )
			{
				body.Sequence.Name = Resting( model ) ?? model.GetAnimationName( 0 );
				body.Sequence.Looping = true;
			}
		}
		else part = GameEffect.Make( guid, GameObject );
		if ( part is null ) return null;
		part.LocalPosition = Vector3.Up * height + offset;
		if ( part.GetComponent<SkinnedModelRenderer>() is { Model: { } worn } && Companion.Lift( worn ) is > 0 and var lift )
		{
			part.LocalPosition += Vector3.Up * lift;
			part.AddComponent<FaceCamera>();
		}
		parts.Add( part );
		return part;
	}

	static bool Has( string name, string part ) => name.Contains( part, StringComparison.OrdinalIgnoreCase );

	/// <summary>
	/// The clip a state the game names plays: by the model's controller where it has one, else by the state's place
	/// among the clips, if that is an attack.
	/// </summary>
	string Played( int state )
	{
		if ( state <= 0 ) return null;
		if ( states.Length > 0 ) return state < states.Length && states[state].Length > 0 && clips.Contains( states[state] ) ? states[state] : null;
		return state < clips.Length && !Has( clips[state], "Idle" ) && !Has( clips[state], "Placement" ) ? clips[state] : null;
	}

	// The clip a model's controller plays for a state, or failing one, the clip in that place.
	static string Stated( Model model, int state )
	{
		var names = Enumerable.Range( 0, model.AnimationCount ).Select( model.GetAnimationName ).ToArray();
		if ( model.GetData<UnityMotions>()?.States is { Length: > 0 } states ) return state < states.Length && names.Contains( states[state] ) ? states[state] : null;
		return state < names.Length ? names[state] : null;
	}

	static string Resting( Model model )
	{
		var names = Enumerable.Range( 0, model.AnimationCount ).Select( model.GetAnimationName ).ToArray();
		return names.FirstOrDefault( n => Has( n, "Idle" ) && !Has( n, "Attack" ) ) ?? names.FirstOrDefault( n => Has( n, "Idle" ) );
	}

	TimeSince moved;
	bool loose;

	// The base fixes the body of what was let go where it is: a tower falls from there instead.
	protected override void OnCarryStopped( GameObject carrier )
	{
		base.OnCarryStopped( carrier );
		if ( Networking.IsHost && !PhysicsCarrier.IsValid() && GetComponent<Rigidbody>() is { } body ) body.MotionEnabled = true;
	}

	// Let go, a tower falls, comes to rest and is fixed again where it landed.
	protected override void OnFixedUpdate()
	{
		if ( PhysicsCarrier.IsValid() ) moved = 0;
		else Companion.Settle( this, ref moved, ref loose );
	}

	void Rest()
	{
		attacking = false;
		Renderer.Sequence.PlaybackRate = 1;
		if ( idle is null ) return;
		Renderer.Sequence.Name = idle;
		Renderer.Sequence.Looping = true;
	}

	protected override void OnUpdate()
	{
		GameMenu.Ensure( Scene );
		base.OnUpdate();
		outlineMark ??= new( GameObject );
		outlineMark.Update();
		if ( Stats is { } tower && tower.Id + Guise != shown ) Show( tower );
		Freeze();
		Widen();
		Grow();
		Scrap();
		if ( Networking.IsHost ) Ending();
		Loop();
		// Let go, it is still in the air until it has fallen and come to rest.
		if ( Networking.IsHost ) Lifted = PhysicsCarrier.IsValid() || GetComponent<Rigidbody>() is { MotionEnabled: true, Velocity.Length: > Companion.Airborne };
		if ( Lifted != lifted && Renderer.IsValid() )
		{
			lifted = Lifted;
			// The game has a tower drop into place: in the air it hangs as that begins, and landed it plays it out.
			if ( (placement ?? fall) is { } lands )
			{
				attacking = !lifted;
				Renderer.Sequence.Name = lands;
				Renderer.Sequence.Looping = false;
				Renderer.Sequence.Time = 0;
				Renderer.Sequence.PlaybackRate = lifted ? 0 : 1;
			}
			else if ( !lifted ) Rest();
		}
		if ( attacking && Renderer.IsValid() && Renderer.Sequence.IsFinished ) Rest();
		if ( still.IsValid() ) still.WorldRotation = Rotation.Identity;
		Tend();
		Orbit();
		for ( int i = 0; i < helpers.Count; i++ )
		{
			var helper = helpers[i];
			if ( Networking.IsHost && helper.Stats.Circles is { } circles )
			{
				// It goes round this tower, with the others that do spaced about it.
				helper.Round += circles.Turns * Time.Delta;
				var out_ = Rotation.FromYaw( helper.Round + 360f * i / helpers.Count ).Forward * (circles.Out * BloonsTD6Mount.Scale);
				if ( !helper.Free && i < Kept.Count ) (Kept[i], Faced[i]) = (out_, Rotation.FromYaw( helper.Round + 360f * i / helpers.Count + 90 ));
				else if ( helper.Shown.IsValid() && helper.Shown.GetComponent<Rigidbody>() is not { MotionEnabled: true } ) helper.Shown.WorldPosition = (WorldPosition + out_).WithZ( helper.Shown.WorldPosition.z );
			}
			else if ( Networking.IsHost && helper.Stats.Flies is { } roams && i < Kept.Count )
			{
				var (kept, faced) = (Kept[i], Faced[i]);
				Fly( roams, ref kept, ref faced, ref helper.Round, helper, i );
				(Kept[i], Faced[i]) = (kept, faced);
			}
			if ( !helper.Shown.IsValid() || helper.Free ) continue;
			helper.Shown.WorldPosition = Where( i );
			if ( i < Faced.Count ) helper.Shown.WorldRotation = Faced[i];
			if ( helper.Attacking && helper.Body.Sequence.IsFinished ) Rest( helper );
		}
		if ( !aircraft.IsValid() ) return;
		if ( Networking.IsHost && Stats?.Flies is { } flight )
		{
			var (flown, heading) = (Flown, Heading);
			Fly( flight, ref flown, ref heading, ref round );
			(Flown, Heading) = (flown, heading);
		}
		// The aircraft goes back to flying as it was once its attack has played.
		if ( aircraft.GetComponent<SkinnedModelRenderer>() is { Model: { } craft, Sequence: { Looping: false, IsFinished: true } } flying )
		{
			flying.Sequence.Name = Resting( craft ) ?? craft.GetAnimationName( 0 );
			flying.Sequence.Looping = true;
		}
		aircraft.WorldPosition = WorldPosition + Flown + Vector3.Up * (Flies * BloonsTD6Mount.Scale);
		aircraft.WorldRotation = Heading;
	}

	/// <summary>
	/// Moves what the tower flies or keeps in the air: a plane round its pad, and what hovers towards the bloon
	/// furthest along, as near as it stands off, or back to its tower when there is none. What keeps to its
	/// tower goes only for bloons no further from it than it reaches.
	/// </summary>
	// How far out of its tower something kept in the air waits, as a share of how far it goes for bloons, and
	// in the game's units where it goes any distance; how long it waits at a place, at the least and the
	// most; and how far apart those that go for one bloon keep, in the game's units.
	const float WaitsOut = 0.5f, WaitsWithin = 25, WaitsLeast = 1, WaitsMost = 3, KeepsApart = 8;

	void Fly( GameModel.Flight flight, ref Vector3 flown, ref Rotation heading, ref float round, Helper kept = null, int index = 0 )
	{
		float speed = flight.Speed * BloonsTD6Mount.Scale * (fasterFor ? 1 : flownFaster);
		if ( !flight.Hovers )
		{
			float radius = Circle * BloonsTD6Mount.Scale;
			round += speed / radius * Time.Delta;
			var away = new Vector3( MathF.Cos( round ), MathF.Sin( round ), 0 );
			flown = away * radius;
			heading = Rotation.LookAt( new Vector3( -away.y, away.x, 0 ) );
			return;
		}

		Bloon target = null;
		float reach = flight.Reach * BloonsTD6Mount.Scale;
		foreach ( var bloon in Scene.GetAll<Bloon>() )
		{
			// What it has hold of it doesn't go for again: it carries that to the next, or back to its tower.
			if ( bloon.Stats is null || bloon.Spent || !bloon.Track.IsValid() || bloon.IsCarried || bloon.IsTranced ) continue;
			if ( reach > 0 && bloon.WorldPosition.WithZ( 0 ).Distance( WorldPosition.WithZ( 0 ) ) > reach + bloon.Radius ) continue;
			if ( target is null || bloon.Travelled > target.Travelled ) target = bloon;
		}
		var goal = target is null ? Vector3.Zero : (target.WorldPosition - WorldPosition).WithZ( 0 );
		// A helicopter goes where the player sent it, or stays over its pad, unless it is set to chase the bloons:
		// the game's Follow Touch and Lock In Place, and Pursuit where it has that.
		if ( kept is null && Stats is { Piloted: true } && !(Targeting == Priority.Pursuit && Stats.Pursues) )
		{
			goal = AimsAtPoint ? (AimPoint - WorldPosition).WithZ( 0 ) : Vector3.Zero;
			var waits = goal - flown;
			if ( waits.Length > Near * BloonsTD6Mount.Scale ) flown += waits.Normal * MathF.Min( speed * Time.Delta, waits.Length );
			// It turns to what it shoots at.
			if ( target is not null ) heading = Rotation.LookAt( (target.WorldPosition - WorldPosition).WithZ( 0 ) - flown );
			else if ( waits.Length > Near * BloonsTD6Mount.Scale ) heading = Rotation.LookAt( waits );
			return;
		}
		if ( kept is not null )
		{
			// Those a tower keeps don't sit on one another: they wait at places of their own about it, moving
			// now and then, and come at a bloon from different sides.
			if ( kept.Shifts )
			{
				kept.Shifts = Game.Random.Float( WaitsLeast, WaitsMost );
				float within = (flight.Reach > 0 ? flight.Reach * WaitsOut : WaitsWithin) * BloonsTD6Mount.Scale;
				kept.Waits = Rotation.FromYaw( Game.Random.Float( 0, 360 ) ).Forward * (within * MathF.Sqrt( Game.Random.Float( 0.1f, 1 ) ));
			}
			goal = target is null ? kept.Waits : goal + Rotation.FromYaw( 360f * index / Math.Max( helpers.Count, 1 ) ).Forward * (KeepsApart * BloonsTD6Mount.Scale);
		}
		var to = goal - flown;
		float left = to.Length - (target is null ? 0 : flight.Stand * BloonsTD6Mount.Scale);
		if ( left > Near * BloonsTD6Mount.Scale ) flown += to.Normal * MathF.Min( speed * Time.Delta, left );
		if ( (target is not null || kept is not null) && to.Length > Near * BloonsTD6Mount.Scale ) heading = Rotation.LookAt( to );
		else if ( target is not null && kept is not null ) heading = Rotation.LookAt( (target.WorldPosition - WorldPosition).WithZ( 0 ) - flown );
	}

	protected override void Think()
	{
		if ( Morphed >= 0 && !forGood && itself ) Morphed = -1;
		if ( Guise is not null && unguised ) Guise = null;
		for ( int i = ending.Count - 1; i >= 0; i-- )
		{
			if ( !ending[i].At ) continue;
			var over = ending[i].Shows;
			ending.RemoveAt( i );
			Projectile.Shown( over.Asset, WorldPosition, WorldRotation, over.Lifespan, over.Scale );
		}
		if ( Stats is not { } tower ) return;
		if ( armed != tower.Id )
		{
			// A morph changes what it is, not what it was bought as: its abilities keep their time, each by its name
			// in the form it takes (a form that turns back would otherwise find its turning ready at once).
			bool morphing = armedMorph != Morphed;
			// What the game shows and plays as a tower is put down, and as it is upgraded.
			if ( Morphed < 0 && !morphing && tower.Lasts <= 0 )
			{
				var (seen, heard) = armed is null ? (tower.Placed, tower.PlacedSounds) : (tower.Upgraded, tower.UpgradedSounds);
				if ( seen is { } effect ) Projectile.Shown( effect.Asset, WorldPosition, WorldRotation, effect.Lifespan, effect.Scale );
				if ( heard.Length > 0 ) Projectile.Heard( heard[Game.Random.Next( heard.Length )], WorldPosition );
			}
			if ( morphing && armed is not null )
			{
				for ( int i = 0; i < cooled.Count && i < armedAbilities.Length; i++ ) kept[armedAbilities[i]] = (cooled[i], used[i]);
			}
			else kept.Clear();
			armed = tower.Id;
			armedMorph = Morphed;
			armedAbilities = tower.Abilities.Select( a => a.Name ).ToArray();
			ready.Clear();
			cooled.Clear();
			used.Clear();
			wielded.Clear();
			for ( int i = 0; i < armedAbilities.Length; i++ )
			{
				var (cool, use) = kept.TryGetValue( armedAbilities[i], out var times ) ? times : ((TimeUntil)tower.Abilities[i].FirstReady, (TimeUntil)0);
				cooled.Add( cool );
				used.Add( use );
				wielded.Add( [] );
			}
		}

		Help( tower );
		// A boss can stun it, or freeze it: then it does nothing.
		if ( !stunned ) return;
		var from = aircraft.IsValid() ? aircraft.WorldPosition : EyePosition;
		bool own = true;
		for ( int i = 0; i < tower.Abilities.Length; i++ )
		{
			var ability = tower.Abilities[i];
			if ( cooled.Count <= i )
			{
				cooled.Add( ability.FirstReady );
				used.Add( 0 );
				wielded.Add( [] );
			}
			bool byHand = (asked & 1 << i) != 0;
			bool begun = cooled[i] && ((byHand && Begin( tower, ability, from, true )) || (UsesAbilities && Begin( tower, ability, from, false )));
			if ( begun )
			{
				cooled[i] = ability.Cooldown * (1 + Bloon.Zones( Scene ).Cooldown);
				used[i] = ability.Lasts;
				wielded[i].Clear();
			}
			if ( !begun && used[i] ) continue;
			Wield( ability.Attacks, tower.Flies, wielded[i], from, -1 );
			own &= !ability.Instead;
		}
		asked = 0;
		if ( told )
		{
			told = Helped;
			string readiness = string.Join( " · ", tower.Abilities.Select( ( a, i ) => $"{a.Name}: {(cooled[i] ? "ready" : $"{MathF.Ceiling( cooled[i].Relative )}s")}" ) );
			if ( readiness != Readiness ) Readiness = readiness;
		}
		Burst( tower.Flies, from );
		if ( own ) Wield( tower.Attacks, tower.Flies, ready, from, -1 );
		for ( int i = 0; i < helpers.Count; i++ )
		{
			if ( (helpers[i].Free && !helpers[i].Shown.IsValid()) || helpers[i].LentTo is not null || Dry( helpers[i] ) ) continue;
			Wield( Strong( helpers[i] ).Attacks, helpers[i].Stats.Flies, helpers[i].Ready, Where( i ) + Vector3.Up * helpers[i].Throws, i );
		}
	}

	// What the towers near this one do for it: how much further it reaches, by a share and by so much, how much
	// as long it takes between attacks, how many more bloons what it throws goes through, and whether it sees
	// camo bloons.
	float reaches = 1, further, slower = 1, through, harder;
	bool leads;

	// How high above the ground what a plane drops is let go, in the game's units.
	const float DropsFrom = 60;

	// How many projectiles have left from the places the game gives for them, for taking the places in turn.
	int marked;

	// The most a weapon throws at once to make up for throws it had no time for.
	const int MostThrows = 8;

	// How far a beam goes that the game lets go on for ever, in the game's units: across one of its maps.
	const float Furthest = 300;

	readonly List<GameModel.Bonus> bonuses = [];

	// What has been thrown to this tower to help it, and until when.
	readonly List<(GameModel.Buff Does, TimeUntil Ends)> given = [];

	// How long a brew with no time of its own lasts: until well after the next is thrown.
	const float BrewLasts = 1.5f;

	// What an ability of this tower is doing for towers, and until when.
	readonly List<(GameModel.Buff Does, TimeUntil Ends)> lent = [];
	bool sees;

	// Until when a boss has it stunned.
	TimeUntil stunned;

	/// <summary>
	/// Stops it doing anything for a time, showing an effect on it, as a boss does.
	/// </summary>
	internal void Stun( float seconds, string effect )
	{
		if ( stunned.Relative >= seconds ) return;
		stunned = seconds;
		if ( !string.IsNullOrEmpty( effect ) ) Projectile.Shown( effect, WorldPosition, WorldRotation, seconds, 1 );
	}

	/// <summary>
	/// Takes from it all that other towers help it with, and freezes it for a time, as the Lych does.
	/// </summary>
	internal void Drain( float seconds, string effect )
	{
		given.Clear();
		foreach ( var other in Scene.GetAllComponents<Tower>() ) other.lent.Clear();
		Stun( seconds, effect );
	}

	// Whether a tower near it has it see camo bloons, which is for what it throws to know.
	internal bool SeesAll => sees;
	TimeUntil helped, told, shownAttacking;

	// What is shown so long is shown until the attack stops.
	const float Unending = 1000;

	/// <summary>Which of its attacks shows what it shows for as long as it goes on, now: none if below zero.</summary>
	[Sync( SyncFlags.FromHost )] int Looping { get; set; } = -1;
	GameObject loop;
	int loopShown = -1;

	/// <summary>
	/// Shows what an attack shows for as long as it goes on while it does, as wide as the tower reaches where the
	/// game draws it so: the Inferno Ring's fire.
	/// </summary>
	void Loop()
	{
		var attack = Looping >= 0 && Stats is { } tower && Looping < tower.Attacks.Length ? tower.Attacks[Looping] : null;
		if ( Looping != loopShown || (attack is not null && !loop.IsValid()) )
		{
			loopShown = Looping;
			loop?.Destroy();
			loop = attack?.While is { } during ? GameEffect.Make( during.Asset, GameObject ) : null;
			if ( loop.IsValid() ) loop.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		}
		if ( loop.IsValid() && attack?.While is { } shown ) loop.LocalScale = shown.Scale * Drawn( attack );
	}

	// The attack whose show while it attacks is on, and whose helper it is, to show its end when it stops.
	(GameModel.Attack Attack, int Helper)? endsShown;
	TimeSince lastAttacked;

	// How much bigger than it is drawn what an attack shows while it goes on, as wide as the tower reaches.
	float Drawn( GameModel.Attack attack ) => attack.WhileDrawn > 0 ? Reach( attack ) / attack.WhileDrawn : 1;

	/// <summary>
	/// What attacks with something to show as it stops shows it once it has stopped: the Inferno Ring's fire dying down.
	/// </summary>
	void Ending()
	{
		if ( Looping >= 0 && Stats is { } tower && lastAttacked >= MathF.Max( Looping < tower.Attacks.Length ? tower.Attacks[Looping].WhileFor : 0, 0.5f ) )
		{
			var stopped = Looping < tower.Attacks.Length ? tower.Attacks[Looping] : null;
			Looping = -1;
			if ( stopped?.WhileEnds is { } stop ) Projectile.Shown( stop.Asset, WorldPosition, WorldRotation, stop.Lifespan, stop.Scale * Drawn( stopped ) );
		}
		if ( endsShown is not { } ended || lastAttacked < MathF.Max( MathF.Max( ended.Attack.WhileFor, ended.Attack.While?.Lifespan ?? 0 ), 0.5f ) ) return;
		endsShown = null;
		if ( ended.Attack.WhileEnds is not { } end ) return;
		Projectile.Shown( end.Asset, ended.Helper >= 0 && ended.Helper < helpers.Count ? Where( ended.Helper ) : WorldPosition, WorldRotation, end.Lifespan, end.Scale * Drawn( ended.Attack ) );
	}

	// What abilities show when their time is up, and when that is.
	readonly List<(GameModel.Effect Shows, TimeUntil At)> ending = [];
	int paidFor;

	// How often a tower looks for the towers that help it, in seconds.
	const float Helped = 0.5f;

	/// <summary>
	/// Takes what the towers in reach of this one do for towers like it. Of several that do the same thing
	/// it has one.
	/// </summary>
	// The bloons a bloonscrapper is drawing in, those it holds to shred, and how big each was.
	readonly List<Bloon> drawing = [], shredding = [];
	readonly Dictionary<Bloon, Vector3> scrappedSizes = [];
	// How long since each bloon it holds was last shredded, how many times it has been, and those it has let go.
	readonly Dictionary<Bloon, (TimeSince Since, int Hits)> shreds = [];
	readonly Dictionary<Bloon, TimeSince> heldSince = [];
	readonly HashSet<Bloon> spat = [];
	// How fast it draws a bloon in for each of its game's suction, in the game's units a second; and how near itself,
	// of how far it reaches, a bloon is when it is in.
	const float PullPace = 8, TakenIn = 0.5f;

	/// <summary>
	/// Starts drawing a bloon in, if it has room for it and can shred it.
	/// </summary>
	internal void Suck( Bloon bloon )
	{
		if ( !Networking.IsHost || Stats?.Scrapper is not { } scrapper || bloon.IsScrapped || bloon.IsCarried || bloon.IsTranced || bloon.Dying || bloon.IsBlimp ) return;
		if ( (bloon.Stats.Immune & scrapper.Shreds.CantPop) != 0 || drawing.Count + shredding.Count >= scrapper.Holds || spat.Contains( bloon ) ) return;
		bloon.Scrapper = this;
		drawing.Add( bloon );
	}

	// Where it draws bloons into: what it flies, if it flies one.
	Vector3 Intake => aircraft.IsValid() ? aircraft.WorldPosition : WorldPosition;

	/// <summary>
	/// Draws in the bloons it has hold of, and every so often shreds those it has in it, and what they let out.
	/// </summary>
	void Scrap()
	{
		if ( !Networking.IsHost || (drawing.Count == 0 && shredding.Count == 0) ) return;
		if ( Stats?.Scrapper is not { } scrapper )
		{
			LetGoScrap();
			return;
		}
		var intake = Intake;
		float inside = Stats.Range * TakenIn * BloonsTD6Mount.Scale, step = scrapper.Pulls * PullPace * BloonsTD6Mount.Scale * Time.Delta;
		for ( int i = drawing.Count - 1; i >= 0; i-- )
		{
			var bloon = drawing[i];
			if ( !bloon.IsValid() || bloon.Scrapper != this ) { drawing.RemoveAt( i ); continue; }
			var to = (intake - bloon.WorldPosition).WithZ( 0 );
			if ( to.Length > inside ) { bloon.WorldPosition += to.Normal * MathF.Min( step, to.Length ); continue; }
			drawing.RemoveAt( i );
			Stow( bloon, intake );
		}
		shredding.RemoveAll( b => !b.IsValid() || b.Scrapper != this );
		spat.RemoveWhere( b => !b.IsValid() );
		// Each bloon it holds is shredded so often from when it was taken in, so many times, and then let go.
		foreach ( var bloon in shredding.ToArray() )
		{
			var (since, hits) = shreds.TryGetValue( bloon, out var kept ) ? kept : ((TimeSince)0, 0);
			if ( since < scrapper.Every || !bloon.IsValid() || bloon.Health <= 0 ) { shreds[bloon] = (since, hits); continue; }
			var born = new List<Bloon>();
			bloon.Hurt( scrapper.Shreds.DamageTo( bloon.Stats ), scrapper.Shreds.CantPop, GameObject, born );
			shreds[bloon] = (0, ++hits);
			// What it lets out is in the scrapper too while it has room; the rest is let out onto the track.
			foreach ( var child in born )
				if ( child.IsValid() && child != bloon && !child.IsScrapped && drawing.Count + shredding.Count( b => b.IsValid() && b.Health > 0 ) < scrapper.Holds ) Stow( child, intake );
			// One that shreds for so long goes on shredding it until then; otherwise it lets it go after so many.
			bool done = scrapper.HoldsFor > 0 ? heldSince.TryGetValue( bloon, out var held ) && held >= scrapper.HoldsFor : hits >= Math.Max( scrapper.Hits, 1 );
			if ( done && bloon.IsValid() && bloon.Health > 0 ) Spit( bloon );
		}
		shredding.RemoveAll( b => !b.IsValid() || b.Health <= 0 || b.Scrapper != this );
		foreach ( var gone in shreds.Keys.Where( b => !shredding.Contains( b ) ).ToArray() ) shreds.Remove( gone );
		foreach ( var gone in heldSince.Keys.Where( b => !shredding.Contains( b ) ).ToArray() ) heldSince.Remove( gone );
		foreach ( var gone in scrappedSizes.Keys.Where( b => !shredding.Contains( b ) ).ToArray() ) scrappedSizes.Remove( gone );
	}

	// Has a bloon in it, out of sight.
	void Stow( Bloon bloon, Vector3 intake )
	{
		bloon.Scrapper = this;
		scrappedSizes.TryAdd( bloon, bloon.WorldScale );
		bloon.WorldPosition = intake;
		bloon.WorldScale = 0.01f;
		shredding.Add( bloon );
		heldSince[bloon] = 0;
	}

	/// <summary>
	/// Lets go of every bloon it has: they go back on their tracks as they were.
	/// </summary>
	// Lets one bloon it has shredded enough go back onto the track, not to be taken in again.
	void Spit( Bloon bloon )
	{
		bloon.Scrapper = null;
		if ( scrappedSizes.Remove( bloon, out var size ) ) bloon.WorldScale = size;
		shredding.Remove( bloon );
		shreds.Remove( bloon );
		heldSince.Remove( bloon );
		spat.Add( bloon );
	}

	void LetGoScrap()
	{
		foreach ( var bloon in drawing.Concat( shredding ) )
		{
			if ( !bloon.IsValid() || bloon.Scrapper != this ) continue;
			bloon.Scrapper = null;
			if ( scrappedSizes.TryGetValue( bloon, out var size ) ) bloon.WorldScale = size;
		}
		drawing.Clear();
		shredding.Clear();
		scrappedSizes.Clear();
		shreds.Clear();
		heldSince.Clear();
	}

	// The brambles it has grown along the track: each, where it grows, how near the tower it is (0 far, 1 nearer,
	// 2 nearest), how big it grows and how long since it began. Those still to grow, nearest first.
	readonly List<(GameObject Look, Vector3 At, int Band, float Size, TimeSince Began)> brambles = [];
	readonly Queue<(Vector3 At, float Yaw, int Band)> unsprouted = [];
	GameModel.Brambles planned;
	Vector3 plannedAt;
	float sprouting;
	// How far the tower can be moved before its brambles grow again round where it stands.
	const float ReplantAfter = 10;

	/// <summary>
	/// Grows the brambles the tower grows along the track, a few at a time, nearest it first; each grows from
	/// nothing. Every machine grows the same ones: they are picked by a seed of the tower's own.
	/// </summary>
	void Grow()
	{
		var wanted = Stats?.Brambles;
		if ( wanted != planned || (wanted is not null && WorldPosition.Distance( plannedAt ) > ReplantAfter * BloonsTD6Mount.Scale) )
		{
			Uproot();
			planned = wanted;
			plannedAt = WorldPosition;
			if ( wanted is not null ) Plan( wanted );
		}
		if ( planned is null ) return;
		sprouting += planned.PerSecond * Time.Delta;
		while ( sprouting >= 1 && unsprouted.TryDequeue( out var spot ) )
		{
			sprouting--;
			var looks = planned.Looks[spot.Band];
			var random = new Random( HashCode.Combine( GameObject.Id, brambles.Count ) );
			// A host with nothing to show still has the bramble hurt what passes it.
			var look = looks.Length > 0 ? GameEffect.Make( looks[random.Next( looks.Length )], null ) : null;
			if ( look.IsValid() )
			{
				look.WorldPosition = spot.At;
				look.WorldRotation = Rotation.FromYaw( spot.Yaw );
				look.WorldScale = 0;
			}
			brambles.Add( (look, spot.At, spot.Band, planned.SizeLeast + (float)random.NextDouble() * (planned.SizeMost - planned.SizeLeast), 0) );
		}
		if ( unsprouted.Count == 0 ) sprouting = 0;
		foreach ( var bramble in brambles )
		{
			if ( bramble.Look.IsValid() && bramble.Began < planned.Grows + Time.Delta ) bramble.Look.WorldScale = bramble.Size * Math.Clamp( bramble.Began / Math.Max( planned.Grows, 0.01f ), 0, 1 );
		}
	}

	/// <summary>
	/// Where the brambles grow: along every track as far from the tower as they reach, so far apart, each turned
	/// from the way the track goes and put off its middle, nearest the tower first.
	/// </summary>
	void Plan( GameModel.Brambles wanted )
	{
		var random = new Random( GameObject.Id.GetHashCode() );
		float Between( float least, float most ) => least + (float)random.NextDouble() * (most - least);
		float scale = BloonsTD6Mount.Scale;
		var spots = new List<(Vector3 At, float Yaw, int Band, float Away)>();
		foreach ( var track in Scene.GetAll<BloonTrack>().OrderBy( t => t.GameObject.Id ) )
		{
			if ( track.Points.Count < 2 ) continue;
			for ( float along = 0; along <= track.Length; along += Between( wanted.ApartLeast, wanted.ApartMost ) * scale )
			{
				var point = track.PointAt( along, out var heading );
				var flat = heading.WithZ( 0 );
				var across = flat.IsNearZeroLength ? Vector3.Zero : Vector3.Cross( flat.Normal, Vector3.Up );
				var at = point + across * (Between( wanted.OffLeast, wanted.OffMost ) * scale * (random.Next( 2 ) == 0 ? -1 : 1));
				float away = at.WithZ( 0 ).Distance( WorldPosition.WithZ( 0 ) );
				if ( away > wanted.Within * scale ) continue;
				int band = away <= wanted.Close * scale ? 2 : away <= wanted.Middle * scale ? 1 : 0;
				float yaw = (flat.IsNearZeroLength ? 0 : Rotation.LookAt( flat ).Yaw()) + Between( wanted.TurnLeast, wanted.TurnMost );
				spots.Add( (at, yaw, band, away) );
			}
		}
		foreach ( var spot in spots.OrderBy( s => s.Away ) ) unsprouted.Enqueue( (spot.At, spot.Yaw, spot.Band) );
	}

	void Uproot()
	{
		foreach ( var bramble in brambles ) if ( bramble.Look.IsValid() ) bramble.Look.Destroy();
		brambles.Clear();
		unsprouted.Clear();
		planned = null;
		sprouting = 0;
	}

	/// <summary>
	/// Hurts the bloons among its brambles, as each bramble near the tower hurts: harder nearer it.
	/// </summary>
	void Prick( GameModel.Tower tower )
	{
		if ( tower.Brambles is not { } grown || brambles.Count == 0 ) return;
		float reach = grown.Reach * BloonsTD6Mount.Scale;
		foreach ( var bloon in Scene.GetAll<Bloon>() )
		{
			if ( bloon.Stats is null || bloon.Spent ) continue;
			var at = bloon.WorldPosition.WithZ( 0 );
			int band = -1;
			foreach ( var bramble in brambles ) if ( bramble.Band > band && bramble.At.WithZ( 0 ).Distance( at ) <= reach ) band = bramble.Band;
			if ( band < 0 || grown.Hurts[band] is not { } dot ) continue;
			bloon.Wear( dot.DamageTo( bloon.Stats ), dot.Every, Helped * 1.5f, dot.CantPop, GameObject, dot.Id, dot.Layers, dot.Delay, dot.Now );
		}
	}

	void Help( GameModel.Tower tower )
	{
		if ( !helped ) return;
		helped = Helped;
		if ( tower.RoundCash > 0 && Scene.GetAll<BloonSpawner>().FirstOrDefault( s => s.Running ) is { } rounds && rounds.Round != paidFor )
		{
			// A round's cash is given as it starts, but not for the round the tower was put down in.
			if ( paidFor > 0 ) BloonSpawner.Earn( Scene, tower.RoundCash );
			paidFor = rounds.Round;
		}
		Join();
		foreach ( var zone in tower.Slows )
		{
			float reach = (zone.Radius > 0 ? zone.Radius : tower.Range + zone.Further) * BloonsTD6Mount.Scale;
			foreach ( var bloon in Scene.GetAll<Bloon>() )
			{
				if ( bloon.Stats is not { } kind || (zone.Tag is not null && kind.Has( zone.Tag ) != zone.Has) ) continue;
				if ( bloon.WorldPosition.WithZ( 0 ).Distance( WorldPosition.WithZ( 0 ) ) <= reach ) bloon.Zone( zone.Speed, Helped * 1.5f );
			}
		}
		Prick( tower );
		(reaches, further, slower, through, sees, harder, leads) = (1, 0, 1, 0, false, 0, false);
		given.RemoveAll( g => g.Ends );
		bonuses.Clear();
		string family = GameModel.FamilyOf( tower.Id ), set = GameModel.SetOf + tower.Set;
		var had = new HashSet<string>();
		foreach ( var other in Scene.GetAllComponents<Tower>() )
		{
			other.lent.RemoveAll( l => l.Ends );
			if ( other.Stats is not { } gives || (gives.Buffs.Length == 0 && other.lent.Count == 0) ) continue;
			float apart = other.WorldPosition.WithZ( 0 ).Distance( WorldPosition.WithZ( 0 ) );
			foreach ( var buff in gives.Buffs.Concat( other.lent.Select( l => l.Does ) ) )
			{
				if ( other == this && !buff.Own ) continue;
				if ( other != this && buff.Only is [GameModel.Itself] ) continue;
				if ( buff.Radius >= 0 && apart > (buff.Radius > 0 ? buff.Radius : gives.Range) * BloonsTD6Mount.Scale ) continue;
				if ( buff.Only is { } only && only is not [GameModel.Itself] && !only.Contains( family ) && !only.Contains( set ) ) continue;
				if ( !had.Add( buff.Id ) ) continue;
				reaches += buff.RangeTimes;
				further += buff.RangeAdd;
				slower *= buff.RateTimes;
				through += buff.Pierce;
				sees |= buff.SeesCamo;
				harder += buff.Damage;
				bonuses.AddRange( buff.Bonuses );
			}
		}
		// The bosses about shorten every tower's reach.
		reaches += Bloon.Zones( Scene ).Range;
		foreach ( var (buff, _) in given )
		{
			if ( !had.Add( buff.Id ) ) continue;
			reaches += buff.RangeTimes;
			slower *= buff.RateTimes;
			through += buff.Pierce;
			harder += buff.Damage;
				bonuses.AddRange( buff.Bonuses );
			leads |= buff.PopsLead;
		}
	}

	// How far an attack reaches with what other towers add to it, in the game's units.
	float Reach( GameModel.Attack attack ) => attack.Range * reaches + further;

	/// <summary>
	/// Throws a brew to a tower in reach that attacks and hasn't that brew, the nearest: it has what the brew
	/// does from then, for as long as the brew lasts.
	/// </summary>
	bool Brews( GameModel.Weapon weapon, GameModel.Attack attack, Vector3 from, GameModel.Buff brew )
	{
		float range = Reach( attack ) * BloonsTD6Mount.Scale;
		Tower to = null;
		foreach ( var other in Scene.GetAll<Tower>() )
		{
			if ( other == this || other.Stats is not { } stats || !stats.Attacks.Any( a => a.Weapons.Any( w => w.Projectile.Damages ) ) ) continue;
			if ( other.given.Any( g => g.Does.Id == brew.Id && !g.Ends ) ) continue;
			float apart = other.WorldPosition.Distance( WorldPosition );
			if ( apart <= range && (to is null || apart < to.WorldPosition.Distance( WorldPosition )) ) to = other;
		}
		if ( to is null ) return false;
		to.given.Add( (brew, weapon.Projectile.BrewFor > 0 ? weapon.Projectile.BrewFor : weapon.Interval * BrewLasts) );
		to.helped = 0;
		var aim = (to.WorldPosition - from).WithZ( 0 ).Normal;
		if ( !aim.IsNearZeroLength ) WorldRotation = Rotation.LookAt( aim );
		if ( animated > AnimationGap )
		{
			animated = 0;
			Attacked( -1 );
		}
		Projectile.Launch( GameObject, weapon.Projectile, from, aim, null, to.EyePosition, range, 0 );
		return true;
	}

	// The round each weapon that makes what is picked up last made it in, and how many it has made in it.
	readonly Dictionary<GameModel.Weapon, (int Round, int Made)> grown = [];

	/// <summary>
	/// Makes what a weapon makes to be picked up, as a farm does bananas: so many in a round, spread over
	/// it, each thrown out to somewhere the tower reaches. There are rounds while a spawner sends them.
	/// </summary>
	void Grow( GameModel.Weapon weapon, GameModel.Attack attack, Vector3 from )
	{
		var rounds = Scene.GetAllComponents<BloonSpawner>().FirstOrDefault( s => s.Running && s.Round > 0 );
		if ( rounds is null ) return;
		var (round, made) = grown.GetValueOrDefault( weapon );
		if ( round != rounds.Round ) (round, made) = (rounds.Round, 0);
		int most = Math.Max( weapon.PerRound, 1 ) * Math.Max( weapon.Emission.Count, 1 );
		while ( made < most && rounds.Through >= (made + 0.5f) / most )
		{
			made++;
			float out_ = Game.Random.Float( 0.5f, 1 ) * Reach( attack ) * BloonsTD6Mount.Scale;
			var to = WorldPosition + Rotation.FromYaw( Game.Random.Float( 0, 360 ) ).Forward * out_;
			if ( weapon.Projectile.Collected ) Collectable.Drop( weapon.Projectile, from, to );
			else BloonSpawner.Earn( Scene, weapon.Projectile.Cash );
		}
		grown[weapon] = (round, made);
	}

	// How far an ability that isn't an attack looks for a bloon to be used on, from a tower that has no attack.
	const float Anywhere = 100000;

	// How far into its reach a tower that goes to the bloons has them, as a share of its reach.
	const float JumpsNear = 0.5f;

	// How much faster what it flies goes, while an ability has it go faster.
	float flownFaster = 1;
	TimeUntil fasterFor;

	/// <summary>
	/// Uses an ability, if there is a bloon to use it on: one its attacks reach, or the tower's own do. It is
	/// seen and heard, lets go what it lets go once, stands by the tower the towers it makes, and hurts every
	/// bloon there is if it does that. Its attacks are for the tower to use while it lasts.
	/// </summary>
	bool Begin( GameModel.Tower tower, GameModel.Ability ability, Vector3 from, bool byHand )
	{
		Bloon target = null;
		foreach ( var attack in ability.Attacks ) target ??= Target( from, attack, tower.Flies );
		var reach = new GameModel.Attack( tower.Attacks.Any( a => !a.Submerged ) ? tower.Attacks.Where( a => !a.Submerged ).Max( a => a.Range ) : Anywhere, [], true );
		if ( ability.Attacks.Length == 0 ) target = Target( from, reach, tower.Flies );
		if ( ability.Jumps is { } jump )
		{
			// One that moves the tower is the player's to use, as in the game, where they say where it goes: used by
			// itself it had towers wander off after the bloons. By hand it goes where the bloons are.
			if ( !byHand ) return false;
			target = Scene.GetAll<Bloon>().Where( b => b.IsValid() && b.Stats is not null && !b.Spent ).OrderBy( b => b.WorldPosition.DistanceSquared( WorldPosition ) ).FirstOrDefault();
			if ( target is null ) return false;
			var gap = (target.WorldPosition - WorldPosition).WithZ( 0 );
			float goes = MathF.Max( gap.Length - reach.Range * BloonsTD6Mount.Scale * JumpsNear, 0 );
			if ( jump.Within > 0 ) goes = MathF.Min( goes, jump.Within * BloonsTD6Mount.Scale );
			if ( jump.Leaves is { } leaves ) Projectile.Shown( leaves.Asset, WorldPosition, WorldRotation, leaves.Lifespan, leaves.Scale );
			WorldPosition += gap.Normal * goes;
			Transform.ClearInterpolation();
			if ( jump.Arrives is { } arrives ) Projectile.Shown( arrives.Asset, WorldPosition, WorldRotation, arrives.Lifespan, arrives.Scale );
			from = WorldPosition + (from - WorldPosition).WithX( 0 ).WithY( 0 );
		}
		if ( target is null && !byHand ) return false;

		if ( ability.Shown is { } shown ) Projectile.Shown( shown.Asset, WorldPosition, WorldRotation, shown.Lifespan, shown.Scale );
		if ( ability.Ends is { } ends ) ending.Add( (ends, ability.EndsAfter) );
		if ( ability.Sounds.Length > 0 ) Projectile.Heard( ability.Sounds[Game.Random.Next( ability.Sounds.Length )], from );
		foreach ( var weapon in ability.Once )
		{
			if ( target is not null ) Use( weapon, reach, from, target, -1 );
		}
		foreach ( var made in ability.Makes )
		{
			// One that stands for good is made once.
			if ( made.Lasts > 0 || !Raised.Contains( made.Built ) ) Raise( [made], WorldPosition + WorldRotation.Forward * (Leash * BloonsTD6Mount.Scale) );
		}
		if ( ability.Becomes is { } morph )
		{
			if ( morph.Self ) Become( morph.Into, morph.For );
			else if ( morph.Into is not null )
			{
				int left = morph.Most;
				foreach ( var other in Scene.GetAll<Tower>().OrderBy( t => t.WorldPosition.DistanceSquared( WorldPosition ) ).ToArray() )
				{
					if ( left <= 0 ) break;
					if ( other == this || other.Morphed >= 0 || other.Own is not { } theirs || Tier( theirs.Id ) > morph.Tier ) continue;
					if ( morph.Only.Length > 0 && !morph.Only.Contains( GameModel.FamilyOf( theirs.Id ) ) ) continue;
					if ( other.WorldPosition.WithZ( 0 ).Distance( WorldPosition.WithZ( 0 ) ) > tower.Range * BloonsTD6Mount.Scale ) continue;
					other.Become( morph.Into, morph.For );
					left--;
				}
			}
		}
		foreach ( var gift in ability.Gives )
		{
			int left = gift.Most;
			float within = gift.Does.Radius < 0 ? float.MaxValue : (gift.Does.Radius > 0 ? gift.Does.Radius : tower.Range) * BloonsTD6Mount.Scale;
			foreach ( var other in Scene.GetAll<Tower>().OrderBy( t => t.WorldPosition.DistanceSquared( WorldPosition ) ).ToArray() )
			{
				if ( left <= 0 ) break;
				if ( (other == this && !gift.Self) || other.Own is not { } theirs || Tier( theirs.Id ) > gift.Tier ) continue;
				if ( gift.Does.Only is { } only && !only.Contains( GameModel.FamilyOf( theirs.Id ) ) ) continue;
				if ( other.WorldPosition.WithZ( 0 ).Distance( WorldPosition.WithZ( 0 ) ) > within ) continue;
				other.given.RemoveAll( g => g.Does.Id == gift.Does.Id );
				other.given.Add( (gift.Does, gift.For) );
				other.helped = 0;
				left--;
			}
		}
		if ( ability.Cash > 0 )
		{
			float cash = ability.Cash;
			if ( ability.CashPer.Length > 0 )
			{
				foreach ( var other in Scene.GetAll<Tower>() )
				{
					if ( other.Own is not { } theirs || !ability.CashFor.Contains( GameModel.FamilyOf( theirs.Id ) ) ) continue;
					if ( other.WorldPosition.WithZ( 0 ).Distance( WorldPosition.WithZ( 0 ) ) > tower.Range * BloonsTD6Mount.Scale ) continue;
					cash += ability.CashPer[Math.Min( Tier( theirs.Id ), ability.CashPer.Length - 1 )];
				}
			}
			if ( ability.MostCash > 0 ) cash = MathF.Min( cash, ability.MostCash );
			BloonSpawner.Lend( Scene, cash, ability.Owed, ability.Repaid );
		}
		if ( ability.Lives > 0 ) BloonSpawner.Spare( Scene, ability.Lives );
		if ( ability.Guise is not null && ability.GuiseFor > 0 && BloonsTD6Mount.ModelOf( ability.Guise ) is not null )
		{
			Guise = ability.Guise;
			unguised = ability.GuiseFor;
		}
		if ( ability.SlowsFor > 0 )
		{
			foreach ( var bloon in Scene.GetAll<Bloon>() )
			{
				if ( bloon.Stats is null || bloon.Spent || (ability.SlowsTag is { Length: > 0 } tag && !bloon.Stats.Has( tag )) ) continue;
				if ( ability.SlowWithin >= 0 && bloon.WorldPosition.WithZ( 0 ).Distance( WorldPosition.WithZ( 0 ) ) > (ability.SlowWithin > 0 ? ability.SlowWithin : tower.Range) * BloonsTD6Mount.Scale ) continue;
				bloon.Zone( ability.SlowsTo, ability.SlowsFor );
			}
		}
		if ( ability.Readies )
		{
			string kind = GameModel.FamilyOf( tower.Id );
			foreach ( var other in Scene.GetAll<Tower>() )
			{
				if ( other == this || other.Own is not { } theirs || GameModel.FamilyOf( theirs.Id ) != kind ) continue;
				for ( int i = 0; i < other.cooled.Count; i++ ) other.cooled[i] = 0;
			}
		}
		foreach ( var (does, time) in ability.Helps )
		{
			lent.RemoveAll( l => l.Does == does );
			lent.Add( (does, time) );
		}
		helped = 0;
		if ( ability.Faster is { } faster ) (flownFaster, fasterFor) = (faster.Times, faster.For);
		if ( ability.Shields > 0 ) BloonSpawner.Shield( Scene, ability.Shields );
		if ( ability.Barrage is { } barrage )
		{
			foreach ( var blimp in Scene.GetAll<Bloon>().Where( b => b.IsValid() && b.Stats is not null && !b.Spent && b.IsBlimp ).OrderByDescending( b => b.Health ).Take( barrage.Most ).ToArray() )
				blimp.Wear( barrage.Damage, barrage.Every, barrage.For, 0, GameObject );
		}
		if ( ability.Hurts > 0 )
		{
			foreach ( var bloon in Scene.GetAll<Bloon>().ToArray() )
			{
				if ( bloon.IsValid() && bloon.Stats is not null && !bloon.Spent ) bloon.Hurt( ability.Hurts, 0, GameObject );
			}
		}
		return true;
	}

	/// <summary>
	/// Uses each weapon that is ready of the tower, or of one it keeps, on the bloon furthest along within its range.
	/// </summary>
	/// <summary>
	/// The weapon that fires at what is there: one standing in for it on that side of the tower, or itself.
	/// </summary>
	GameModel.Weapon Side( GameModel.Weapon weapon, Vector3 at )
	{
		if ( weapon.Then is not { } other || MathF.Sign( other.Eject.x ) == MathF.Sign( weapon.Eject.x ) ) return weapon;
		float across = Vector3.Dot( at - WorldPosition, Vector3.Cross( Vector3.Up, WorldRotation.Forward ) );
		return MathF.Sign( across ) == MathF.Sign( other.Eject.x ) ? other : weapon;
	}

	// The shots of bursts still to come: when the next is, and how many are left.
	readonly List<(TimeUntil Next, GameModel.Weapon Weapon, GameModel.Attack Attack, int Left)> bursting = [];

	/// <summary>
	/// Fires the next shot of each burst that is due, at whatever is then the target.
	/// </summary>
	void Burst( GameModel.Flight flies, Vector3 from )
	{
		for ( int i = bursting.Count - 1; i >= 0; i-- )
		{
			var (next, weapon, attack, left) = bursting[i];
			if ( !next ) continue;
			var point = PointFor( attack );
			var target = point is null ? Target( from, attack, flies ) : null;
			if ( (target is null && point is null) || lifted )
			{
				bursting.RemoveAt( i );
				continue;
			}
			Use( weapon, attack, from, target, -1, 0, null, point );
			if ( left > 1 ) bursting[i] = (weapon.Burst?.Every ?? 0, weapon, attack, left - 1);
			else bursting.RemoveAt( i );
		}
	}

	void Wield( GameModel.Attack[] attacks, GameModel.Flight flies, List<TimeUntil> ready, Vector3 from, int helper )
	{
		int index = 0;
		// A submarine that is down attacks only with what it has for that, and one that is up only with the rest.
		bool down = helper < 0 && Stats is { Submerges: true } && Targeting == Priority.Submerge;
		foreach ( var attack in attacks )
		{
			// One that leaves to another what that one has in reach waits while it has something.
			bool leaves = attack.LeavesTo is { } other && Stats is { } own && Array.Find( own.Attacks, a => a.Name == other ) is { } before && Target( from, before, flies ) is not null;
			if ( leaves || (helper < 0 && attack.Submerged != down && Stats is { Submerges: true }) )
			{
				for ( int skipped = 0; skipped < attack.Weapons.Length; skipped++ ) if ( ready.Count <= index++ ) ready.Add( 0 );
				continue;
			}
			Bloon target = null;
			bool sought = false;
			// What shows for as long as it attacks goes on while it has something in reach to attack, between throws too.
			if ( helper < 0 && Looping >= 0 && attack.While is { Lifespan: >= Unending } && Stats is { } tower && Looping < tower.Attacks.Length && tower.Attacks[Looping].While == attack.While )
			{
				target = Target( from, attack, flies );
				sought = true;
				if ( target is not null || Foe( from, attack ) is not null ) lastAttacked = 0;
			}
			foreach ( var weapon in attack.Weapons )
			{
				if ( ready.Count <= index ) ready.Add( 0 );
				int mine = index++;
				if ( weapon.Projectile.Brew is { } brew )
				{
					if ( ready[mine] && Brews( weapon, attack, from, brew ) ) ready[mine] = weapon.Interval * slower;
					continue;
				}
				if ( weapon.Projectile.Delivers )
				{
					if ( !ready[mine] ) continue;
					ready[mine] = weapon.Interval * slower;
					// It comes down somewhere the tower reaches.
					var onto = WorldPosition + Rotation.FromYaw( Game.Random.Float( 0, 360 ) ).Forward * (Game.Random.Float( 0.4f, 1 ) * Reach( attack ) * BloonsTD6Mount.Scale);
					Projectile.Launch( GameObject, weapon.Projectile, onto + Vector3.Up * (DropsFrom * BloonsTD6Mount.Scale), Vector3.Down, null, onto + Vector3.Up * (DropsFrom * BloonsTD6Mount.Scale), 0, 0 );
					continue;
				}
				if ( weapon.Projectile.Pays )
				{
					Grow( weapon, attack, from );
					continue;
				}
				if ( !ready[mine] || weapon.Follows ) continue;
				// What drops from an aircraft only over the track waits until it is over it.
				if ( weapon.OverTrack && aircraft.IsValid() && !Scene.GetAll<BloonTrack>().Any( t => NearTrack( t, aircraft.WorldPosition.WithZ( WorldPosition.z ), OverTrackWithin * BloonsTD6Mount.Scale ) ) ) continue;
				// What may have only so many out has to wait until there are fewer.
				if ( weapon.Limit is { } limit && Projectile.Out( Scene, GameObject, limit.Id ) >= limit.Most ) continue;
				// What is set to fire at a spot fires there, while there are bloons about.
				var point = PointFor( attack );
				if ( point is not null && !BloonsAbout() ) break;
				if ( !sought )
				{
					target = point is null ? Target( from, attack, flies ) : null;
					sought = true;
				}
				// What lies in wait on the track is laid while there are bloons on their way anywhere, as the game lays it all
				// through a round, not only once one is near.
				if ( target is null && weapon.Projectile.Waits ) target = Scene.GetAll<Bloon>().FirstOrDefault( b => b.Stats is not null && !b.Spent && !b.Dying && b.Track.IsValid() );
				// With no bloon to attack, it attacks an NPC that is hostile.
				var foe = target is null && point is null ? Foe( from, attack ) : null;
				if ( target is null && foe is null && point is null ) break;
				float every = weapon.Interval * slower;
				// It keeps the game's beat: the part of this frame it stood ready comes off its next wait, and
				// one that throws more often than the game is drawn throws all it should have in that time. A
				// tower that waited longer for a bloon starts the beat afresh.
				float late = Math.Clamp( -(float)ready[mine], 0, Time.Delta );
				int throws = every > 0 ? Math.Clamp( 1 + (int)(late / every), 1, MostThrows ) : 1;
				ready[mine] = every > 0 ? every - late % every : every;
				// Where another weapon stands in for it on the side the target is, that one fires.
				var firing = Side( weapon, point ?? target?.WorldPosition ?? (foe.IsValid() ? foe.WorldPosition : WorldPosition) );
				for ( int thrown = throws - 1; thrown >= 0 && (target.IsValid() || foe.IsValid() || point is not null); thrown-- ) Use( firing, attack, from, target, helper, thrown * every, foe, point );
				// One that fires in bursts has the rest of the burst to come.
				if ( helper < 0 && weapon.Burst is { Count: > 1 } burst ) bursting.Add( (burst.Every, weapon, attack, burst.Count - 1) );

			}
		}
	}

	/// <summary>
	/// Whether a place lies in the slice round the tower an attack looks in.
	/// </summary>
	bool InSector( (float Wide, float Round, bool OfMap) sector, Vector3 from, Vector3 at )
	{
		var to = (at - from).WithZ( 0 );
		if ( to.IsNearZeroLength ) return true;
		float angle = MathF.Atan2( to.y, to.x ) * 180 / MathF.PI - sector.Round - (sector.OfMap ? 0 : WorldRotation.Yaw());
		angle = ((angle % 360) + 540) % 360 - 180;
		return MathF.Abs( angle ) <= sector.Wide / 2;
	}

	Bloon Target( Vector3 from, GameModel.Attack attack, GameModel.Flight flies )
	{
		float range = Reach( attack ) * BloonsTD6Mount.Scale;
		// A plane shoots as it goes round whether or not a bloon is near it, for as long as there are bloons to shoot at.
		bool anywhere = flies is { Hovers: false };
		Bloon target = null, far = null;
		foreach ( var bloon in Scene.GetAll<Bloon>() )
		{
			if ( bloon.Stats is null || bloon.Spent || bloon.Dying || bloon.IsScrapped || (bloon.IsCamo && !attack.SeesCamo && !sees) || !attack.Lets( bloon.Stats ) || !bloon.Track.IsValid() ) continue;
			if ( bloon.WorldPosition.WithZ( 0 ).Distance( from.WithZ( 0 ) ) > range + bloon.Radius )
			{
				if ( anywhere && (far is null || bloon.Travelled > far.Travelled) ) far = bloon;
				continue;
			}
			if ( attack.Sector is { } sector && !InSector( sector, from, bloon.WorldPosition ) ) continue;
			if ( attack.PassesFrozen && bloon.IsFrozen ) continue;
			if ( attack.PassesMarked && bloon.MarkedBy( GameObject ) > 1 ) continue;
			if ( attack.Nearest > 0 && bloon.WorldPosition.WithZ( 0 ).Distance( from.WithZ( 0 ) ) < attack.Nearest * BloonsTD6Mount.Scale ) continue;
			if ( target is null || Before( bloon, target, from ) ) target = bloon;
		}
		return target ?? far;
	}

	// How tall and how wide an NPC that isn't of the game is taken to be.
	internal const float FoeHeight = 72, FoeRadius = 16;

	/// <summary>
	/// The NPCs that aren't of the game and are hostile: the engine's enemies and monsters, while they live.
	/// </summary>
	internal static IEnumerable<BaseNpc> Foes( Scene scene ) => scene.GetAll<BaseNpc>().Where( n => n is not Bloon && n is not Tower && n.Faction is Factions.Enemy or Factions.Monster && n.Health > 0 );

	/// <summary>
	/// The point of such an NPC nearest a place: somewhere up the middle of it.
	/// </summary>
	internal static Vector3 Middle( BaseNpc foe, Vector3 near ) => foe.WorldPosition.WithZ( Math.Clamp( near.z, foe.WorldPosition.z, foe.WorldPosition.z + FoeHeight ) );

	BaseNpc Foe( Vector3 from, GameModel.Attack attack )
	{
		float range = Reach( attack ) * BloonsTD6Mount.Scale;
		BaseNpc nearest = null;
		foreach ( var foe in Foes( Scene ) )
		{
			float away = foe.WorldPosition.WithZ( 0 ).Distance( from.WithZ( 0 ) );
			if ( away > range + FoeRadius ) continue;
			range = away - FoeRadius;
			nearest = foe;
		}
		return nearest;
	}

	// How many times each weapon has been used, for what it throws now and then in place of its own.
	readonly Dictionary<GameModel.Weapon, int> uses = [];

	void Use( GameModel.Weapon weapon, GameModel.Attack attack, Vector3 from, Bloon target, int helper, float ago = 0, BaseNpc foe = null, Vector3? point = null )
	{
		int used = uses[weapon] = uses.GetValueOrDefault( weapon ) + 1;
		var instead = Array.Find( weapon.Alternates, a => used % a.Every == 0 );
		var thrown = instead?.Projectile ?? weapon.Projectile;
		var aimed = point ?? (target.IsValid() ? target.WorldPosition : Middle( foe, foe.WorldPosition + Vector3.Up * (FoeHeight / 2) ));
		var aim = (aimed - from).Normal;
		var goal = aimed;
		float range = Reach( attack ) * BloonsTD6Mount.Scale;

		// What is thrown to lie in wait is thrown onto the track, anywhere the monkey reaches.
		if ( thrown.Waits && !attack.ClosestTrack )
		{
			if ( TrackWithin( from, range, attack.OffTrack * BloonsTD6Mount.Scale ) is not { } spot ) return;
			goal = spot;
			aim = (goal - from).WithZ( 0 ).Normal;
		}
		// What is put down somewhere of the tower's own goes to a spot round it, not at the bloon.
		else if ( attack.Places is { } places )
		{
			if ( SpotFor( places ) is not { } spot ) return;
			goal = spot;
			aim = (goal - from).WithZ( 0 ).Normal;
		}

		var emission = instead?.Emission ?? weapon.Emission;
		// What scatters lands anywhere so near what it is aimed at.
		if ( emission.Scatter > 0 ) goal += Rotation.FromYaw( Game.Random.Float( 0, 360 ) ).Forward * (MathF.Sqrt( Game.Random.Float() ) * emission.Scatter * BloonsTD6Mount.Scale);
		// What the aircraft lets go that doesn't fly goes off on the ground beneath it.
		bool stays = !(thrown.Speed > 0 || thrown.Returns || thrown.Lobbed || thrown.Instant);
		if ( weapon.FromAircraft && stays && aircraft.IsValid() ) goal = aircraft.WorldPosition.WithZ( aimed.z );
		// What turns as it throws throws the way it has turned to, whatever it is aimed at.
		if ( weapon.Spin != 0 ) aim = Rotation.FromYaw( -weapon.Spin * (Time.Now - ago) ).Forward;
		bool allRound = emission.Kind == GameModel.Emit.Arc && emission.Spread >= 360;
		// What a tower flies does its aiming: the pad it flies from stays as it was put.
		bool turns = !allRound && !aim.WithZ( 0 ).IsNearZeroLength;
		if ( helper >= 0 )
		{
			// What stands on the ground turns to what it attacks: what flies faces the way it goes.
			var kept = helpers[helper];
			if ( turns && kept.Free ) kept.Shown.WorldRotation = Rotation.LookAt( aim.WithZ( 0 ) );
			if ( kept.Animated > AnimationGap )
			{
				kept.Animated = 0;
				if ( kept.Free ) kept.Shown.GetComponent<Companion>()?.Attacked();
				else Attacked( helper );
			}
		}
		else
		{
			// A tower the game turns faces what it attacks, or as far round past it as the game says.
			if ( turns && !aircraft.IsValid() && attack.Turned is { } round ) WorldRotation = Rotation.LookAt( aim.WithZ( 0 ) ) * Rotation.FromYaw( round );
			if ( animated > AnimationGap )
			{
				animated = 0;
				// One that goes through its attacks, or attacks another way now and then, plays the state the game names for it.
				int state = -1;
				if ( instead is { Animation: > 0 } ) state = instead.Animation;
				else if ( weapon.Cycle is { } cycle && cycle.To >= cycle.From ) state = cycle.Random ? Game.Random.Next( cycle.From, cycle.To + 1 ) : cycle.From + (used - 1) % (cycle.To - cycle.From + 1);
				// Otherwise the weapon's own state, where the model's controller says what it plays.
				else if ( weapon.Animation > 0 && states.Length > 0 ) state = weapon.Animation;
				Attacked( -1, state, weapon.AircraftState );
			}
		}

		// It leaves from where the game says the weapon is: the end of a gun, a hand.
		bool flown = aircraft.IsValid() || (helper >= 0 && helpers[helper].Stats.Flies is not null);
		if ( !flown && !weapon.Eject.IsNearZeroLength )
		{
			var feet = helper >= 0 ? Where( helper ) : WorldPosition;
			// The tower's own weapons are where it faces, as it has turned or not; a helper's, the way it aims.
			var ahead = helper < 0 ? WorldRotation.Forward : turns ? aim.WithZ( 0 ).Normal : (helpers[helper].Shown.IsValid() ? helpers[helper].Shown.WorldRotation : WorldRotation).Forward;
			from = feet + (ahead * weapon.Eject.y + Vector3.Cross( Vector3.Up, ahead ) * weapon.Eject.x + Vector3.Up * weapon.Eject.z) * BloonsTD6Mount.Scale;
			if ( !thrown.Waits && weapon.Spin == 0 && !(aimed - from).IsNearZeroLength ) aim = (aimed - from).Normal;
		}

		// What is shown for as long as it goes on stays on the tower until it stops: the attack as the game has it, whatever has made it stronger.
		int looped = attack.While is { Lifespan: >= Unending } && helper < 0 ? Array.FindIndex( Stats.Attacks, a => a.While == attack.While ) : -1;
		if ( looped >= 0 ) Looping = looped;
		else if ( attack.While is { } during && shownAttacking )
		{
			shownAttacking = MathF.Max( during.Lifespan, 0.5f );
			Projectile.Shown( during.Asset, helper >= 0 ? Where( helper ) : WorldPosition, Rotation.LookAt( aim.WithZ( 0 ).IsNearZeroLength ? WorldRotation.Forward : aim.WithZ( 0 ) ), during.Lifespan, during.Scale * Drawn( attack ) );
			endsShown = (attack, helper);
		}
		if ( attack.While is not null ) lastAttacked = 0;

		// Where the game gives places for what is thrown to leave from, each throw leaves from the next of them.
		var markers = emission.Markers;
		var level = aim.WithZ( 0 ).IsNearZeroLength ? WorldRotation.Forward : aim.WithZ( 0 ).Normal;
		var stands = flown ? from : helper >= 0 ? Where( helper ) : WorldPosition;
		Vector3 Leaves( int index )
		{
			var marker = markers[(marked + index) % markers.Length].Eject;
			return stands + (level * marker.y + Vector3.Cross( Vector3.Up, level ) * marker.x + Vector3.Up * marker.z) * BloonsTD6Mount.Scale;
		}
		if ( markers.Length > 0 ) from = Leaves( 0 );

		if ( (weapon.SecondFired is { } second && used % 2 == 0 ? second : weapon.Fired) is { } fired )
		{
			// What the game draws as wide as the tower reaches is that wide as it fires too: the ground a trance totem charms.
			var shooter = helper >= 0 ? helpers[helper].Stats : Stats;
			float wide = shooter is not null && Array.Find( shooter.Ranged, r => r.Item1 == fired.Asset ) is { Item2: > 0 } ring ? (shooter.Range > 0 ? shooter.Range : attack.Range) / ring.Item2 : 1;
			Projectile.Shown( fired.Asset, from, Rotation.LookAt( aim.WithZ( 0 ).IsNearZeroLength ? WorldRotation.Forward : aim.WithZ( 0 ) ), fired.Lifespan, fired.Scale * wide );
		}
		// What the game shows on the tower that put down what attacks.
		if ( helper >= 0 && attack.OnParent is { } parental ) Projectile.Shown( parental.Asset, WorldPosition, WorldRotation, parental.Lifespan, parental.Scale );
		if ( weapon.Sounds.Length > 0 ) Projectile.Heard( weapon.Sounds[Game.Random.Next( weapon.Sounds.Length )], from );

		// What a falcon lands on it takes up, if it is no blimp.
		if ( thrown.Carries && target.IsValid() && helper >= 0 && !target.IsBlimp && helpers[helper].Shown.IsValid() ) target.Carry( helpers[helper].Shown, thrown.SlowFor );

		if ( emission.Kind == GameModel.Emit.Line )
		{
			var struck = harder > 0 || leads || bonuses.Count > 0 ? thrown.Stronger( harder, 0, leads, bonuses ) : thrown;
			Projectile.Beam( GameObject, struck, emission, from, emission.ToTarget ? goal : from + aim * MathF.Min( range, Furthest * BloonsTD6Mount.Scale ), through );
			return;
		}

		var side = Vector3.Cross( Vector3.Up, aim ).Normal;
		for ( int i = 0; i < emission.Count; i++ )
		{
			// What is put down on the track is put there, not thrown.
			var start = attack.ClosestTrack ? goal : markers.Length > 0 ? Leaves( i ) : from;
			if ( markers.Length == 0 && emission.Kind == GameModel.Emit.Parallel )
			{
				float apart = (emission.Spread > 0 ? emission.Spread / Math.Max( emission.Count - 1, 1 ) : Abreast) * BloonsTD6Mount.Scale;
				start += side * (apart * (i - (emission.Count - 1) / 2f));
			}
			Projectile.Launch( GameObject, harder > 0 || leads || bonuses.Count > 0 ? thrown.Stronger( harder, 0, leads, bonuses ) : thrown, start, Projectile.Heading( emission, i, aim ), target, goal, range, 0, helper >= 0 && helpers[helper].Stats.Flies is not null, through,
				(helper >= 0 ? helpers[helper].Stats.Flies : aircraft.IsValid() ? Stats.Flies : null) is { Hovers: true } );
		}
		if ( markers.Length > 0 ) marked += emission.Count;
		if ( emission.Also is { } also ) Projectile.Launch( GameObject, also, from, aim, target, goal, range, 0 );
	}

	// How many spots round the tower are tried for one to put something down on.
	const int SpotTries = 24;

	/// <summary>
	/// A spot on land between so near and so far from the tower, apart from what it has put down already, and
	/// within so far of the track where one like that can be had: the game's sentries go near the track.
	/// </summary>
	Vector3? SpotFor( (float Near, float Far, float Track, float Apart) places )
	{
		float scale = BloonsTD6Mount.Scale;
		bool anyWet = Scene.FindAllWithTag( "water" ).Any();
		Vector3? fallback = null;
		for ( int i = 0; i < SpotTries; i++ )
		{
			float away = MathF.Sqrt( Game.Random.Float( places.Near * places.Near, places.Far * places.Far ) ) * scale;
			var spot = WorldPosition + Rotation.FromYaw( Game.Random.Float( 0, 360 ) ).Forward * away;
			var ground = Scene.Trace.Ray( spot + Vector3.Up * away, spot + Vector3.Down * away ).WithoutTags( "npc", "player", "trigger", "water", "projectile" ).Run();
			if ( !ground.Hit ) continue;
			spot = ground.EndPosition;
			if ( anyWet && Scene.Trace.Sphere( InWater, spot, spot + Vector3.Up ).HitTriggersOnly().WithTag( "water" ).Run().Hit ) continue;
			if ( Kept.Any( k => (WorldPosition + k).WithZ( 0 ).Distance( spot.WithZ( 0 ) ) < places.Apart * scale ) ) continue;
			if ( !(places.Track > 0) || Scene.GetAll<BloonTrack>().Any( t => NearTrack( t, spot, places.Track * scale ) ) ) return spot;
			fallback ??= spot;
		}
		return fallback;
	}

	// How near the track's middle an aircraft counts as over it, in the game's units.
	const float OverTrackWithin = 12;

	static bool NearTrack( BloonTrack track, Vector3 at, float within )
	{
		if ( track.Points.Count < 2 ) return false;
		track.NearestDistance( at, out float away );
		return away <= within;
	}

	/// <summary>
	/// A point on a track within a distance, if a track comes that near, up to so far to either side of its middle.
	/// </summary>
	Vector3? TrackWithin( Vector3 from, float range, float aside = 0 )
	{
		foreach ( var track in Scene.GetAll<BloonTrack>() )
		{
			if ( track.Points.Count < 2 ) continue;
			float nearest = track.NearestDistance( from, out float away );
			if ( away > range ) continue;
			// As far along the track either way as stays in reach.
			float along = MathF.Sqrt( range * range - away * away );
			float distance = Math.Clamp( nearest + Game.Random.Float( -along, along ), 0, track.Length );
			var point = track.PointAt( distance, out var heading );
			var across = Vector3.Cross( heading.WithZ( 0 ).Normal, Vector3.Up );
			return aside > 0 && !across.IsNearZeroLength ? point + across * Game.Random.Float( -aside, aside ) : point;
		}
		return null;
	}

	protected override void OnDamaging( IDamageable.DamageEvent e ) => e.Cancelled = true;

	protected override GameObject CreateRagdoll() => null;

	[Rpc.Broadcast( NetFlags.HostOnly | NetFlags.Unreliable )]
	void Attacked( int helper, int state = -1, int aloft = -1 )
	{
		// The aircraft plays its own attack, the state the weapon names for it.
		if ( aloft > 0 && aircraft.IsValid() && aircraft.GetComponent<SkinnedModelRenderer>() is { Model: { } flown } plane && Stated( flown, aloft ) is { } named )
		{
			plane.Sequence.Name = named;
			plane.Sequence.Looping = false;
			plane.Sequence.Time = 0;
		}
		if ( helper >= 0 )
		{
			if ( helper >= helpers.Count || helpers[helper] is not { Attack: not null, Shown.IsValid: true } kept ) return;
			kept.Body.Sequence.Name = kept.Attack;
			kept.Body.Sequence.Looping = false;
			kept.Body.Sequence.Time = 0;
			kept.Attacking = true;
			return;
		}
		if ( attack is null || !Renderer.IsValid() || lifted ) return;
		Renderer.Sequence.Name = Played( state ) ?? attack;
		Renderer.Sequence.Looping = false;
		Renderer.Sequence.Time = 0;
		attacking = true;
	}
}
