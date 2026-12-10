using Sandbox;
using Sandbox.UI;
using System;
using System.Collections.Generic;
using System.Linq;
using Unity.Base;
using Unity.Formats;

namespace Unity.BloonsTD6;

/// <summary>
/// The game's own menus, shown for what within reach is looked at. For a tower, at the side of the screen:
/// its name and picture, what it has popped, what it goes for first, its three paths with what each
/// upgrade costs, its abilities and what it sells for. For a bloon spawner, along the top: the lives and
/// cash left, the round, and the buttons that send rounds and speed the game up. Holding use frees the
/// cursor to click them; a tap of use is for a tower's first ability that is ready.
/// </summary>
[Title( "Game Menu" ), Category( "Bloons TD 6" ), Icon( "menu" )]
public sealed class GameMenu : Component
{
	// How far a tower is looked at from, the share of the screen's height the menu takes and how far it
	// is from the screen's edge as a share of its width, and how long use is held before it is no tap.
	const float Reach = 320, Tall = 0.74f, Inset = 0.012f, Tap = 0.22f;

	// Where the game's menu keeps its parts.
	const string Menu = "TowerSelectionMenu.prefab", Theme = "TowerSelectionMenuPrefabs/TSMThemeDefault.prefab";
	// The game's menus for towers the player aims at a spot, by the names the towers give them: each the same
	// as the plain one, with a "Set Target" button. The first is for one whose own isn't among them.
	static readonly string[] pointThemes = ["SelectPointInput", "MortarMonkey", "ActionButton"];
	static string ThemeOf( string id ) => $"TowerSelectionMenuPrefabs/TSMTheme{(id == "ActionButton" ? "WithActionButton" : id)}.prefab";
	const string Within = "Ratio/Scaler", Themes = "Ratio/Scaler/TowerElements/SelectedTowerInformation/TowerSelectionMenuThemes";
	const string Paths = "Ratio/Scaler/TowerElements/SelectedTowerOptions/TowerDetails", Worth = "Ratio/Scaler/TowerElements/SelectedTowerWorth";
	const string Abilities = "Ratio/Scaler/Abilities/AbilityButtons";
	const string Heroes = "Ratio/Scaler/TowerElements/SelectedTowerOptions/HeroDetails", Paragons = "Ratio/Scaler/TowerElements/SelectedTowerOptions/ParagonDetails";

	// The size the game lays each ability's button out at, and how far apart they are: its grid does that as it runs.
	const float AbilitySize = 200, AbilityApart = 216, AbilityAway = 236;

	// Parts of the menu for what isn't here, and those the game shows only at times this doesn't.
	static readonly HashSet<string> left = ["SheriffDetails", "RemoveTower", "GeraldoShopContainer", "FrontierTraitsTab", "FrontierTraits", "InfoPanel", "TSMCoopPlayerID",
		"CloseButton", "InfoToggleButton", "UpgradeToggleButton", "CashEarnt", "Graveyard", "Pops", "BeastPower", "BeastMergedBg", "BeastPowerAdd", "NeedsBeasts", "CostBeastMerge",
		"PurchaseArrowGlow", "RestrictedIcon", "UnlockIcon", "MaxGraveyardPip", "ActiveEffect", "WornHeroCapeRequirement", "NeedsWaterRequirement", "NeedsTrackRequirement",
		"RestrictedPath", "Restricted", "TSMNamedMonkeysInput", "PowerProXpFillbar", "Empty", "Button", "Count", "LockIcon", "MonkeyVillageRequirement",
		"HeroBoosterButton"];

	// Parts the prefab keeps off that are shown here.
	static readonly HashSet<string> kept = ["TowerDetails", "UpgradeNameParagon", "CostParagon", "HeroDetails", "ParagonDetails"];

	// What a part is called that is left out elsewhere but kept in this one: a paragon's degree is a count.
	static bool Kept( UnityInterface.Node node ) => node.Name == "Count" && node.Parent?.Name == "Degree";

