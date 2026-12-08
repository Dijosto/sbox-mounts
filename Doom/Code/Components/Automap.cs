using System;
using Doom.Wad;

namespace Doom;

public sealed partial class Automap : Component
{
	[Property] public string WadName { get; set; }
	[Property] public string MapName { get; set; }
	private MapData map;
	private float unitScale;
	private PlayerController player;
	private bool[] explored;
	private SectorHeights[] heights;
	private MovableSector[] movers;
	private Vector2 center, extent;
	private TimeUntil nextSurvey;
	private Vector2? lastPosition;
	private Vector2 lastDirection;
	private bool open;
	private HashSet<int> undiscovered;
	private int secretCount;
	[Sync( SyncFlags.FromHost )] public int SecretsFound { get; private set; }

	protected override void OnStart()
	{
		if ( GetComponentInParent<MapInstance>() is not { UseMapFromLaunch: true } ) return;
		if ( Sandbox.Mounting.Directory.Get( "doom" ) is not GameMount mount || mount.GetWads( WadName ) is not { } stack ) return;
		map = stack.Wads.Select( w => w.Maps.Get( MapName ) ).FirstOrDefault( m => m is not null );
		if ( map is null || map.Vertexes.Count == 0 ) return;
		unitScale = mount.UnitScale;
		secretCount = map.Sectors.Count( sector => sector.IsSecret );
		if ( Networking.IsHost && secretCount > 0 )
			undiscovered = Enumerable.Range( 0, map.Sectors.Count ).Where( i => map.Sectors[i].IsSecret ).ToHashSet();
		movers = GetComponentsInChildren<MovableSector>().Where( s => (uint)s.Index < map.Sectors.Count ).ToArray();
		if ( Application.IsHeadless ) return;
		explored = new bool[map.Linedefs.Count];
		heights = map.Sectors.Select( s => new SectorHeights( s.FloorHeight, s.CeilingHeight ) ).ToArray();
		var min = new Vector2( float.MaxValue );
		var max = new Vector2( float.MinValue );
		foreach ( var v in map.Vertexes )
		{
			min.x = Math.Min( min.x, v.X ); min.y = Math.Min( min.y, v.Y );
			max.x = Math.Max( max.x, v.X ); max.y = Math.Max( max.y, v.Y );
		}
		center = (min + max) / 2;
		extent = max - min;
	}

	protected override void OnFixedUpdate()
	{
		if ( undiscovered is not { Count: > 0 } ) return;
		foreach ( var controller in Scene.GetAllComponents<PlayerController>() )
		{
			if ( controller.GetComponent<IDamageable>() is not { Health: > 0 } ) continue;
			var point = WorldTransform.PointToLocal( controller.WorldPosition ) / unitScale;
			int sector = map.SectorAt( point.x, point.y );
			if ( !undiscovered.Contains( sector ) ) continue;
			float floor = map.Sectors[sector].FloorHeight;
			foreach ( var mover in movers )
				if ( mover.IsValid() && mover.Index == sector ) { floor = mover.FloorHeight; break; }
			if ( Math.Abs( point.z - floor ) > 0.5f ) continue;
			var foot = controller.WorldPosition;
			var ground = Scene.Trace.Ray( foot + WorldRotation.Up, foot - WorldRotation.Up * 2 )
				.IgnoreGameObjectHierarchy( controller.GameObject ).WithoutTags( "trigger" ).Run();
			if ( ground.GameObject.IsValid() && ground.GameObject.GetComponentInParent<Automap>() == this )
			{
				undiscovered.Remove( sector );
				SecretsFound++;
			}
		}
	}

