namespace Cyberpunk2077;

/// <summary>
/// A decoded clip: every frame's bone transforms local to each parent, in rig bone order and game space. Frames are
/// evenly spaced from the start to <see cref="Duration"/>. Additive clips hold each bone's change on top of another
/// pose, identity for bones they leave alone; others hold whole poses, the rig's reference for bones they leave alone.
/// </summary>
internal sealed class AnimClip
{
	/// <summary>
	/// No change: what an additive clip holds for bones it leaves alone.
	/// </summary>
	public static readonly Transform Identity = new( Vector3.Zero, Rotation.Identity );

	public AnimClip( string name, float duration, bool additive, Transform[][] frames )
	{
		if ( frames.Length == 0 ) throw new ArgumentException( "A clip needs at least one frame.", nameof( frames ) );

		Name = name;
		Duration = Math.Max( duration, 0 );
		IsAdditive = additive;
		Frames = frames;
	}

	public string Name { get; }

	public float Duration { get; }

	public bool IsAdditive { get; }

	public IReadOnlyList<Transform[]> Frames { get; }

	/// <summary>
	/// The pose at a time in seconds, between the nearest frames. Clamped to the clip.
	/// </summary>
	public Transform[] Sample( float time )
	{
		if ( Frames.Count == 1 || Duration <= 0 ) return Frames[0];

		var position = Math.Clamp( time / Duration, 0, 1 ) * (Frames.Count - 1);
		var index = Math.Min( (int)position, Frames.Count - 2 );
		var fraction = position - index;
		var (a, b) = (Frames[index], Frames[index + 1]);

		var pose = new Transform[a.Length];
		for ( var i = 0; i < pose.Length; i++ )
			pose[i] = new Transform( Vector3.Lerp( a[i].Position, b[i].Position, fraction ), Rotation.Slerp( a[i].Rotation, b[i].Rotation, fraction ) );

		return pose;
	}

	/// <summary>
	/// An additive pose applied to a pose: each bone's rotation turns in its own space and its translation adds.
	/// </summary>
	public static Transform[] Add( IReadOnlyList<Transform> pose, IReadOnlyList<Transform> delta )
	{
		var result = new Transform[pose.Count];
		for ( var i = 0; i < result.Length; i++ )
			result[i] = new Transform( pose[i].Position + delta[i].Position, pose[i].Rotation * delta[i].Rotation );

		return result;
	}

	/// <summary>
	/// A pose part of the way from one pose to another, or past either for a weight outside 0 to 1.
	/// </summary>
	public static Transform[] Blend( IReadOnlyList<Transform> from, IReadOnlyList<Transform> to, float weight )
	{
		var result = new Transform[from.Count];
		for ( var i = 0; i < result.Length; i++ )
			result[i] = new Transform( from[i].Position + (to[i].Position - from[i].Position) * weight, Rotation.Slerp( from[i].Rotation, to[i].Rotation, weight, false ) );

		return result;
	}
}