	// The sets the game puts its towers in, each with a frame of its own about the tower's picture.
	static readonly Dictionary<string, string> sets = new( StringComparer.OrdinalIgnoreCase )
	{
		["SniperMonkey"] = "Military", ["MonkeySub"] = "Military", ["MonkeyBuccaneer"] = "Military", ["MonkeyAce"] = "Military", ["HeliPilot"] = "Military", ["MortarMonkey"] = "Military", ["DartlingGunner"] = "Military",
		["WizardMonkey"] = "Magic", ["SuperMonkey"] = "Magic", ["NinjaMonkey"] = "Magic", ["Alchemist"] = "Magic", ["Druid"] = "Magic", ["Mermonkey"] = "Magic",
		["BananaFarm"] = "Support", ["SpikeFactory"] = "Support", ["MonkeyVillage"] = "Support", ["EngineerMonkey"] = "Support", ["BeastHandler"] = "Support"
	};

	static GameMenu shown;

	/// <summary>
	/// Makes the menu for a scene that has towers, on whoever sees it.
	/// </summary>
	internal static void Ensure( Scene scene )
	{
		if ( Application.IsHeadless || (shown.IsValid() && shown.Scene == scene) ) return;
		using ( scene.Push() )
		{
			var menu = new GameObject( true, "Bloons TD 6 Menu" ) { NetworkMode = NetworkMode.Never };
			menu.Flags |= GameObjectFlags.NotSaved;
			var screen = menu.AddComponent<ScreenPanel>();
			screen.AutoScreenScale = false;
			screen.Scale = 1;
			shown = menu.AddComponent<GameMenu>();
		}
	}

	UnityCanvas canvas;
	UnityCanvas.Element root, hint, hud, hudHint;
	bool building;
	float builtFor;
	Tower tower;
	BloonSpawner spawner;
	TimeSince held;
	bool clicked, wasHeld, freed;

	// Frees the cursor while the menu is clicked, and gives it back after.
	void Free( bool free )
	{
		if ( free == freed ) return;
		freed = free;
		canvas?.Pointing( free );
		Mouse.Visibility = free ? MouseVisibility.Visible : MouseVisibility.Auto;
	}

	// Its own panel on the screen's: it is styled from here, so it has no stylesheet to look for.
	Panel Panel;

	protected override void OnUpdate()
	{
		if ( Panel is null && GetComponent<ScreenPanel>()?.GetPanel() is { } screen ) Panel = new Panel( screen );
		if ( BloonsTD6Mount.Mounted is null || Panel is null ) return;
		Pick();
		var looked = Looked();
		bool holds = looked.IsValid() && Input.Down( "use" );
		if ( !holds || (!tower.IsValid() && !spawner.IsValid()) )
		{
			tower = looked?.GetComponent<Tower>();
			spawner = tower.IsValid() ? null : looked?.GetComponent<BloonSpawner>();
		}

		if ( !tower.IsValid() && !spawner.IsValid() )
		{
			Panel.Style.Display = DisplayMode.None;
			Free( false );
			wasHeld = false;
			return;
		}
		if ( (canvas is null || builtFor != Screen.Height) && !building ) _ = Build();
		if ( root is null || building ) return;

		Panel.Style.Display = DisplayMode.Flex;
		UnityCanvas.Show( root, tower.IsValid() );
		UnityCanvas.Show( hud, spawner.IsValid() );
		if ( tower.IsValid() ) Fill();
		else FillRounds();

		// Held, use frees the cursor; let go at once, it is a tap, unless something was clicked.
		if ( holds && !wasHeld ) (held, clicked) = (0, false);
		if ( !holds && wasHeld && held < Tap && !clicked ) tower?.AskFirstReady();
		wasHeld = holds;
		Free( holds && held >= Tap );
		UnityCanvas.Show( hint, !holds );
		UnityCanvas.Show( hudHint, !holds );
	}

	// The tower being aimed by "Set Target", until the player clicks where it is to fire.
	Tower picking;
	TimeSince pickingFor;
	GameObject mark;
	string marked;

	// How soon after "Set Target" is pressed a click counts as where to fire: not the press of the button itself.
	const float PickAfter = 0.25f;

	void StartPicking( Tower aimed )
	{
		if ( !aimed.PicksPoint ) return;
		(picking, pickingFor) = (aimed, 0);
	}

	// Where the player points: under the cursor while it is free, else straight ahead.
	Vector3? Pointed()
	{
		if ( !Scene.Camera.IsValid() ) return null;
		var ray = freed ? Scene.Camera.ScreenPixelToRay( Mouse.Position ) : new Ray( Scene.Camera.WorldPosition, Scene.Camera.WorldRotation.Forward );
		var trace = Scene.Trace.Ray( ray, PickReach ).WithoutTags( "player", "trigger" ).Run();
		return trace.Hit ? trace.HitPosition : null;
	}

