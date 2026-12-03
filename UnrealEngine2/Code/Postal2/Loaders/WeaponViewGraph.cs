using Sandbox.Animation;
using Sandbox.Mounting;
using System.Linq;

namespace UnrealEngine2.Postal2.Weapons;

internal readonly record struct SwingClip( string Name, bool Secondary = false )
{
	public string Trigger => Secondary ? $"alt_{Name}" : Name;
}

internal sealed record AttackAnimations( float ShootSpeed, float ShootSpeedVariation, float AlternateSpeed, float ReloadSpeed = 0 )
{
	public SwingClip[] Swings { get; init; }
	public float? RightPunchVariation { get; init; }
	public float ChargeSpeed { get; init; }
	public float ReleaseFrame { get; init; }
}

internal sealed class WeaponViewGraph( string modelPath, float idleSpeed, float drawSpeed, AttackAnimations attacks = null, string idle = "Idle", string draw = "Load" ) : ResourceLoader<GameMount>
{
	public HandGestureSetup Gestures { get; init; }
	public (string Clip, float Speed, int Weight)[] IdleVariations { get; init; }
	public float ZoomSpeed { get; init; }
	public (float WaitSpeed, float WaitVariation, float CatchSpeed)? ReturningBlade { get; init; }
	public float FireTween { get; init; }
	public float DeployBlend { get; init; } = 0.05f;

