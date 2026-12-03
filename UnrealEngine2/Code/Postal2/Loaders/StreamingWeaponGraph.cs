using Sandbox.Animation;
using Sandbox.Mounting;
using System.Linq;

namespace UnrealEngine2.Postal2.Weapons;

internal sealed record StreamClips( string Start, string Cut, string End, string[] Swings );

internal sealed class StreamingWeaponGraph( string mesh, float idle, float draw, float prep, float cut, float end, float alternate, StreamClips clips ) : ResourceLoader<GameMount>
{
	public float LoopVariation { get; init; }

	protected override object Load()
	{
		var model = $"mount://{Host.Ident}/{mesh}";
		var graph = new GraphBuilder().WithSkeleton( Skeleton.Load( $"{model}/skeleton.skel" ) );
		var deploy = graph.BoolParameter( "b_deploy" );
		var attack = graph.BoolParameter( "b_attack" );
		var endCut = graph.BoolParameter( "end_cut" );
		var extra = LoopVariation > 0 ? graph.FloatParameter( "fire_speed_extra", 0, LoopVariation ) : default;
		var swings = clips.Swings.Select( name => (name, trigger: graph.BoolParameter( name )) ).ToArray();
		var machine = graph.StateMachine();
		var fade = new GraphBuilder.TransitionSettings { Duration = 0.05f };
		var rest = State( "Idle", idle, true );
		var equip = State( "Load", draw );
		var start = State( clips.Start, prep );
		var cutClip = graph.Clip( Clip.Load( $"{model}/{clips.Cut}.anim" ), new() { Speed = cut, Looping = true, SampleRootMotion = false } );
		if ( extra != default ) cutClip = graph.SpeedScale( cutClip, graph.Add( extra, 1f ) );
		var loop = machine.AddState( cutClip );
		var stop = State( clips.End, end );
		machine.AddTransition( rest, equip, deploy, fade );
		machine.AddTransition( equip, rest, machine.Completed( equip ), fade );
		machine.AddTransition( rest, start, attack, fade );
		machine.AddTransition( start, stop, endCut, fade );
		machine.AddTransition( start, loop, machine.Completed( start ), fade );
		machine.AddTransition( loop, stop, endCut, fade );
		machine.AddTransition( stop, rest, machine.Completed( stop ), fade );
		foreach ( var (name, trigger) in swings )
		{
			var swing = State( name, alternate );
			machine.AddTransition( rest, swing, trigger, fade );
			machine.AddTransition( swing, rest, machine.Completed( swing ), fade );
		}
		return graph.Create( machine.Build(), Path );

		GraphBuilder.StateMachineBuilder.State State( string name, float speed, bool looped = false ) =>
			machine.AddState( graph.Clip( Clip.Load( $"{model}/{name}.anim" ), new() { Speed = speed, Looping = looped, SampleRootMotion = false } ) );
	}
}