	protected override void OnUpdate()
	{
		if ( explored is null || !Scene.Camera.IsValid() ) return;
		if ( !player.IsValid() ) player = Scene.GetAllComponents<PlayerController>().FirstOrDefault( p => !p.IsProxy && p.UseCameraControls );
		if ( !player.IsValid() ) return;

		var position = WorldTransform.PointToLocal( player.WorldPosition ) / unitScale;
		var look = WorldRotation.Inverse * player.EyeAngles.WithPitch( 0 ).ToRotation().Forward;
		var direction = new Vector2( look.x, look.y ).Normal;
		var point = new Vector2( position.x, position.y );
		if ( nextSurvey <= 0 )
		{
			if ( RefreshHeights() || lastPosition is not { } last || (point - last).LengthSquared > 64 || Vector2.Dot( direction, lastDirection ) < 0.998f )
			{
				Survey( point, direction, Scene.Camera.FieldOfView );
				lastPosition = point;
				lastDirection = direction;
			}
			nextSurvey = 0.15f;
		}
		if ( Input.Keyboard.Pressed( "m" ) ) open = !open;
		if ( !open ) return;
		using var painter = Scene.Camera.BeginOverlay();
		Draw( painter, point, direction, player.GetComponent<ComputerMap>()?.Level == this );
	}

	private void Draw( Painter painter, Vector2 playerPosition, Vector2 direction, bool reveal )
	{
		var bounds = painter.Bounds;
		float scale = 0.92f * Math.Min( bounds.Width / Math.Max( 1, extent.x ), bounds.Height / Math.Max( 1, extent.y ) );
		var focus = reveal ? center : playerPosition;
		if ( !reveal ) scale = Math.Max( scale, bounds.Height / 900f );
		Vector2 Project( float x, float y ) => bounds.Center + new Vector2( x - focus.x, focus.y - y ) * scale;
		painter.Fill = Color.Black;
		painter.Rect( bounds );

		for ( int i = 0; i < explored.Length; i++ )
		{
			var line = map.Linedefs[i];
			if ( line.Has( LinedefFlags.DontDraw ) || line.StartVertex >= map.Vertexes.Count || line.EndVertex >= map.Vertexes.Count ) continue;
			bool seen = explored[i] || line.Has( LinedefFlags.Mapped );
			if ( !seen && !reveal ) continue;
			var color = seen ? SeenColor( line ) : Color.Gray;
			if ( color.a == 0 ) continue;
			var a = map.Vertexes[line.StartVertex];
			var b = map.Vertexes[line.EndVertex];
			painter.Stroke = new Stroke( color, 1 );
			painter.Line( Project( a.X, a.Y ), Project( b.X, b.Y ) );
		}
		var origin = Project( playerPosition.x, playerPosition.y );
		var forward = new Vector2( direction.x, -direction.y ) * 7;
		var side = new Vector2( -forward.y, forward.x ) * 0.55f;
		painter.Stroke = new Stroke( Color.White, 2 );
		painter.Line( origin - forward + side, origin + forward );
		painter.Line( origin + forward, origin - forward - side );
		painter.Line( origin - forward, origin + forward );
		if ( secretCount > 0 ) painter.Text( $"Secrets {SecretsFound}/{secretCount}", new Rect( bounds.Left + 12, bounds.Top + 12, 180, 28 ) );
	}

	private bool RefreshHeights()
	{
		bool changed = false;
		foreach ( var sector in movers )
		{
			if ( !sector.IsValid() ) continue;
			var current = sector.Heights;
			if ( current == heights[sector.Index] ) continue;
			heights[sector.Index] = current;
			changed = true;
		}
		return changed;
	}

	private Color SeenColor( Linedef line )
	{
		if ( line.RightSidedef >= map.Sidedefs.Count || line.LeftSidedef >= map.Sidedefs.Count || line.Has( LinedefFlags.Secret ) ) return Color.Red;
		if ( line.Special == 39 ) return Color.Yellow;
		int a = map.Sidedefs[line.RightSidedef].Sector, b = map.Sidedefs[line.LeftSidedef].Sector;
		if ( a >= map.Sectors.Count || b >= map.Sectors.Count ) return Color.Red;
		if ( heights[a].Floor != heights[b].Floor ) return new Color( 0.6f, 0.35f, 0.15f );
		return heights[a].Ceiling == heights[b].Ceiling ? Color.Transparent : Color.Yellow;
	}
}

public sealed class ComputerMap : Component
{
	[Sync( SyncFlags.FromHost )] public Automap Level { get; set; }
}
