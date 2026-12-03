using Sandbox.Animation;
using Sandbox.Mounting;

namespace UnrealEngine2.Postal2.Weapons;

internal sealed class RequestGestureGraph( RequestGestureSetup gesture, string idle, float idleSpeed ) : ResourceLoader<GameMount>
{
	protected override object Load()
	{
		string path = $"mount://{Host.Ident}/{gesture.Mesh}";
		var graph = new GraphBuilder().WithSkeleton( Skeleton.Load( $"{path}/skeleton.skel" ) );
		var machine = graph.StateMachine();
		var fade = new GraphBuilder.TransitionSettings { Duration = Weapon.FireTweenDuration };
		var extra = gesture.Variation > 0 ? graph.FloatParameter( "gesture_speed", 1, 1 + gesture.Variation / gesture.Speed ) : default;
		var deploy = graph.BoolParameter( "b_deploy" );
		var attack = graph.BoolParameter( "b_attack" );
		var accepted = gesture.Petition is null ? default : graph.BoolParameter( "sign" );
		var rest = State( idle, idleSpeed, loop: true );
		var draw = State( gesture.Draw, gesture.DrawSpeed );
		var begin = State( gesture.Begin, gesture.Speed, variable: true );
		machine.AddTransition( rest, draw, deploy, fade );
		machine.AddTransition( draw, rest, machine.Completed( draw ), fade );
		var request = gesture.Petition is null ? begin : WeaponTween.Before( graph, machine,
			Clip.Load( $"{path}/{gesture.Begin}.anim" ), begin, Weapon.FireTweenDuration );
		machine.AddTransition( rest, request, attack, fade );
		if ( gesture.End is null ) machine.AddTransition( begin, rest, machine.Completed( begin ), fade );
		else
		{
			var end = State( gesture.End, gesture.Speed, variable: true );
			machine.AddTransition( begin, end, machine.Completed( begin ), fade );
			machine.AddTransition( end, rest, machine.Completed( end ), fade );
		}
		if ( gesture.Petition is not null )
		{
			var sign = State( "GetSignature", gesture.Speed );
			var first = WeaponTween.Before( graph, machine, Clip.Load( $"{path}/GetSignature.anim" ), sign, Weapon.FireTweenDuration );
			machine.AddTransition( rest, first, accepted, fade );
			machine.AddTransition( begin, first, accepted, fade );
			machine.AddTransition( sign, rest, machine.Completed( sign ), fade );
		}
		return graph.Create( machine.Build(), Path );

		GraphBuilder.StateMachineBuilder.State State( string clip, float speed, bool variable = false, bool loop = false )
		{
			var pose = graph.Clip( Clip.Load( $"{path}/{clip}.anim" ), new() { Speed = speed, Looping = loop, SampleRootMotion = false } );
			return machine.AddState( variable && extra != default ? graph.SpeedScale( pose, extra ) : pose );
		}
	}
}
