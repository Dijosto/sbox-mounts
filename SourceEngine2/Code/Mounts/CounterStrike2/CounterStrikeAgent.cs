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
	readonly AgentGroundTopology groundTopology = new();
	float leftFootLift, rightFootLift;
	bool hasFootTargets;

	void UpdateFootPlacement( GraphParameters parameters )
	{
		if ( !Renderer.SceneModel.IsValid() || Renderer.GameObject == GameObject ) return;

		var origin = WorldPosition;
		float drop = Animation.IsGrounded ? groundTopology.Sample( this, origin ) : 0;
		Renderer.LocalPosition = Vector3.Down * drop;
		UpdateFoot( "ankle_L", ref leftFootLift, origin.z, drop );
		UpdateFoot( "ankle_R", ref rightFootLift, origin.z, drop );

		if ( leftFootLift > 0.1f || rightFootLift > 0.1f )
		{
			parameters.TrySetTargetBone( "ik_left_foot", "ankle_L", Vector3.Up * leftFootLift );
			parameters.TrySetTargetBone( "ik_right_foot", "ankle_R", Vector3.Up * rightFootLift );
			hasFootTargets = true;
		}
		else if ( hasFootTargets )
		{
			parameters.TryUnsetTarget( "ik_left_foot" );
			parameters.TryUnsetTarget( "ik_right_foot" );
			hasFootTargets = false;
		}
	}

	void UpdateFoot( string bone, ref float lift, float originZ, float drop )
	{
		float target = 0;
		if ( drop > 0 )
		{
			var ankle = Renderer.SceneModel.GetBoneWorldTransform( bone ).Position;
			var start = new Vector3( System.MathF.Floor( ankle.x ), System.MathF.Floor( ankle.y ), originZ + 1f / 32 );
			var hit = Scene.Trace.Ray( start, start + Vector3.Down * 24 )
				.IgnoreGameObjectHierarchy( GameObject ).WithoutTags( FootTraceExcludedTags ).Run();
			if ( hit.Hit ) target = System.Math.Clamp( hit.EndPosition.z - (originZ - drop), 0, 10 );
		}
		float rate = drop <= 0 ? 600 : target >= lift ? 200 : 75;
		float remaining = System.MathF.Max( 0, System.MathF.Sqrt( System.MathF.Abs( target - lift ) / rate ) - Time.Delta );
		lift = target - System.MathF.CopySign( rate * remaining * remaining, target - lift );
	}

	static readonly string[] FootTraceExcludedTags = ["playerclip", "npcclip", "csgo_grenadeclip", "sky", "trigger"];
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
		UpdateFootPlacement( parameters );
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
