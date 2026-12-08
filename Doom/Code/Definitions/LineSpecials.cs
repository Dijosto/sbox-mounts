namespace Doom;

/// <summary>How a linedef special is set off.</summary>
public enum LineTrigger
{
	/// <summary>Not triggered by anything (scrollers and other continuous effects).</summary>
	None,

	/// <summary>W: the player crosses the line.</summary>
	Walk,

	/// <summary>S: the player uses (presses) the front of the line, usually a switch.</summary>
	Use,

	/// <summary>G: the player shoots the line.</summary>
	Shoot,

	/// <summary>Push the front of the line to operate its back sector.</summary>
	Push,
}

[System.Flags]
public enum Keys
{
	None = 0,
	RedCard = 1, BlueCard = 2, YellowCard = 4,
	RedSkull = 8, BlueSkull = 16, YellowSkull = 32,
	Red = RedCard | RedSkull, Blue = BlueCard | BlueSkull, Yellow = YellowCard | YellowSkull,
	All = Red | Blue | Yellow
}

/// <summary>
/// Actions available to lines. Moving sectors resolve their destination from neighbouring heights.
/// </summary>
public enum SectorAction
{
	None,

	// Doors. Doors move the ceiling.
	DoorRaise,
	DoorOpen,
	DoorClose,
	DoorCloseWaitOpen,
	DoorBlazeRaise,
	DoorBlazeOpen,
	DoorBlazeClose,

	// Floors.
	FloorLowerToHighest,
	FloorLowerToLowest,
	FloorTurboLower,
	FloorLowerAndChange,
	FloorRaiseToLowestCeiling,
	FloorRaiseCrush,
	FloorRaiseToNearest,
	FloorLowerToNearest,
	ElevatorUp,
	ElevatorDown,
	ElevatorToFloor,
	FloorRaiseTurbo,
	FloorRaise24,
	FloorRaise24AndChange,
	FloorRaise512,
	FloorRaiseToTexture,

	// Ceilings.
	CeilingLowerToFloor,
	CeilingLowerAndCrush,
	CeilingRaiseToHighest,
	CeilingCrushAndRaise,
	CeilingFastCrushAndRaise,
	CeilingSilentCrushAndRaise,
	CeilingCrushStop,

	// Lifts. Amount is the raise height for PlatRaiseAndChange.
	PlatDownWaitUpStay,
	PlatBlazeDownWaitUpStay,
	PlatPerpetualRaise,
	PlatRaiseAndChange,
	PlatRaiseToNearestAndChange,
	PlatStop,
	GeneralizedPlane,
	GeneralizedCrusher,
	GeneralizedLift,
	GeneralizedDoor,

	// Everything else.
	Stairs8,
	Stairs16Turbo,
	Donut,
	Teleport,
	SilentTeleport,
	LineTeleport,
	Exit,
	SecretExit,

	/// <summary>Light to Amount, or to the brightest neighbour when Amount is 0.</summary>
	LightTurnOn,

	/// <summary>Light to the darkest neighbour.</summary>
	LightTurnOff,

	LightStartStrobing,

	/// <summary>Scroll the front wall by the given amount per tic, or by the sidedef offsets when zero.</summary>
	ScrollWall,
	GeneralizedStairs,
}

/// <summary>A linedef special, including its trigger and target action.</summary>
/// <param name="SecondaryIfIdle">Only try the secondary action if the first did not start.</param>
/// <param name="Id">The special number stored on the linedef.</param>
/// <param name="Trigger">How it is set off.</param>
/// <param name="Repeat">If false the special is cleared after it fires (once for walk lines, once it succeeds for switches).</param>
/// <param name="Action">What it does.</param>
/// <param name="Secondary">A second action run on the same tag, after the first.</param>
/// <param name="Amount">Extra parameter: plat raise height or light level.</param>
/// <param name="Monsters">Monsters can trigger it too.</param>
/// <param name="Key">Key needed to use it.</param>
public sealed record LineSpecial( int Id, LineTrigger Trigger, bool Repeat, SectorAction Action,
	SectorAction Secondary = SectorAction.None, int Amount = 0, bool Monsters = false, Keys Key = Keys.None, bool SecondaryIfIdle = false )
{
	/// <summary>True if the special acts on tagged sectors, so it is meaningless without a tag.</summary>
	public bool UsesTag => Trigger is not LineTrigger.Push and not LineTrigger.None
		&& Action is not (SectorAction.Exit or SectorAction.SecretExit);
}