	const float PickReach = 100000;

	/// <summary>
	/// While a tower is being aimed, follows where the player points with the game's mark, and sets the spot
	/// at the next click; the other mouse button lets it be. While a tower that fires at a spot is shown, its
	/// mark stands there.
	/// </summary>
	void Pick()
	{
		if ( picking.IsValid() )
		{
			if ( Input.Pressed( "attack2" ) ) picking = null;
			else if ( Pointed() is { } at )
			{
				Mark( picking, at );
				if ( pickingFor > PickAfter && Input.Pressed( "attack1" ) )
				{
					picking.AskPoint( at );
					picking = null;
				}
				return;
			}
		}
		else picking = null;
		if ( tower.IsValid() && tower.AimsAtPoint && Panel?.Style.Display != DisplayMode.None ) Mark( tower, tower.AimPoint );
		else Mark( null, default );
	}

	// Puts the game's mark for a tower's spot there, or takes it away.
	void Mark( Tower aimed, Vector3 at )
	{
		var aim = aimed?.Stats?.Attacks.FirstOrDefault( a => a.AtPoint )?.Point;
		if ( aim?.Mark != marked || !mark.IsValid() )
		{
			if ( mark.IsValid() ) mark.Destroy();
			(mark, marked) = (aim is null ? null : GameEffect.Make( aim.Mark, null ), aim?.Mark);
			if ( mark.IsValid() )
			{
				mark.Flags |= GameObjectFlags.NotSaved;
				mark.NetworkMode = NetworkMode.Never;
				if ( aim.MarkScale > 0 ) mark.WorldScale *= aim.MarkScale;
			}
		}
		if ( mark.IsValid() ) mark.WorldPosition = at + Vector3.Up * MarkAbove;
	}

	// How far over the ground the mark is drawn, so the ground doesn't hide it.
	const float MarkAbove = 1;

	// The tower or spawner in front of whoever is looking, if near enough.
	GameObject Looked()
	{
		if ( !Scene.Camera.IsValid() ) return null;
		var from = Scene.Camera.WorldPosition;
		var trace = Scene.Trace.Ray( from, from + Scene.Camera.WorldRotation.Forward * Reach ).WithoutTags( "player", "trigger" ).Run();
		if ( !trace.Hit || !trace.GameObject.IsValid() ) return null;
		var hit = trace.GameObject.Root;
		return hit.GetComponent<Tower>().IsValid() || hit.GetComponent<BloonSpawner>().IsValid() ? hit : null;
	}

	async System.Threading.Tasks.Task Build()
	{
		building = true;
		try
		{
			float height = Screen.Height;
			var menu = BloonsTD6Mount.InterfaceOf( Menu );
			var theme = BloonsTD6Mount.InterfaceOf( Theme );
			var pointed = pointThemes.Select( id => (id, BloonsTD6Mount.InterfaceOf( ThemeOf( id ) )) ).Where( t => t.Item2.IsValid ).ToArray();
			if ( !menu.IsValid || !theme.IsValid ) return;
			var made = new UnityCanvas( height * Tall / UnityInterface.Read( menu ).Root.SizeDelta.y );
			var (laid, bar) = await GameTask.RunInThreadAsync( () =>
			{
				bool Shown( UnityInterface.Node node ) => (!left.Contains( node.Name ) || Kept( node )) && (node.Active || kept.Contains( node.Name ));
				var whole = made.Lay( UnityInterface.Read( menu ).Root, Shown, null, Placed );
				if ( whole[Themes] is { } themes )
				{
					made.Lay( UnityInterface.Read( theme ).Root, Shown, themes, Placed );
					foreach ( var (_, laid) in pointed ) made.Lay( UnityInterface.Read( laid ).Root, Shown, themes, Placed );
				}
				return (whole, LayRounds( made ));
			} );
			if ( !this.IsValid() || Panel is null ) return;

			Panel.DeleteChildren( true );
			canvas?.Dispose();
			(canvas, root, hud, builtFor) = (made, laid, bar, height);
			lookNames = ["Default", .. pointed.Select( t => t.id )];
			var style = Panel.Style;
			style.Position = PositionMode.Absolute;
			style.Left = 0;
			style.Top = 0;
			style.Width = Length.Percent( 100 );
			style.Height = Length.Percent( 100 );
			style.PointerEvents = PointerEvents.None;
			// A button grows a little under the pointer. Not brightened: a filter paints the panel through a layer
			// of its own box, which cuts off what stands out of it (an upgrade's name above its button).
			Panel.StyleSheet.Parse( ".pressed { transition: transform 0.08s ease-out; } .pressed:hover { transform: scale( 1.04 ); } .pressed:active { transform: scale( 0.95 ); }" );
			// The tower's menu at the right of the screen, half way down; the rounds' along the top, in the middle.
			root.Left = (Screen.Width * (1 - Inset) - root.Width * canvas.Scale) / canvas.Scale;
			root.Top = (Screen.Height - root.Height * canvas.Scale) / 2 / canvas.Scale;
			canvas.Attach( root, Panel );
			if ( hud is not null )
			{
				hud.Left = (Screen.Width - hud.Width * canvas.Scale) / 2 / canvas.Scale;
				hud.Top = Screen.Height * Inset * 3 / canvas.Scale + HintTall;
				canvas.Attach( hud, Panel );
			}
			Wire();
			// Made again while held: its buttons take clicks as the old ones did.
			if ( freed ) canvas.Pointing( true );
		}
		catch ( Exception e ) when ( e is System.IO.InvalidDataException or NotSupportedException or KeyNotFoundException or NullReferenceException )
		{
			Log.Warning( $"Bloons TD 6: the game's tower menu couldn't be read ({e.Message})." );
			builtFor = Screen.Height;
		}
		finally
		{
			building = false;
		}
	}

