using Sandbox;
using System;
using System.Collections.Generic;

namespace Unity.BloonsTD6;

/// <summary>
/// A stretch of track bloons float along, from its first point to its last. A map's tracks are read from its
/// scene; a track laid in a game is kept up by the <see cref="TrackMarker"/> it starts at.
/// </summary>
[Title( "Bloon Track" ), Category( "Bloons TD 6" ), Icon( "timeline" )]
public sealed class BloonTrack : Component
{
	/// <summary>
	/// The track's corners, in the world.
	/// </summary>
	[Property] public List<Vector3> Points { get; set; } = [];

	/// <summary>
	/// The tracks a bloon reaching the end goes on to, taken in turn. With none, the end is the exit.
	/// </summary>
	[Property] public List<BloonTrack> Next { get; set; } = [];

	/// <summary>
	/// Whether bloons enter the map on this track.
	/// </summary>
	[Property] public bool Starts { get; set; }

	float[] lengths;
	int turn;

	public float Length
	{
		get
		{
			Measure();
			return lengths.Length == 0 ? 0 : lengths[^1];
		}
	}

	/// <summary>
	/// Called after the points change.
	/// </summary>
	public void Remeasure() => lengths = null;

	void Measure()
	{
		if ( lengths is not null && lengths.Length == Points.Count ) return;
		lengths = new float[Points.Count];
		for ( int i = 1; i < Points.Count; i++ ) lengths[i] = lengths[i - 1] + Points[i].Distance( Points[i - 1] );
	}

	/// <summary>
	/// The point a distance along the track, and the way the track heads there.
	/// </summary>
	public Vector3 PointAt( float distance, out Vector3 heading )
	{
		heading = Vector3.Forward;
		if ( Points.Count == 0 ) return WorldPosition;
		Measure();
		int next = Array.BinarySearch( lengths, distance );
		if ( next < 0 ) next = ~next;
		next = Math.Clamp( next, 1, Math.Max( Points.Count - 1, 1 ) );
		if ( Points.Count == 1 ) return Points[0];
		var from = Points[next - 1];
		var to = Points[next];
		float span = lengths[next] - lengths[next - 1];
		if ( span > 0 ) heading = (to - from) / span;
		return from + heading * Math.Clamp( distance - lengths[next - 1], 0, span );
	}

	/// <summary>
	/// How far along the track its nearest point to a position lies.
	/// </summary>
	public float NearestDistance( Vector3 position, out float away )
	{
		Measure();
		float best = 0;
		away = float.MaxValue;
		for ( int i = 1; i < Points.Count; i++ )
		{
			var from = Points[i - 1];
			var along = Points[i] - from;
			float span = lengths[i] - lengths[i - 1];
			float at = span > 0 ? Math.Clamp( Vector3.Dot( position - from, along ) / span, 0, span ) : 0;
			float gap = position.Distance( span > 0 ? from + along / span * at : from );
			if ( gap >= away ) continue;
			away = gap;
			best = lengths[i - 1] + at;
		}
		return best;
	}

	/// <summary>
	/// The track a bloon leaving this one goes on to, or null at the exit.
	/// </summary>
	public BloonTrack TakeNext()
	{
		for ( int tries = 0; tries < Next.Count; tries++ )
		{
			var next = Next[turn++ % Next.Count];
			if ( next.IsValid() && next.Points.Count > 1 ) return next;
		}
		return null;
	}
}
