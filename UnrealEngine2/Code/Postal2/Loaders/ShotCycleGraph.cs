using Sandbox.Animation;
using Sandbox.Mounting;

namespace UnrealEngine2.Postal2.Weapons;

internal sealed class ShotCycleGraph( string mesh, float idle, float draw, float primary, float alternate, float reload, float prep = 0, float charge = 0, float maxSpeedExtra = 0, string reloadClip = "Load", bool skipEmptyReload = false, string alternateReloadClip = null ) : ResourceLoader<GameMount>
{
	protected override object Load()
	{
		var path = $"mount://{Host.Ident}/{mesh}";
		var graph = new GraphBuilder().WithSkeleton( Skeleton.Load( $"{path}/skeleton.skel" ) );
		var deploy = graph.BoolParameter( "b_deploy" );
		var attack = graph.BoolParameter( "b_attack" );
		var altAttack = graph.BoolParameter( "b_attack2" );
		var empty = skipEmptyReload ? graph.BoolParameter( "last_round" ) : default;
		var begin = prep > 0 ? graph.BoolParameter( "prep_throw" ) : default;
		var extra = maxSpeedExtra > 0 ? graph.FloatParameter( "throw_speed_extra", 0, maxSpeedExtra ) : default;
		var machine = graph.StateMachine();
		var fade = new GraphBuilder.TransitionSettings { Duration = 0.05f };
		var rest = State( "Idle", idle, true );
		var equip = State( "Load", draw );
		var release = State( "Shoot1", primary, variableSpeed: true );
		var drop = State( "Shoot2", alternate, variableSpeed: true );
		var next = State( reloadClip, reload );
		machine.AddTransition( rest, equip, deploy, fade );
		machine.AddTransition( equip, rest, machine.Completed( equip ), fade );
		if ( prep > 0 )
		{
			var pullPin = State( "Shoot1Prep", prep );
			var windup = State( "ShootDistance", charge );
			var held = State( "ShootDistanceMax", 1, true );
			machine.AddTransition( rest, pullPin, begin, fade );
			machine.AddTransition( pullPin, release, attack, fade );
			machine.AddTransition( pullPin, windup, machine.Completed( pullPin ), fade );
			machine.AddTransition( windup, release, attack, fade );
			machine.AddTransition( windup, held, machine.Completed( windup ), fade );
			machine.AddTransition( held, release, attack, fade );
		}
		else machine.AddTransition( rest, Entry( "Shoot1", release ), attack, fade );
		machine.AddTransition( rest, Entry( "Shoot2", drop ), altAttack, fade );
		if ( skipEmptyReload )
		{
			machine.AddTransition( release, rest, graph.And( empty, machine.Completed( release ) ), fade );
			machine.AddTransition( drop, rest, graph.And( empty, machine.Completed( drop ) ), fade );
		}
		machine.AddTransition( release, Entry( reloadClip, next ), machine.Completed( release ), fade );
		var altReload = alternateReloadClip is null ? next : State( alternateReloadClip, reload );
		machine.AddTransition( drop, Entry( alternateReloadClip ?? reloadClip, altReload ), machine.Completed( drop ), fade );
		if ( alternateReloadClip is not null ) machine.AddTransition( altReload, rest, machine.Completed( altReload ), fade );
		machine.AddTransition( next, rest, machine.Completed( next ), fade );
		return graph.Create( machine.Build(), Path );

		GraphBuilder.StateMachineBuilder.State Entry( string name, GraphBuilder.StateMachineBuilder.State playing ) =>
			alternateReloadClip is null ? playing : WeaponTween.Before( graph, machine, Clip.Load( $"{path}/{name}.anim" ), playing, Weapon.FireTweenDuration );

		GraphBuilder.StateMachineBuilder.State State( string name, float speed, bool loop = false, bool variableSpeed = false )
		{
			var clip = graph.Clip( Clip.Load( $"{path}/{name}.anim" ), new() { Speed = speed, Looping = loop, SampleRootMotion = false } );
			return machine.AddState( variableSpeed && extra != default ? graph.SpeedScale( clip, graph.Add( extra, 1f ) ) : clip );
		}
	}
}