	// The game sizes these as it runs: what a tower has popped, in a row, and the buttons of its abilities, in a grid.
	static void Placed( UnityCanvas.Element element )
	{
		string name = element.Node.Name, parent = element.Parent?.Node.Name;
		if ( name == "AbilityButtons" ) (element.Left, element.Width) = (-AbilityAway, AbilitySize);
		else if ( parent == "AbilityButtons" && element.Parent.Children.Count is var nth ) (element.Left, element.Top, element.Width, element.Height) = (0, nth * AbilityApart, AbilitySize, AbilitySize);
		else if ( name == "Damage" && parent == "TSMPopInfoAll" ) (element.Left, element.Top, element.Width, element.Height) = (0, 0, element.Parent.Width, element.Parent.Height);
		else if ( name == "Image" && parent == "Damage" ) (element.Left, element.Top, element.Width, element.Height) = (element.Parent.Width / 2 - 190, 5, 90, 90);
		else if ( name == "DamageText" ) (element.Left, element.Top, element.Width, element.Height) = (element.Parent.Width / 2 - 88, 20, 420, 60);
	}

	// The rounds' bar: how large it is, and where the game's parts go in it, all in the game's units.
	const float BarWide = 2560, BarTall = 300, BarIn = 60, HintTall = 70;

	// The game's buttons are this wide, and are kept this far apart and from the round's count.
	const float Button = 276, BarGap = 80;

	// Where cash starts and how wide its text may be; how far down the round's label and count are.
	const float CashAt = 640, CashWide = 480;

	// The round's count is on the line of the lives and cash, whose text the game puts 40 below the top of
	// their 180-tall groups; its label sits over it as before.
	const float CountTop = (BarTall - 180) / 2 + 40, LabelTop = CountTop - 62;
	const string LeftHud = "MainHudLeftAlign.prefab", RightHud = "MainHudRightAlign.prefab", Buttons = "RightPanel.prefab";