public static class LineSpecials
{
	/// <summary>Supported map actions indexed by linedef type.</summary>
	public static readonly IReadOnlyDictionary<int, LineSpecial> ById = Build(
	[
		// Doors used directly
		D( 1, true, SectorAction.DoorRaise, monsters: true ),
		D( 26, true, SectorAction.DoorRaise, key: Keys.Blue ),
		D( 27, true, SectorAction.DoorRaise, key: Keys.Yellow ),
		D( 28, true, SectorAction.DoorRaise, key: Keys.Red ),
		D( 31, false, SectorAction.DoorOpen ),
		D( 32, false, SectorAction.DoorOpen, key: Keys.Blue ),
		D( 33, false, SectorAction.DoorOpen, key: Keys.Red ),
		D( 34, false, SectorAction.DoorOpen, key: Keys.Yellow ),
		D( 117, true, SectorAction.DoorBlazeRaise ),
		D( 118, false, SectorAction.DoorBlazeOpen ),

		// Walk over, once
		W( 2, false, SectorAction.DoorOpen ),
		W( 3, false, SectorAction.DoorClose ),
		W( 4, false, SectorAction.DoorRaise, monsters: true ),
		W( 5, false, SectorAction.FloorRaiseToLowestCeiling ),
		W( 6, false, SectorAction.CeilingFastCrushAndRaise ),
		W( 8, false, SectorAction.Stairs8 ),
		W( 10, false, SectorAction.PlatDownWaitUpStay, monsters: true ),
		W( 12, false, SectorAction.LightTurnOn ),
		W( 13, false, SectorAction.LightTurnOn, amount: 255 ),
		W( 16, false, SectorAction.DoorCloseWaitOpen ),
		W( 17, false, SectorAction.LightStartStrobing ),
		W( 19, false, SectorAction.FloorLowerToHighest ),
		W( 22, false, SectorAction.PlatRaiseToNearestAndChange ),
		W( 25, false, SectorAction.CeilingCrushAndRaise ),
		W( 30, false, SectorAction.FloorRaiseToTexture ),
		W( 35, false, SectorAction.LightTurnOn, amount: 35 ),
		W( 36, false, SectorAction.FloorTurboLower ),
		W( 37, false, SectorAction.FloorLowerAndChange ),
		W( 38, false, SectorAction.FloorLowerToLowest ),
		W( 39, false, SectorAction.Teleport, monsters: true ),
		W( 40, false, SectorAction.CeilingRaiseToHighest, SectorAction.FloorLowerToLowest ),
		W( 44, false, SectorAction.CeilingLowerAndCrush ),
		W( 52, false, SectorAction.Exit ),
		W( 53, false, SectorAction.PlatPerpetualRaise ),
		W( 54, false, SectorAction.PlatStop ),
		W( 56, false, SectorAction.FloorRaiseCrush ),
		W( 57, false, SectorAction.CeilingCrushStop ),
		W( 58, false, SectorAction.FloorRaise24 ),
		W( 59, false, SectorAction.FloorRaise24AndChange ),
		W( 100, false, SectorAction.Stairs16Turbo ),
		W( 104, false, SectorAction.LightTurnOff ),
		W( 108, false, SectorAction.DoorBlazeRaise ),
		W( 109, false, SectorAction.DoorBlazeOpen ),
		W( 110, false, SectorAction.DoorBlazeClose ),
		W( 119, false, SectorAction.FloorRaiseToNearest ),
		W( 219, false, SectorAction.FloorLowerToNearest ),
		W( 220, true, SectorAction.FloorLowerToNearest ),
		W( 227, false, SectorAction.ElevatorUp ),
		W( 228, true, SectorAction.ElevatorUp ),
		W( 231, false, SectorAction.ElevatorDown ),
		W( 232, true, SectorAction.ElevatorDown ),
		W( 235, false, SectorAction.ElevatorToFloor ),
		W( 236, true, SectorAction.ElevatorToFloor ),
		W( 121, false, SectorAction.PlatBlazeDownWaitUpStay ),
		W( 124, false, SectorAction.SecretExit ),
		W( 125, false, SectorAction.Teleport, monsters: true ),
		W( 130, false, SectorAction.FloorRaiseTurbo ),
		W( 141, false, SectorAction.CeilingSilentCrushAndRaise ),
		W( 207, false, SectorAction.SilentTeleport, monsters: true ),

		// Walk over, repeatable
		W( 72, true, SectorAction.CeilingLowerAndCrush ),
		W( 73, true, SectorAction.CeilingCrushAndRaise ),
		W( 74, true, SectorAction.CeilingCrushStop ),
		W( 75, true, SectorAction.DoorClose ),
		W( 76, true, SectorAction.DoorCloseWaitOpen ),
		W( 77, true, SectorAction.CeilingFastCrushAndRaise ),
		W( 79, true, SectorAction.LightTurnOn, amount: 35 ),
		W( 80, true, SectorAction.LightTurnOn ),
		W( 81, true, SectorAction.LightTurnOn, amount: 255 ),
		W( 82, true, SectorAction.FloorLowerToLowest ),
		W( 83, true, SectorAction.FloorLowerToHighest ),
		W( 84, true, SectorAction.FloorLowerAndChange ),
		W( 86, true, SectorAction.DoorOpen ),
		W( 87, true, SectorAction.PlatPerpetualRaise ),
		W( 88, true, SectorAction.PlatDownWaitUpStay, monsters: true ),
		W( 89, true, SectorAction.PlatStop ),
		W( 90, true, SectorAction.DoorRaise ),
		W( 91, true, SectorAction.FloorRaiseToLowestCeiling ),
		W( 92, true, SectorAction.FloorRaise24 ),
		W( 93, true, SectorAction.FloorRaise24AndChange ),
		W( 94, true, SectorAction.FloorRaiseCrush ),
		W( 95, true, SectorAction.PlatRaiseToNearestAndChange ),
		W( 96, true, SectorAction.FloorRaiseToTexture ),
		W( 97, true, SectorAction.Teleport, monsters: true ),
		W( 98, true, SectorAction.FloorTurboLower ),
		W( 105, true, SectorAction.DoorBlazeRaise ),
		W( 106, true, SectorAction.DoorBlazeOpen ),
		W( 107, true, SectorAction.DoorBlazeClose ),
		W( 120, true, SectorAction.PlatBlazeDownWaitUpStay ),
		W( 126, true, SectorAction.Teleport, monsters: true ),
		W( 208, true, SectorAction.SilentTeleport, monsters: true ),
		W( 243, false, SectorAction.LineTeleport, monsters: true ),
		W( 244, true, SectorAction.LineTeleport, monsters: true ),
		W( 262, false, SectorAction.LineTeleport, monsters: true ),
		W( 263, true, SectorAction.LineTeleport, monsters: true ),
		W( 264, false, SectorAction.LineTeleport, monsters: true ),
		W( 265, true, SectorAction.LineTeleport, monsters: true ),
		W( 266, false, SectorAction.LineTeleport, monsters: true ),
		W( 267, true, SectorAction.LineTeleport, monsters: true ),
		W( 268, false, SectorAction.SilentTeleport, monsters: true ),
		W( 269, true, SectorAction.SilentTeleport, monsters: true ),
		W( 128, true, SectorAction.FloorRaiseToNearest ),
		W( 129, true, SectorAction.FloorRaiseTurbo ),

		// Switches, once
		S( 7, false, SectorAction.Stairs8 ),
		S( 9, false, SectorAction.Donut ),
		S( 11, false, SectorAction.Exit ),
		S( 14, false, SectorAction.PlatRaiseAndChange, amount: 32 ),
		S( 15, false, SectorAction.PlatRaiseAndChange, amount: 24 ),
		S( 18, false, SectorAction.FloorRaiseToNearest ),
		S( 221, false, SectorAction.FloorLowerToNearest ),
		S( 222, true, SectorAction.FloorLowerToNearest ),
		S( 229, false, SectorAction.ElevatorUp ),
		S( 230, true, SectorAction.ElevatorUp ),
		S( 233, false, SectorAction.ElevatorDown ),
		S( 234, true, SectorAction.ElevatorDown ),
		S( 237, false, SectorAction.ElevatorToFloor ),
		S( 238, true, SectorAction.ElevatorToFloor ),
		S( 20, false, SectorAction.PlatRaiseToNearestAndChange ),
		S( 21, false, SectorAction.PlatDownWaitUpStay ),
		S( 23, false, SectorAction.FloorLowerToLowest ),
		S( 29, false, SectorAction.DoorRaise ),
		S( 41, false, SectorAction.CeilingLowerToFloor ),
		S( 49, false, SectorAction.CeilingCrushAndRaise ),
		S( 50, false, SectorAction.DoorClose ),
		S( 51, false, SectorAction.SecretExit ),
		S( 55, false, SectorAction.FloorRaiseCrush ),
		S( 71, false, SectorAction.FloorTurboLower ),
		S( 101, false, SectorAction.FloorRaiseToLowestCeiling ),
		S( 102, false, SectorAction.FloorLowerToHighest ),
		S( 103, false, SectorAction.DoorOpen ),
		S( 111, false, SectorAction.DoorBlazeRaise ),
		S( 112, false, SectorAction.DoorBlazeOpen ),
		S( 113, false, SectorAction.DoorBlazeClose ),
		S( 122, false, SectorAction.PlatBlazeDownWaitUpStay ),
		S( 127, false, SectorAction.Stairs16Turbo ),
		S( 131, false, SectorAction.FloorRaiseTurbo ),
		S( 133, false, SectorAction.DoorBlazeOpen, key: Keys.Blue ),
		S( 135, false, SectorAction.DoorBlazeOpen, key: Keys.Red ),
		S( 137, false, SectorAction.DoorBlazeOpen, key: Keys.Yellow ),
		S( 140, false, SectorAction.FloorRaise512 ),

		// Switches, repeatable
		S( 42, true, SectorAction.DoorClose ),
		S( 43, true, SectorAction.CeilingLowerToFloor ),
		S( 45, true, SectorAction.FloorLowerToHighest ),
		S( 60, true, SectorAction.FloorLowerToLowest ),
		S( 61, true, SectorAction.DoorOpen ),
		S( 62, true, SectorAction.PlatDownWaitUpStay ),
		S( 63, true, SectorAction.DoorRaise ),
		S( 64, true, SectorAction.FloorRaiseToLowestCeiling ),
		S( 65, true, SectorAction.FloorRaiseCrush ),
		S( 66, true, SectorAction.PlatRaiseAndChange, amount: 24 ),
		S( 67, true, SectorAction.PlatRaiseAndChange, amount: 32 ),
		S( 68, true, SectorAction.PlatRaiseToNearestAndChange ),
		S( 69, true, SectorAction.FloorRaiseToNearest ),
		S( 70, true, SectorAction.FloorTurboLower ),
		S( 99, true, SectorAction.DoorBlazeOpen, key: Keys.Blue ),
		S( 114, true, SectorAction.DoorBlazeRaise ),
		S( 115, true, SectorAction.DoorBlazeOpen ),
		S( 116, true, SectorAction.DoorBlazeClose ),
		S( 123, true, SectorAction.PlatBlazeDownWaitUpStay ),
		S( 132, true, SectorAction.FloorRaiseTurbo ),
		S( 134, true, SectorAction.DoorBlazeOpen, key: Keys.Red ),
		S( 136, true, SectorAction.DoorBlazeOpen, key: Keys.Yellow ),
		S( 138, true, SectorAction.LightTurnOn, amount: 255 ),
		S( 139, true, SectorAction.LightTurnOn, amount: 35 ),

		// Extended switches
		S( 158, false, SectorAction.FloorRaiseToTexture ),
		S( 159, false, SectorAction.FloorLowerAndChange ),
		S( 160, false, SectorAction.FloorRaise24AndChange ),
		S( 161, false, SectorAction.FloorRaise24 ),
		S( 162, false, SectorAction.PlatPerpetualRaise ),
		S( 163, false, SectorAction.PlatStop ),
		S( 164, false, SectorAction.CeilingFastCrushAndRaise ),
		S( 165, false, SectorAction.CeilingSilentCrushAndRaise ),
		new( 166, LineTrigger.Use, false, SectorAction.CeilingRaiseToHighest, SectorAction.FloorLowerToLowest, SecondaryIfIdle: true ),
		S( 167, false, SectorAction.CeilingLowerAndCrush ),
		S( 168, false, SectorAction.CeilingCrushStop ),
		S( 169, false, SectorAction.LightTurnOn ),
		S( 170, false, SectorAction.LightTurnOn, amount: 35 ),
		S( 171, false, SectorAction.LightTurnOn, amount: 255 ),
		S( 172, false, SectorAction.LightStartStrobing ),
		S( 173, false, SectorAction.LightTurnOff ),
		S( 174, false, SectorAction.Teleport ),
		S( 175, false, SectorAction.DoorCloseWaitOpen ),
		S( 209, false, SectorAction.SilentTeleport ),
		S( 176, true, SectorAction.FloorRaiseToTexture ),
		S( 177, true, SectorAction.FloorLowerAndChange ),
		S( 178, true, SectorAction.FloorRaise512 ),
		S( 179, true, SectorAction.FloorRaise24AndChange ),
		S( 180, true, SectorAction.FloorRaise24 ),
		S( 181, true, SectorAction.PlatPerpetualRaise ),
		S( 182, true, SectorAction.PlatStop ),
		S( 183, true, SectorAction.CeilingFastCrushAndRaise ),
		S( 184, true, SectorAction.CeilingCrushAndRaise ),
		S( 185, true, SectorAction.CeilingSilentCrushAndRaise ),
		new( 186, LineTrigger.Use, true, SectorAction.CeilingRaiseToHighest, SectorAction.FloorLowerToLowest, SecondaryIfIdle: true ),
		S( 187, true, SectorAction.CeilingLowerAndCrush ),
		S( 188, true, SectorAction.CeilingCrushStop ),
		S( 192, true, SectorAction.LightTurnOn ),
		S( 193, true, SectorAction.LightStartStrobing ),
		S( 194, true, SectorAction.LightTurnOff ),
		S( 195, true, SectorAction.Teleport ),
		S( 196, true, SectorAction.DoorCloseWaitOpen ),
		S( 210, true, SectorAction.SilentTeleport ),

		// Shoot
		G( 24, false, SectorAction.FloorRaiseToLowestCeiling ),
		G( 46, true, SectorAction.DoorOpen, monsters: true ),
		G( 47, false, SectorAction.PlatRaiseToNearestAndChange ),
		G( 197, false, SectorAction.Exit ),
		G( 198, false, SectorAction.SecretExit ),

		// Continuous
		new( 48, LineTrigger.None, true, SectorAction.ScrollWall, Amount: 1 ),
		new( 85, LineTrigger.None, true, SectorAction.ScrollWall, Amount: -1 ),
		new( 255, LineTrigger.None, true, SectorAction.ScrollWall ),
		new( 2082, LineTrigger.None, true, SectorAction.ScrollWall, Amount: 1 ),
		new( 2083, LineTrigger.None, true, SectorAction.ScrollWall, Amount: -1 ),
	] );

