using Sandbox.Animation;
using Sandbox.Mounting;

namespace UnrealEngine2.Postal2.Weapons;

internal sealed record ModeClips( string Idle, string Draw, string Shoot, string Reload, string Switch, float FireSpeed, float Accuracy );
internal sealed record AutoFireCycle( string Prep, float PrepSpeed, string Loop, float LoopSpeed, string End, float EndSpeed );

internal sealed class SelectFireGraph( string mesh, ModeClips semi, ModeClips auto, float idleSpeed, float drawSpeed, float switchSpeed, float reloadSpeed, AutoFireCycle cycle ) : ResourceLoader<GameMount>
{
	protected override object Load()
	{
		string model = $"mount://{Host.Ident}/models/{mesh}.vmdl";
		var builder = new GraphBuilder().WithSkeleton( Skeleton.Load( $"{model}/skeleton.skel" ) );
		var automatic = builder.BoolParameter( "automatic" );
		var deployTrigger = builder.BoolParameter( "b_deploy" );
		var attackTrigger = builder.BoolParameter( "b_attack" );
		var reloadTrigger = builder.BoolParameter( "b_reload" );
		var switchTrigger = builder.BoolParameter( "b_switch" );
		var cycling = cycle is null ? default : builder.BoolParameter( "cycling" );
		var manual = builder.Not( automatic );
		var machine = builder.StateMachine();
		var fade = new GraphBuilder.TransitionSettings { Duration = 0.05f };
		var cut = new GraphBuilder.TransitionSettings { Duration = 0 };
		GraphBuilder.Node ClipNode( string name, float speed, bool loop ) =>
			builder.Clip( Clip.Load( $"{model}/{name}.anim" ), new() { Speed = speed, Looping = loop, SampleRootMotion = false } );
		GraphBuilder.StateMachineBuilder.State State( string first, string second, float firstSpeed, float secondSpeed, bool loop = false ) =>
			machine.AddState( builder.ClipSelector( (ClipNode( first, firstSpeed, loop ), manual), (ClipNode( second, secondSpeed, loop ), automatic) ) );

		var idle = State( semi.Idle, auto.Idle, idleSpeed, idleSpeed, true );
		if ( cycle is not null )
		{
			var prep = machine.AddState( ClipNode( cycle.Prep, cycle.PrepSpeed, false ) );
			var loop = machine.AddState( ClipNode( cycle.Loop, cycle.LoopSpeed, true ) );
			var end = machine.AddState( ClipNode( cycle.End, cycle.EndSpeed, false ) );
			machine.AddTransition( idle, prep, cycling, cut );
			machine.AddTransition( prep, loop, builder.StateCompletedCondition( prep, 0, default ), cut );
			machine.AddTransition( loop, end, builder.Not( cycling ), cut );
			machine.AddTransition( end, idle, builder.StateCompletedCondition( end, 0, default ), cut );
		}
		Action( State( semi.Draw, auto.Draw, drawSpeed, drawSpeed ), deployTrigger );
		Action( State( semi.Shoot, auto.Shoot, semi.FireSpeed, auto.FireSpeed ), attackTrigger );
		Action( State( semi.Reload, auto.Reload, reloadSpeed, reloadSpeed ), reloadTrigger );
		var changeMode = State( semi.Switch, auto.Switch, switchSpeed, switchSpeed );
		machine.AddTransition( idle, changeMode, switchTrigger, cut );
		machine.AddTransition( changeMode, idle, builder.StateCompletedCondition( changeMode, 0, default ), fade );
		return builder.Create( machine.Build(), Path );

		void Action( GraphBuilder.StateMachineBuilder.State state, GraphBuilder.Node trigger )
		{
			machine.AddTransition( idle, state, trigger, fade );
			machine.AddTransition( state, idle, builder.StateCompletedCondition( state, fade.Duration, default ), fade );
		}
	}
}