	protected override object Load()
	{
		string model = $"mount://{Host.Ident}/{modelPath}";
		var builder = new GraphBuilder().WithSkeleton( Skeleton.Load( $"{model}/skeleton.skel" ) );
		var attack = attacks is null ? default : builder.BoolParameter( "b_attack" );
		var alternate = attacks?.AlternateSpeed > 0 ? builder.BoolParameter( "b_attack2" ) : default;
		var charge = attacks?.ChargeSpeed > 0 ? builder.BoolParameter( "wind_up" ) : default;
		var deploy = builder.BoolParameter( "b_deploy" );
		var bladeCaught = ReturningBlade.HasValue ? builder.BoolParameter( "blade_caught" ) : default;
		var zoomIn = ZoomSpeed > 0 ? builder.BoolParameter( "b_zoom_in" ) : default;
		var zoomOut = ZoomSpeed > 0 ? builder.BoolParameter( "b_zoom_out" ) : default;
		var reloading = attacks is null ? default : builder.BoolParameter( "b_reload" );
		float variation = attacks is null ? 0 : System.Math.Max( attacks.ShootSpeedVariation / attacks.ShootSpeed, attacks.RightPunchVariation ?? 0 );
		var extraSpeed = variation > 0 ? builder.FloatParameter( "fire_speed_extra", 0, variation ) : default;
		var swings = attacks?.Swings?.Select( swing => (swing, trigger: builder.BoolParameter( swing.Trigger )) ).ToArray();
		var gestures = Gestures?.Clips.Select( name => (name, trigger: builder.BoolParameter( name )) ).ToArray();
		var gestureSpeed = Gestures?.Variation > 0 ? builder.FloatParameter( "gesture_speed", 1, 1 + Gestures.Variation / System.Math.Min( Gestures.PrimarySpeed, Gestures.SecondarySpeed ) ) : default;
		var machine = builder.StateMachine();
		GraphBuilder.Node Play( string name, float speed, bool loop = false, GraphBuilder.Node restart = default ) =>
			builder.Clip( Clip.Load( $"{model}/{name}.anim" ), new() { Speed = speed, Looping = loop, ResetTime = restart, SampleRootMotion = false } );

		var idleState = machine.AddState( IdleVariations is null ? Play( idle, idleSpeed, true ) : VaryIdle() );
		var drawState = machine.AddState( Play( draw, drawSpeed ) );
		var fade = new GraphBuilder.TransitionSettings { Duration = 0.05f };
		AddAction( drawState, deploy, new GraphBuilder.TransitionSettings { Duration = DeployBlend } );
		if ( ReturningBlade is { } blade )
		{
			var clip = Clip.Load( $"{model}/Shoot2.anim" );
			var release = Base.AnimationNotify.TimeOf( clip, "NotifyMacheteThrow" ) / clip.Duration;
			var toss = machine.AddState( Play( "Shoot2", attacks.AlternateSpeed ) );
			var waiting = machine.AddState( Cycle( () => builder.SpeedScale( Play( "BladeWait", 1 ),
				builder.RandomFloat( blade.WaitSpeed, blade.WaitSpeed + blade.WaitVariation ) ) ) );
			var caught = machine.AddState( Play( "BladeCatch", blade.CatchSpeed ) );
			machine.AddTransition( idleState, toss, alternate, fade );
			machine.AddTransition( toss, waiting, machine.TimeCondition( toss, new() { Value = release, Comparison = GraphBuilder.StateMachineBuilder.TimeComparison.GreaterThanEqual } ), fade );
			machine.AddTransition( waiting, caught, bladeCaught, fade );
			machine.AddTransition( caught, idleState, machine.Completed( caught ), fade );
		}
		if ( attacks?.ChargeSpeed > 0 )
		{
			var clip = Clip.Load( $"{model}/Shoot1Right.anim" );
			float wait = Base.AnimationNotify.TimeOf( clip, "Notify_WaitToSwing" ) / clip.Duration;
			var windup = machine.AddState( builder.SpeedScale( Play( "Shoot1Right", attacks.ChargeSpeed ), builder.Add( extraSpeed, 1f ) ) );
			var held = machine.AddState( builder.Pose( clip, new GraphBuilder.PoseSettings { FixedTime = wait } ) );
			var strike = machine.AddState( builder.SpeedScale( Play( "Shoot1Right", attacks.AlternateSpeed ), builder.Add( extraSpeed, 1f ) ) );
			var release = new GraphBuilder.TransitionSettings { Duration = 0.05f, TimeOffset = attacks.ReleaseFrame };
			machine.AddTransition( idleState, windup, charge, fade );
			machine.AddTransition( windup, strike, alternate, release );
			machine.AddTransition( windup, held, machine.TimeCondition( windup, new() { Value = wait, Comparison = GraphBuilder.StateMachineBuilder.TimeComparison.GreaterThanEqual } ), new GraphBuilder.TransitionSettings { Duration = 0 } );
			machine.AddTransition( held, strike, alternate, release );
			machine.AddTransition( strike, idleState, machine.Completed( strike ), fade );
		}
		if ( ZoomSpeed > 0 )
		{
			AddAction( machine.AddState( Play( "StartZoom", ZoomSpeed ) ), zoomIn );
			AddAction( machine.AddState( Play( "EndZoom", ZoomSpeed ) ), zoomOut );
		}
		if ( gestures is not null )
		{
			foreach ( var (name, trigger) in gestures )
			{
				var pose = Play( name, Gestures.Speed( name ), restart: trigger );
				if ( Gestures.Variation > 0 ) pose = builder.SpeedScale( pose, gestureSpeed );
				AddAction( machine.AddState( pose ), trigger );
			}
		}
		if ( swings is not null )
		{
			foreach ( var (swing, trigger) in swings )
			{
				var pose = Play( swing.Name, swing.Secondary ? attacks.AlternateSpeed : attacks.ShootSpeed, restart: trigger );
				if ( variation > 0 ) pose = builder.SpeedScale( pose, builder.Add( extraSpeed, 1f ) );
				AddAction( machine.AddState( pose ), trigger );
			}
		}
		else if ( attacks is not null )
		{
			var shoot = Play( "Shoot1", attacks.ShootSpeed, restart: FireTween > 0 ? default : attack );
			if ( attacks.ShootSpeedVariation > 0 ) shoot = builder.SpeedScale( shoot, builder.Add( extraSpeed, 1f ) );
			var firing = machine.AddState( shoot );
			if ( FireTween > 0 )
			{
				// A timed hold preserves the part of a tick left over when the blend to frame zero ends.
				var clip = Clip.Load( $"{model}/Shoot1.anim" );
				var hold = new ClipBuilder { Skeleton = clip.Skeleton, FrameRate = 1 / clip.Duration };
				var pose = clip.Skeleton.Bones.Select( b => clip.GetLocalTransform( 0, b.Index ) ).ToArray();
				hold.AddFrame( pose ).AddFrame( pose );
				var first = machine.AddState( builder.Clip( hold.Create(), new GraphBuilder.ClipSettings { Looping = false } ) );
				var tween = new GraphBuilder.TransitionSettings { Duration = FireTween };
				machine.AddTransition( idleState, first, attack, tween );
				machine.AddTransition( firing, first, attack, tween );
				var ready = machine.TimeCondition( first, new() { Type = GraphBuilder.StateMachineBuilder.TimeComparisonType.TimeInState,
					Comparison = GraphBuilder.StateMachineBuilder.TimeComparison.GreaterThanEqual, Value = FireTween } );
				machine.AddTransition( first, firing, ready, new GraphBuilder.TransitionSettings
				{
					Duration = 0, TimeMode = GraphBuilder.TransitionTimeMode.MatchSourceTime,
					MatchTimeInSeconds = true, TimeOffset = -FireTween
				} );
				machine.AddTransition( firing, idleState, machine.Completed( firing ), new GraphBuilder.TransitionSettings { Duration = 0 } );
			}
			else AddAction( firing, attack );
			if ( attacks.AlternateSpeed > 0 )
				AddAction( machine.AddState( Play( "Shoot2", attacks.AlternateSpeed ) ), alternate );
			if ( attacks.ReloadSpeed > 0 && Host.HasSequence( model, "Reload" ) ) AddAction( machine.AddState( Play( "Reload", attacks.ReloadSpeed ) ), reloading );
		}
		return builder.Create( machine.Build(), Path );

		GraphBuilder.Node VaryIdle()
		{
			// The weapon chooses another idle whenever the previous clip finishes.
			int weight = IdleVariations.Sum( v => v.Weight );
			return Cycle( () => builder.ClipVariation( builder.RandomFloat( 0, weight ),
				IdleVariations.Select( v => (Play( v.Clip, v.Speed ), v.Weight) ).ToArray() ) );
		}

		GraphBuilder.Node Cycle( System.Func<GraphBuilder.Node> nextClip )
		{
			var cycle = builder.StateMachine();
			var first = cycle.AddState( nextClip() );
			var next = cycle.AddState( nextClip() );
			var cut = new GraphBuilder.TransitionSettings { Duration = 0 };
			cycle.AddTransition( first, next, cycle.Completed( first ), cut );
			cycle.AddTransition( next, first, cycle.Completed( next ), cut );
			return cycle.Build();
		}

		void AddAction( GraphBuilder.StateMachineBuilder.State action, GraphBuilder.Node trigger, GraphBuilder.TransitionSettings blend = null )
		{
			blend ??= fade;
			machine.AddTransition( idleState, action, trigger, blend );
			machine.AddTransition( action, idleState, builder.StateCompletedCondition( action, blend.Duration, default ), blend );
		}
	}
}