	internal static LineSpecial Find( int id )
	{
		var action = id switch
		{
			>= 0x2f80 and < 0x3000 => SectorAction.GeneralizedCrusher,
			>= 0x3000 and < 0x3400 => SectorAction.GeneralizedStairs,
			>= 0x3400 and < 0x3800 => SectorAction.GeneralizedLift,
			>= 0x3800 and < 0x4000 => SectorAction.GeneralizedDoor,
			>= 0x4000 and < 0x8000 when (id & 0x1000) == 0 => SectorAction.GeneralizedPlane,
			_ => SectorAction.None
		};
		if ( action == SectorAction.None ) return ById.GetValueOrDefault( id );
		var trigger = ((id >> 1) & 3) switch { 0 => LineTrigger.Walk, 1 => LineTrigger.Use, 2 => LineTrigger.Shoot, _ => LineTrigger.Push };
		if ( IsLockedDoor( id ) )
		{
			// Locked doors share the movement settings of a door with a 150-tic wait.
			return new( id, trigger, (id & 1) != 0, action, Amount: 0x3d00 | (id & 63), Key: Keys.All );
		}
		return new( id, trigger, (id & 1) != 0, action, Amount: id, Monsters: !ChangesFlat( action, id ) && (id & (action == SectorAction.GeneralizedDoor ? 128 : 32)) != 0 );
	}