	UnityCanvas.Element LayRounds( UnityCanvas made )
	{
		var lives = BloonsTD6Mount.InterfaceOf( LeftHud );
		var round = BloonsTD6Mount.InterfaceOf( RightHud );
		var buttons = BloonsTD6Mount.InterfaceOf( Buttons );
		if ( !lives.IsValid || !round.IsValid || !buttons.IsValid ) return null;
		var left = UnityInterface.Read( lives ).Root;
		var right = UnityInterface.Read( round ).Root;
		var pressed = UnityInterface.Read( buttons ).Root;

		// Behind it, the panel the game puts its tower's menu on.
		var back = BloonsTD6Mount.Mounted.SpriteNamed( "MainBgPanel" );
		var bar = made.Lay( new UnityInterface.Node
		{
			Name = "Rounds", Active = true, SizeDelta = new Vector2( BarWide, BarTall ),
			Image = new UnityInterface.Picture( back, Color.White, 1, false, 1, 0, back.IsValid )
		}, _ => false );

		bool Shown( UnityInterface.Node node ) => (node.Active || node.Name is "FastForwardOff" or "FastForwardOn" or "SendRound")
			&& node.Name is not ("ManaShield" or "SoulBarrier" or "LivesDrain" or "BossRushLives" or "Debt" or "DoubleCashMode" or "FastTrack");
		void Put( UnityInterface.Node node, float x, float y )
		{
			if ( node is null ) return;
			var element = made.Lay( node, Shown, bar );
			(element.Left, element.Top) = (x, y);
		}
		// Lives, then cash, each a picture with its count beside it.
		Put( left.Find( "HealthGroup" ), BarIn, (BarTall - 180) / 2 );
		Put( left.Find( "CashGroup" ), CashAt, (BarTall - 180) / 2 );
		// The game's round count doesn't shrink its text to fit: here it does, as its lives and cash do, so that
		// the most rounds there are stay in its box.
		// The game sets its label and count against the right of the screen; in the middle of a bar they are
		// centred, the label over the count.
		if ( right.Find( "Value" ) is { Text: { } count } value ) value.Text = count with { Fits = true, Least = 30, Across = 2 };
		if ( right.Find( "Title" ) is { Text: { } label } title ) title.Text = label with { Across = 2 };
		// Cash is kept short of the round's count: its text shrinks to fit, as the game's does.
		if ( left.Find( "Cash" ) is { } money ) money.SizeDelta = money.SizeDelta with { x = CashWide };
		// From the right: the button that sends the first round and speeds the game up, the one that sends the
		// next, then the round's count, each a gap apart.
		float go = BarWide - BarIn - Button, next = go - BarGap - Button;
		Put( pressed.Find( "FastFoward-Go" ), go, (BarTall - Button) / 2 );
		Put( pressed.Find( "SendRound" ), next, (BarTall - Button) / 2 );
		// The round's label over its count, both centred between cash and the buttons' gap.
		float middle = next - BarGap - (right.Find( "Value" )?.SizeDelta.x ?? 0) / 2;
		void Centre( UnityInterface.Node node, float top ) { if ( node is not null ) Put( node, middle - node.SizeDelta.x / 2, top ); }
		Centre( right.Find( "Title" ), LabelTop );
		Centre( right.Find( "Value" ), CountTop );
		return bar;
	}

	UnityCanvas.Element lives, cash, roundCount, go, fast, faster, next;

	void WireRounds()
	{
		if ( hud is null ) return;
		lives = hud["HealthGroup/Health"];
		cash = hud["CashGroup/Cash"];
		roundCount = hud["Value"];
		var toggle = hud["FastFoward-Go"];
		(go, fast, faster) = (toggle?["Go"], toggle?["FastForwardOff"], toggle?["FastForwardOn"]);
		next = hud["SendRound"];
		canvas.Pressed( toggle, () => Click( () => spawner?.AskGo() ) );
		canvas.Pressed( next, () => Click( () => spawner?.AskNextRound() ) );
		if ( name?.Node.Text is { } lettering )
			hudHint = canvas.Caption( hud, lettering with { Size = 46, Least = 24, Fits = true, Across = 2, Down = 512 }, $"Hold {Input.GetButtonOrigin( "use" )?.ToUpperInvariant() ?? "USE"} to use", 0, -HintTall, hud.Width, 64 );
	}

	void FillRounds()
	{
		if ( hud is null || !spawner.IsValid() ) return;
		int rounds = Math.Max( BloonsTD6Mount.Game.Rounds.Count, spawner.Round );
		canvas.Say( lives, $"{spawner.Lives:n0}" );
		canvas.Say( cash, $"${spawner.Cash:n0}" );
		canvas.Say( roundCount, $"{Math.Max( spawner.Running ? spawner.Round : spawner.FirstRound, 1 )}/{rounds}" );
		UnityCanvas.Show( go, !spawner.Running );
		UnityCanvas.Show( fast, spawner.Running && spawner.Speed <= 1 );
		UnityCanvas.Show( faster, spawner.Running && spawner.Speed > 1 );
		UnityCanvas.Show( next, spawner.Running );
	}

	UnityCanvas.Element name, popped, frame, portrait, priority, worth, paths, levels, crowned;

