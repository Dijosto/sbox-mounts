using System.Collections.Generic;
using System.Linq;

namespace Unity.Formats;

/// <summary>
/// The first layer of an animator controller: its states, each playing one of the controller's clips, and the
/// transitions between them.
/// </summary>
internal sealed class UnityStateMachine
{
	/// <summary>
	/// A way out of a state. One with no conditions and an exit time is taken on its own once the state has played
	/// <see cref="ExitTime"/> times its clip's length; the rest wait for the game to set a parameter.
	/// </summary>
	/// <param name="Triggers">The parameters that must be set for it to be taken, by their hashes in the controller.</param>
	public readonly record struct Transition( int Destination, bool HasExitTime, float ExitTime, int Conditions, uint[] Triggers );

	/// <param name="Clip">Index into the controller's clips, or -1 for a state that plays nothing.</param>
	public readonly record struct State( int Clip, float Speed, Transition[] Transitions );

	/// <summary>A state the machine opens with, and how long it plays before the next (forever for the last).</summary>
	public readonly record struct Step( int Clip, float Speed, float ExitTime );

	public State[] States = [];
	public int Default;
	public Transition[] FromAnyState = [];

	/// <summary>
	/// The machine of a controller's first layer, or null when it has none.
	/// </summary>
	public static UnityStateMachine Read( UnityStruct controller, int layer = 0 )
	{
		var constant = controller.Struct( "m_Controller" );
		var machines = constant?.Array( "m_StateMachineArray" );
		if ( machines is null || layer >= machines.Length ) return null;
		var machine = Data( (UnityStruct)machines[layer] );

		var read = new UnityStateMachine
		{
			States = machine.Array( "m_StateConstantArray" ).Select( s => ReadState( Data( (UnityStruct)s ) ) ).ToArray(),
			FromAnyState = machine.Array( "m_AnyStateTransitionConstantArray" ).Select( t => ReadTransition( Data( (UnityStruct)t ), "m_DestinationState" ) ).ToArray()
		};

		// The entry is a selector whose first way out names the default state.
		foreach ( UnityStruct selector in machine.Array( "m_SelectorStateConstantArray" ) )
		{
			var entry = Data( selector );
			if ( !entry.Bool( "m_IsEntry" ) ) continue;
			var ways = entry.Array( "m_TransitionConstantArray" );
			if ( ways.Length > 0 ) read.Default = Data( (UnityStruct)ways[0] ).Int( "m_Destination" );
			break;
		}
		if ( read.Default < 0 || read.Default >= read.States.Length ) read.Default = 0;
		return read;
	}

	/// <summary>
	/// How many layers of machines the controller has.
	/// </summary>
	public static int Layers( UnityStruct controller ) => controller.Struct( "m_Controller" )?.Array( "m_StateMachineArray" ).Length ?? 0;

	/// <summary>
	/// The names of the controller's parameters, by their hashes.
	/// </summary>
	public static Dictionary<uint, string> Names( UnityStruct controller )
	{
		var names = new Dictionary<uint, string>();
		foreach ( var entry in controller.Array( "m_TOS" ) )
		{
			if ( entry is not UnityStruct pair ) continue;
			pair = Data( pair );
			if ( pair.String( "second" ) is { } name ) names[(uint)pair.Long( "first" )] = name;
		}
		return names;
	}

	/// <summary>
	/// The state a trigger starts, by the trigger's hash: by a transition from any state, or from the default one.
	/// </summary>
	public Dictionary<uint, int> Started()
	{
		var started = new Dictionary<uint, int>();
		var ways = FromAnyState.AsEnumerable();
		if ( Default >= 0 && Default < States.Length ) ways = ways.Concat( States[Default].Transitions );
		foreach ( var way in ways )
		{
			if ( way.Destination < 0 || way.Destination >= States.Length ) continue;
			foreach ( uint trigger in way.Triggers ) started.TryAdd( trigger, way.Destination );
		}
		return started;
	}

	/// <summary>
	/// What the machine plays from a state on: its clip, then each it leads to by itself.
	/// </summary>
	public (List<Step> Steps, int RepeatFrom) From( int state ) => Follow( state );

