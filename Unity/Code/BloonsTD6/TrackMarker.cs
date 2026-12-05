using Sandbox;
using System.Collections.Generic;
using System.Linq;

namespace Unity.BloonsTD6;

/// <summary>
/// A marker placed to lay a track: bloons go from a start, through the track points in the order they were
/// placed, to the finish nearest the last of them.
/// </summary>
[Title( "Bloon Track Marker" ), Category( "Bloons TD 6" ), Icon( "place" )]
public sealed class TrackMarker : Component
{
	public enum Kinds
	{
		Start,
		Point,
		Finish
	}

	[Property] public Kinds Kind { get; set; }

	/// <summary>
	/// The marker's place among those placed, counted up by the host.
	/// </summary>
	[Sync( SyncFlags.FromHost )] public int Order { get; set; }

	// The line drawn along a laid track floats this far above its markers.
	const float LineHeight = 1, LineWidth = 2;

	BloonTrack track;
	LineRenderer line;

	protected override void OnStart()
	{
		if ( Networking.IsHost && Order == 0 )
			Order = Scene.GetAll<TrackMarker>().Select( m => m.Order ).DefaultIfEmpty().Max() + 1;
		if ( Kind != Kinds.Start ) return;

		track = GetOrAddComponent<BloonTrack>();
		track.Starts = true;
		line = GetOrAddComponent<LineRenderer>();
		line.UseVectorPoints = true;
		line.Face = SceneLineObject.FaceMode.Cylinder;
		line.Color = Color.White;
		line.Width = LineWidth;
		line.CastShadows = false;
		line.Flags |= ComponentFlags.NotSaved | ComponentFlags.NotNetworked;
		track.Flags |= ComponentFlags.NotSaved | ComponentFlags.NotNetworked;
	}

	protected override void OnUpdate()
	{
		if ( Kind == Kinds.Start ) Lay();
	}

	/// <summary>
	/// Lays the start's track through the markers as they stand now.
	/// </summary>
	void Lay()
	{
		var route = new List<TrackMarker> { this };
		foreach ( var marker in Scene.GetAll<TrackMarker>().OrderBy( m => m.Order ) )
		{
			if ( marker.Kind == Kinds.Point ) route.Add( marker );
		}
		TrackMarker finish = null;
		var last = route[^1].WorldPosition;
		foreach ( var marker in Scene.GetAll<TrackMarker>() )
		{
			if ( marker.Kind != Kinds.Finish ) continue;
			if ( finish is null || marker.WorldPosition.DistanceSquared( last ) < finish.WorldPosition.DistanceSquared( last ) ) finish = marker;
		}
		if ( finish is not null ) route.Add( finish );

		var points = route.Select( m => m.WorldPosition ).ToList();
		if ( !track.Points.SequenceEqual( points ) )
		{
			track.Points = points;
			track.Remeasure();
		}
		line.VectorPoints = points.Count > 1 ? points.Select( p => p + Vector3.Up * LineHeight ).ToList() : [];
		line.Enabled = points.Count > 1;
		if ( !Networking.IsHost ) return;

		// Each marker's arrow points on to the next, and the last the way the track came.
		for ( int i = 0; i < route.Count && route.Count > 1; i++ )
		{
			var onward = (i + 1 < route.Count ? points[i + 1] - points[i] : points[i] - points[i - 1]).WithZ( 0 );
			if ( !onward.IsNearZeroLength ) route[i].WorldRotation = Rotation.LookAt( onward );
		}
	}
}