	// Each of the game's menus laid for a tower, with its parts: the plain one, and the one with "Set Target".
	sealed record Look( UnityCanvas.Element Root, UnityCanvas.Element Name, UnityCanvas.Element Popped, UnityCanvas.Element Frame, UnityCanvas.Element Portrait, UnityCanvas.Element Priority );
	readonly List<Look> looks = [];
	string[] lookNames = [];
	readonly List<UnityCanvas.Element> rows = [], abilities = [];

	void Wire()
	{
		looks.Clear();
		foreach ( var theme in root[Themes]?.Children ?? [] )
		{
			looks.Add( new( theme, theme["TowerNameText"], theme["TSMPopInfoAll/Damage/DamageText"], theme["BackgroundImage"], theme["MonkeyImage"], theme["TargetType/Text"] ) );
			canvas.Pressed( theme["TargetType/BackwardsButton"], () => Click( t => t.AskTargeting( -1 ) ) );
			canvas.Pressed( theme["TargetType/ForwardsButton"], () => Click( t => t.AskTargeting( 1 ) ) );
			canvas.Pressed( theme["TSMActionButton"], () => Click( StartPicking ) );
		}
		Choose( null );

		rows.Clear();
		for ( int i = 0; i < 3; i++ )
		{
			int path = i;
			var row = root[$"{Paths}/UpgradeObject_{i + 1}"];
			rows.Add( row );
			canvas.Pressed( row?["NextUpgrade"], () => Click( t =>
			{
				if ( t is Hero hero ) hero.AskLevel();
				else if ( t is Monkey monkey && monkey.TierOf( path ) >= 5 ) monkey.AskParagon();
				else (t as Monkey)?.AskUpgrade( path );
			} ) );
		}

		paths = root[Paths];
		levels = root[Heroes];
		crowned = root[Paragons];
		canvas.Pressed( levels?["Buttons/UnlockNextLevel"], () => Click( t => (t as Hero)?.AskLevel() ) );

		worth = root[$"{Worth}/SellTxt"];
		canvas.Pressed( root[$"{Worth}/Sell"], () => Click( t => t.AskSell() ) );

		abilities.Clear();
		for ( int i = 0; i < 6; i++ )
		{
			int ability = i;
			var button = root[$"{Abilities}/Ability {i + 1}"];
			abilities.Add( button );
			canvas.Pressed( button, () => Click( t => t.AskAbility( ability ) ) );
		}

		// How it is used, in the game's lettering, over the top of it.
		if ( name?.Node.Text is { } lettering )
			hint = canvas.Caption( root, lettering with { Size = 46, Least = 24, Fits = true, Across = 2, Down = 512 }, $"Hold {Input.GetButtonOrigin( "use" )?.ToUpperInvariant() ?? "USE"} to use", 0, -78, root.Width, 64 );
		WireRounds();
	}

	void Click( Action does )
	{
		clicked = true;
		does();
	}

	void Click( Action<Tower> does )
	{
		clicked = true;
		if ( tower.IsValid() ) does( tower );
	}

	static UnityAsset Icon( string upgrade ) => upgrade is not null && BloonsTD6Mount.Game.Icons.TryGetValue( upgrade, out string guid ) ? BloonsTD6Mount.PictureOf( guid ) : default;

	static readonly Color cantPay = new( 1, 0.25f, 0.2f ), dimmed = new( 1, 1, 1, 0.528f );

	// Shows the game's menu with "Set Target" for a tower aimed at a spot, its own if laid, and the plain one for any other.
	void Choose( string theme )
	{
		int at = theme is null ? 0 : Array.IndexOf( lookNames, theme );
		if ( theme is not null && at <= 0 ) at = Math.Min( 1, looks.Count - 1 );
		var chosen = at >= 0 && at < looks.Count ? looks[at] : looks.FirstOrDefault();
		foreach ( var look in looks ) UnityCanvas.Show( look.Root, look == chosen );
		(name, popped, frame, portrait, priority) = (chosen?.Name, chosen?.Popped, chosen?.Frame, chosen?.Portrait, chosen?.Priority);
	}

