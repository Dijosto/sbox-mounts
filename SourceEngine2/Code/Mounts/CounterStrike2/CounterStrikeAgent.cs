using Sandbox;
using Sandbox.Animation;
using Sandbox.Npcs;
using Sandbox.Npcs.Schedules;

namespace CounterStrike2;

/// <summary>A patrolling agent driven by the mounted third-person animation graph.</summary>
public sealed class CounterStrikeAgent : BaseNpc
{
	public override string Faction => Factions.Ally;

	protected override BaseSchedule SelectSchedule()
	{
		if ( Senses?.Disturbance is { } disturbance )
		{
			var investigate = GetSchedule<InvestigateSchedule>();
			investigate.TargetPosition = disturbance.Position;
			return investigate;
		}

		return GetSchedule<WanderSchedule>();
	}

	protected override void OnStart()
	{
		base.OnStart();
		if ( Renderer.IsValid() )
		{
			Renderer.UseAnimGraph = true;
			Renderer.Animation.Graph = Graph.Load( "mount://cs2/animation/graphs/worldmodel/worldmodel.ag" );
		}
	}

	float previousSpeed;

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( !Renderer.IsValid() || Renderer.Animation.Graph is null || !Animation.IsValid() )
			return;

		var parameters = Renderer.Animation.Parameters;
		var velocity = WorldRotation.Inverse * Animation.MoveVelocity;
		var speed = velocity.WithZ( 0 ).Length;
		parameters.TrySet( "move_type", Animation.IsGrounded ? "move_type_ground" : "move_type_air" );
		parameters.TrySet( "move_speed_horizontal", speed );
		parameters.TrySet( "move_speed_horizontal_previous", previousSpeed );
		parameters.TrySet( "move_speed_x", velocity.x );
		parameters.TrySet( "move_speed_y", velocity.y );
		previousSpeed = speed;

		var look = Animation.IsLooking ? WorldRotation.Inverse * (Animation.CalculateLookPosition() - EyePosition) : Vector3.Forward;
		var angles = look.EulerAngles;
		parameters.TrySet( "aim_angle_pitch", angles.pitch );
		parameters.TrySet( "aim_angle_yaw", angles.yaw );
	}
}