	internal static bool ChangesFlat( SectorAction action, int amount ) =>
		action is SectorAction.PlatRaiseAndChange or SectorAction.PlatRaiseToNearestAndChange or SectorAction.FloorLowerAndChange or SectorAction.FloorRaise24AndChange
			|| (action == SectorAction.GeneralizedPlane && (amount & 0xc00) != 0);

	internal static bool IsGeneralized( int id ) => id is >= 0x2f80 and < 0x8000;
	internal static bool IsLockedDoor( int id ) => id is >= 0x3800 and < 0x3c00;

	private static IReadOnlyDictionary<int, LineSpecial> Build( LineSpecial[] specials ) => specials.ToDictionary( s => s.Id );

	private static LineSpecial D( int id, bool repeat, SectorAction action, bool monsters = false, Keys key = Keys.None )
		=> new( id, LineTrigger.Push, repeat, action, Monsters: monsters, Key: key );

	private static LineSpecial W( int id, bool repeat, SectorAction action, SectorAction secondary = SectorAction.None, int amount = 0, bool monsters = false )
		=> new( id, LineTrigger.Walk, repeat, action, secondary, amount, monsters );

	private static LineSpecial S( int id, bool repeat, SectorAction action, int amount = 0, Keys key = Keys.None )
		=> new( id, LineTrigger.Use, repeat, action, Amount: amount, Key: key );

	private static LineSpecial G( int id, bool repeat, SectorAction action, bool monsters = false )
		=> new( id, LineTrigger.Shoot, repeat, action, Monsters: monsters );
}