	void Fill()
	{
		if ( tower.Definition is not { } kind ) return;
		Choose( tower.PicksPoint ? tower.Stats?.Theme ?? "" : null );
		var monkey = tower as Monkey;
		var hero = tower as Hero;
		var charging = BloonSpawner.Charging( Scene );
		bool paragon = monkey?.Paragon ?? false;

		canvas.Say( name, kind.Title );
		canvas.Say( popped, $"{tower.Pops:n0}" );
		canvas.Say( priority, tower.Targeting.ToString() );
		int[] tiers = monkey is null ? [0, 0, 0] : [monkey.TierOf( 0 ), monkey.TierOf( 1 ), monkey.TierOf( 2 )];
		canvas.Picture( portrait, BloonsTD6Mount.PortraitOf( kind.Id, kind.Hero, tiers, hero?.Level ?? 1, paragon ), Color.White );
		string set = paragon ? "Paragon" : kind.Hero ? "Hero" : sets.GetValueOrDefault( kind.Id, "Primary" );
		canvas.Picture( frame, BloonsTD6Mount.Mounted.SpriteNamed( $"PortraitContainer{set}" ), Color.White );
		canvas.Say( worth, $"${tower.Worth:n0}" );

		// A monkey has its three paths; a hero its levels, and a paragon what it is, each in the game's own part.
		UnityCanvas.Show( paths, monkey is not null && !paragon );
		UnityCanvas.Show( levels, hero is not null );
		UnityCanvas.Show( crowned, paragon );
		if ( hero is not null ) FillLevels( kind, hero );
		if ( paragon ) FillParagon( kind );

		for ( int path = 0; path < rows.Count && monkey is not null && !paragon; path++ )
		{
			if ( rows[path] is not { } row ) continue;

			int tier = monkey?.TierOf( path ) ?? 0;
			string was = tier > 0 ? kind.UpgradeName( path, tier ) : null;
			var before = row["PreviousUpgrade"];
			UnityCanvas.Show( before?["NotUpgradedText"], was is null );
			UnityCanvas.Show( before?["UpgradeImage"], was is not null );
			UnityCanvas.Show( before?["UpgradeName"], was is not null );
			UnityCanvas.Show( before?["Cost"], was is not null );
			if ( was is not null )
			{
				canvas.Say( before?["UpgradeName"], was );
				canvas.Picture( before?["UpgradeImage"], Icon( was ), Color.White );
			}

			// What is next on the path, and what it costs: the next step, the paragon past the last, or nothing.
			string next = null;
			int price = 0;
			bool crowning = false, open = false;
			if ( monkey.Open( path ) ) (open, next, price) = (true, kind.UpgradeName( path, tier + 1 ), monkey.NextPrice( path ));
			else if ( tier >= 5 && monkey.ParagonStep is { } step ) (open, crowning, next, price) = (true, true, step.Name, step.Price);
			// A path not begun that the others shut is closed; one begun and stopped there is as far as it goes.
			bool closed = !open && tier == 0;
			bool pays = charging is null || charging.Cash >= price;
			string costs = charging is null || price <= 0 ? "Free" : $"${price:n0}";
			Color? text = null;

			var after = row["NextUpgrade"];
			UnityCanvas.Show( row["ClosedPath"], closed );
			UnityCanvas.Show( after, !closed );
			UnityCanvas.Show( after?["UpgradeIcon"], open );
			UnityCanvas.Show( after?["UpgradeName"], open && !crowning );
			UnityCanvas.Show( after?["Cost"], open && !crowning );
			UnityCanvas.Show( after?["UpgradeNameParagon"], open && crowning );
			UnityCanvas.Show( after?["CostParagon"], open && crowning );
			UnityCanvas.Show( after?["LockedText"], !open );
			UnityCanvas.Grey( after, !open );
			if ( open )
			{
				canvas.Say( after?[crowning ? "UpgradeNameParagon" : "UpgradeName"], next );
				canvas.Say( after?[crowning ? "CostParagon" : "Cost"], costs, pays ? text : cantPay );
				canvas.Picture( after?["UpgradeIcon"], Icon( next ), pays ? Color.White : dimmed );
			}
			else canvas.Say( after?["LockedText"], BloonsTD6Mount.Says( "Max Upgrades" ) ?? "Max Upgrades" );

			for ( int pip = 1; pip <= 5; pip++ ) UnityCanvas.Show( row[$"TierIndicators/Tier {pip}/TierOn"], pip <= tier );
		}

		// Each ability with its picture, and how long until it is ready again: the tower says that as "name: 12s".
		var has = tower.Stats?.Abilities ?? [];
		string[] ready = tower.Readiness.Split( " · " );
		for ( int i = 0; i < abilities.Count; i++ )
		{
			if ( abilities[i] is not { } button ) continue;
			UnityCanvas.Show( button, i < has.Length );
			if ( i >= has.Length ) continue;
			canvas.Picture( button["Icon"], BloonsTD6Mount.PictureOf( has[i].Icon ), Color.White );
			// Until the tower has said, as it does once it has started, its abilities are taken to be ready.
			int said = i < ready.Length ? ready[i].LastIndexOf( ": " ) : -1;
			string state = said >= 0 ? ready[i][(said + 2)..] : "ready";
			bool waits = state != "ready";
			UnityCanvas.Show( button["CooldownEffect"], waits );
			UnityCanvas.Show( button["TimerCountContainer"], waits );
			if ( waits ) canvas.Say( button["TimerCountContainer/TimerCount"], state.TrimEnd( 's' ) );
		}
	}

