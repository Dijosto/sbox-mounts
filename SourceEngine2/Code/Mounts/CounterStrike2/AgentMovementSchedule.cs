using Sandbox;
using Sandbox.Npcs.Schedules;
using Sandbox.Npcs.Tasks;
using System.Linq;

namespace CounterStrike2;

sealed class AgentMovementSchedule : BaseSchedule
{
	enum Move { Run, Strafe, Jump, Crouch }

	readonly Move[] moves = [Move.Run, Move.Strafe, Move.Jump, Move.Crouch];
	int remaining;
	Vector3? patrolCenter;

	protected override void OnStart()
	{
		var agent = (CounterStrikeAgent)Npc;
		if ( !agent.Movement.IsValid() ) return;

		if ( remaining == 0 ) remaining = moves.Length;
		var index = Game.Random.Int( 0, remaining - 1 );
		var move = moves[index];
		remaining--;
		(moves[index], moves[remaining]) = (moves[remaining], moves[index]);

		patrolCenter ??= agent.WorldPosition;
		var direction = Rotation.FromYaw( Game.Random.Float( -180, 180 ) ).Forward;
		GameObject face = null;
		if ( move == Move.Strafe )
		{
			var observer = agent.Scene.GetAllComponents<PlayerController>().MinBy( p => p.WorldPosition.DistanceSquared( agent.WorldPosition ) );
			if ( observer.IsValid() )
			{
				face = observer.GameObject;
				var toward = (face.WorldPosition - agent.WorldPosition).WithZ( 0 ).Normal;
				direction = Vector3.Cross( toward, Vector3.Up ) * (Game.Random.Int( 0, 1 ) == 0 ? 1 : -1);
			}
		}

		var from = move == Move.Strafe ? agent.WorldPosition : patrolCenter.Value;
		var target = agent.Movement.ProjectPoint( from + direction * Game.Random.Float( 96, 190 ) );
		if ( target.HasValue )
		{
			agent.IsCrouching = move == Move.Crouch;
			if ( move == Move.Jump && agent.Animation.IsGrounded )
				agent.Launch( direction * 90f + Vector3.Up * 225f );
			AddTask( new MoveToTask( target.Value, 12f ) { Speed = agent.IsCrouching ? 64f : agent.Movement.RunSpeed, FaceTarget = face } );
		}
		AddTask( new WaitTask( Game.Random.Float( 0.35f, 0.8f ) ) );
	}

	protected override void OnEnd()
	{
		((CounterStrikeAgent)Npc).IsCrouching = false;
	}
}
