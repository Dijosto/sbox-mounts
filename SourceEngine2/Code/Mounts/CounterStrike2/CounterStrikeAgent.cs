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

		return GetSchedule<AgentMovementSchedule>();
	}

	protected override void OnStart()
	{
		base.OnStart();
		if ( Renderer.IsValid() )
		{
			AgentRifle.Attach( Renderer );
			Renderer.UseAnimGraph = true;
			Renderer.Animation.Graph = Graph.Load( "mount://cs2/animation/graphs/worldmodel/worldmodel.ag" );
			if ( Renderer.Animation.Graph is { IsError: false } )
			{
				var parameters = Renderer.Animation.Parameters;
				parameters.Set( "weapon_category", "weapon_category_rifle" );
				parameters.Set( "weapon_type", "weapon_m4a1" );
				parameters.Set( "weapon_action_speedscale", 1f );
			}
		}
	}

	[Sync( SyncFlags.FromHost )] internal bool IsCrouching { get; set; }
	float previousSpeed;
	bool wasGrounded;
	string moveDirection = "N";
	TimeUntil nextLook;
	bool lookUp = true;
	Angles aimAngles;

	void ChooseLookTarget()
	{
		if ( !Networking.IsHost || !nextLook || Health <= 0 ) return;

		var pitch = Game.Random.Float( 14, 38 ) * (lookUp ? -1 : 1);
		var direction = WorldRotation * new Angles( pitch, Game.Random.Float( -42, 42 ), 0 ).Forward;
		Animation.SetLookTarget( EyePosition + direction * 256 );
		lookUp = !lookUp;
		nextLook = Game.Random.Float( 1.6f, 3.2f );
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( !Renderer.IsValid() || Renderer.Animation.Graph is null || !Animation.IsValid() )
			return;

		var parameters = Renderer.Animation.Parameters;
		ChooseLookTarget();
		var velocity = WorldRotation.Inverse * Animation.MoveVelocity;
		var speed = velocity.WithZ( 0 ).Length;
		parameters.TrySet( "move_type", Animation.IsGrounded ? "move_type_ground" : "move_type_air" );
		parameters.TrySet( "move_crouch_amount", IsCrouching ? 1f : Animation.Crouch );
		parameters.TrySet( "move_is_walking", IsCrouching );
		var airAction = Animation.IsGrounded ? (wasGrounded ? "" : "air_action_land")
			: velocity.z > 0 ? "air_action_jump" : "air_action_start_fall";
		parameters.TrySet( "air_action", airAction );
		wasGrounded = Animation.IsGrounded;
		if ( speed > 1f )
			moveDirection = System.MathF.Abs( velocity.x ) >= System.MathF.Abs( velocity.y )
				? (velocity.x >= 0 ? "N" : "S") : (velocity.y >= 0 ? "W" : "E");
		parameters.TrySet( "move_direction_id", moveDirection );
		parameters.TrySet( "ground_action_direction_id", moveDirection );
		parameters.TrySet( "ground_action", speed <= 1f ? "ground_action_idle" : previousSpeed <= 1f ? "ground_action_start" : "ground_action_move" );
		parameters.TrySet( "move_speed_horizontal", speed );
		parameters.TrySet( "move_speed_horizontal_previous", previousSpeed );
		parameters.TrySet( "move_speed_x", velocity.x );
		parameters.TrySet( "move_speed_y", velocity.y );
		previousSpeed = speed;

		var look = Animation.IsLooking ? WorldRotation.Inverse * (Animation.CalculateLookPosition() - EyePosition) : Vector3.Forward;
		aimAngles = aimAngles.LerpTo( look.EulerAngles, 1f - System.MathF.Exp( -6f * Time.Delta ) );
		parameters.TrySet( "aim_angle_pitch", aimAngles.pitch );
		parameters.TrySet( "aim_angle_yaw", aimAngles.yaw );
	}
}