	// A hero's level as the game shows it: its badge and the bar towards the next, what the level does, and
	// the next with what it does and the button that unlocks it.
	void FillLevels( MonkeyKind kind, Hero hero )
	{
		if ( levels is null ) return;
		int level = hero.Level;
		bool more = level < Hero.Most;
		var now = levels["CurrentUpgrade"];
		var next = levels["NextUpgrade"];
		canvas.Say( now?["UpgradeBar/Star/Text"], $"{level}" );
		// The game fills the bar with experience towards the next level; here a level is bought whole, so it
		// shows how far through its levels the hero is.
		canvas.Fill( now?["UpgradeBar/Mask/Bar"], (level - 1) / (float)(Hero.Most - 1) );
		canvas.Say( now?["UpgradeTitle"], Words( "LevelX", "Level {0}", level ) );
		canvas.Say( now?["UpgradeDescription"], BloonsTD6Mount.Says( $"{kind.Id} Level {level} Description" ) ?? "" );

		UnityCanvas.Show( levels["Buttons"], more );
		canvas.Say( next?["UpgradeTitle"], more ? $"{BloonsTD6Mount.Says( "Unlock Hero" ) ?? "Unlock Level"} {level + 1}" : BloonsTD6Mount.Says( "Max Level" ) ?? "Max Level" );
		canvas.Say( next?["UpgradeDescription"], more ? BloonsTD6Mount.Says( $"{kind.Id} Level {level + 1} Description" ) ?? "" : BloonsTD6Mount.Says( "Max Level Hero" ) ?? "Max level reached!" );
		if ( !more ) return;
		// Levels are free here: the game buys them with experience, not cash.
		canvas.Say( levels["Buttons/UnlockNextLevel/Cost"], "Free" );
	}

	// A paragon as the game shows it: its picture, name and what it does, under the banner of its degree.
	void FillParagon( MonkeyKind kind )
	{
		if ( crowned is null ) return;
		string named = BloonsTD6Mount.Says( $"{kind.Id} Paragon" ) ?? BloonsTD6Mount.Game.Upgrades.GetValueOrDefault( kind.Id + GameModel.ParagonOf );
		var now = crowned["CurrentUpgrade"];
		canvas.Picture( now?["UpgradeImage"], Icon( BloonsTD6Mount.Game.Upgrades.GetValueOrDefault( kind.Id + GameModel.ParagonOf ) ), Color.White );
		canvas.Say( now?["UpgradeTitle"], named ?? kind.Title );
		canvas.Say( now?["UpgradeDescription"], BloonsTD6Mount.Says( $"{kind.Id} Paragon Description" ) ?? "" );
		canvas.Say( crowned["ParagonInfo/ParagonTitle"], BloonsTD6Mount.Says( "ParagonDegreeText" ) ?? "Paragon Degree" );
		// A paragon here is made of one tower, not sacrificed ones: the game's least degree.
		canvas.Say( crowned["ParagonInfo/Degree/Count"], "1" );
	}

	// The game's words for a key, with a number put in them.
	static string Words( string key, string otherwise, int number ) => string.Format( BloonsTD6Mount.Says( key ) ?? otherwise, number );

	protected override void OnDestroy()
	{
		Free( false );
		if ( mark.IsValid() ) mark.Destroy();
		canvas?.Dispose();
		Panel?.Delete( true );
		Panel = null;
		base.OnDestroy();
	}
}
