namespace RealVirtuality;

/// <summary>
/// Schedules the union of occupied neighborhoods against the streamer's live collider keys.
/// </summary>
internal sealed class CollisionWindow( ICollection<Vector2Int> resident, Func<Vector2Int, bool> hasContent,
	Func<Vector2Int, CollisionWindow.Activation> tryActivate, Action<Vector2Int> retire )
{
	internal enum Activation { Pending, Ready, RetryLater }
	internal readonly record struct Interest( Vector2Int Cell, Vector2Int Ahead );
	readonly HashSet<Interest> previous = [];
	readonly HashSet<Vector2Int> occupied = [], required = [], wanted = [], protectedCells = [];
	readonly Queue<Vector2Int> neighbors = [], prefetch = [], outgoing = [];

	// Cells whose build failed. Kept out of the neighbors so the handoff and prefetch aren't held up by them.
	readonly Queue<Vector2Int> deferred = [];
	bool handingOff;

	// Failed cells retry during play without holding the initial load open.
	internal bool HasPendingNeighbors => neighbors.Count > 0;

	internal void Tick( HashSet<Interest> interests )
	{
		if ( !previous.SetEquals( interests ) )
		{
			occupied.Clear();
			required.Clear();
			wanted.Clear();
			neighbors.Clear();
			prefetch.Clear();
			deferred.Clear();
			foreach ( var interest in interests )
				occupied.Add( interest.Cell );

			var priorities = new Dictionary<Vector2Int, int>();
			foreach ( var interest in interests )
			{
				for ( int y = -1; y <= 1; y++ )
					for ( int x = -1; x <= 1; x++ )
					{
						var offset = new Vector2Int( x, y );
						var key = interest.Cell + offset;
						required.Add( key );
						var delta = key - interest.Ahead;
						int priority = delta.x * delta.x + delta.y * delta.y;
						if ( !priorities.TryGetValue( key, out int old ) || priority < old )
							priorities[key] = priority;
						wanted.Add( interest.Ahead + offset );
					}
			}
			wanted.UnionWith( required );
			foreach ( var key in required.Where( Missing ).OrderBy( k => occupied.Contains( k ) ? -1 : priorities[k] ) )
				neighbors.Enqueue( key );
			foreach ( var key in wanted )
				if ( !required.Contains( key ) && Missing( key ) )
					prefetch.Enqueue( key );
			handingOff = true;
			QueueRetirements();
			previous.Clear();
			previous.UnionWith( interests );
		}

		var queue = neighbors.Count > 0 ? neighbors : prefetch.Count > 0 ? prefetch : deferred;
		if ( queue.TryPeek( out var next ) )
		{
			var state = tryActivate( next );
			if ( state != Activation.Pending )
				queue.Dequeue();
			if ( state == Activation.RetryLater )
				deferred.Enqueue( next );
		}
		if ( handingOff && neighbors.Count == 0 )
		{
			// Remember only the last complete core. Repeated teleports can discard abandoned
			// partial rings without accumulating colliders across the entire route.
			protectedCells.Clear();
			protectedCells.UnionWith( required );
			handingOff = false;
			QueueRetirements();
		}
		if ( outgoing.TryDequeue( out var stale ) )
			retire( stale );
	}

	internal bool Wants( Vector2Int key ) => wanted.Contains( key );

	bool Missing( Vector2Int key ) => !resident.Contains( key ) && hasContent( key );

	void QueueRetirements()
	{
		outgoing.Clear();
		foreach ( var key in resident )
			if ( !wanted.Contains( key ) && !protectedCells.Contains( key ) )
				outgoing.Enqueue( key );
	}
}