	/// <summary>
	/// What the machine plays from the start, and the step it goes back to after the last (-1 when the last plays on).
	/// That is the default state, unless it plays nothing: then the game starts the machine with a parameter, and the
	/// state it starts is the one that leads on furthest by itself (an intro that ends in its last pose, rather than the
	/// pose alone). Each state then leads to the next by its exit time, until one leads nowhere by itself, or back to a
	/// state already played: from there it goes round again (a monkey searching, picking, searching).
	/// </summary>
	public (List<Step> Steps, int RepeatFrom) Opening()
	{
		int start = Default;
		if ( States.Length == 0 ) return ([], -1);
		if ( States[start].Clip < 0 )
		{
			int longest = 0;
			foreach ( var way in FromAnyState )
			{
				if ( way.Destination < 0 || way.Destination >= States.Length || States[way.Destination].Clip < 0 ) continue;
				int length = Follow( way.Destination ).Steps.Count;
				if ( length > longest ) (start, longest) = (way.Destination, length);
			}
		}
		return Follow( start );
	}

	(List<Step> Steps, int RepeatFrom) Follow( int start )
	{
		var steps = new List<Step>();

		// Where each state played falls among the steps: the step of its clip, or of the next state's when it has none.
		var stepAt = new Dictionary<int, int>();
		for ( int state = start; state >= 0 && state < States.Length; )
		{
			stepAt[state] = steps.Count;
			var current = States[state];
			var onward = current.Transitions.FirstOrDefault( t => t.Conditions == 0 && t.HasExitTime && t.Destination >= 0 && t.Destination < States.Length );
			bool leads = onward != default;
			// A transition goes when the state's time passes its exit time; one at 0 is first passed when the clip comes round
			// to its start again, after a whole length (seagulls flying one way then the other).
			float exit = !leads ? float.PositiveInfinity : onward.ExitTime > 0 ? onward.ExitTime : 1;
			if ( current.Clip >= 0 ) steps.Add( new Step( current.Clip, current.Speed, exit ) );
			if ( !leads ) break;
			if ( stepAt.TryGetValue( onward.Destination, out int back ) )
			{
				// A round with nothing to play in it can't be gone round; the last step plays on instead.
				if ( back >= steps.Count || current.Clip < 0 ) break;
				return (steps, back);
			}
			state = onward.Destination;
		}

		if ( steps.Count > 0 && float.IsFinite( steps[^1].ExitTime ) ) steps[^1] = steps[^1] with { ExitTime = float.PositiveInfinity };
		return (steps, -1);
	}

	static State ReadState( UnityStruct state )
	{
		// A state plays a blend tree; a plain one is a single node naming its clip.
		int clip = -1;
		var trees = state.Array<int>( "m_BlendTreeConstantIndexArray" );
		var constants = state.Array( "m_BlendTreeConstantArray" );
		if ( trees.Length > 0 && trees[0] >= 0 && trees[0] < constants.Length )
		{
			var nodes = Data( (UnityStruct)constants[trees[0]] ).Array( "m_NodeArray" );
			for ( int i = 0; i < nodes.Length && clip < 0; i++ )
			{
				var node = Data( (UnityStruct)nodes[i] );
				if ( node.Array<uint>( "m_ChildIndices" ).Length == 0 ) clip = node.Int( "m_ClipID" );
			}
		}

		return new State( clip, state.Float( "m_Speed" ),
			state.Array( "m_TransitionConstantArray" ).Select( t => ReadTransition( Data( (UnityStruct)t ), "m_DestinationState" ) ).ToArray() );
	}

	// A condition of this mode is met by a trigger or a switch being set.
	const int IfSet = 1;

	static Transition ReadTransition( UnityStruct transition, string destination ) => new(
		transition.Int( destination ),
		transition.Bool( "m_HasExitTime" ),
		transition.Float( "m_ExitTime" ),
		transition.Array( "m_ConditionConstantArray" ).Length,
		[.. transition.Array( "m_ConditionConstantArray" ).Select( c => Data( (UnityStruct)c ) ).Where( c => c.Int( "m_ConditionMode" ) == IfSet ).Select( c => (uint)c.Long( "m_EventID" ) )] );

	// Each element of the controller's arrays holds its fields under "data".
	static UnityStruct Data( UnityStruct value ) => value.Struct( "data" ) ?? value;
}
