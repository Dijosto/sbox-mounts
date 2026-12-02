namespace Cyberpunk2077;

/// <summary>
/// The placements of a streamed sector and the camera distances each is drawn within, kept in one flat array that the
/// visibility pass streams through. It decides what's drawn and at which LOD; the streamer applies the changes.
/// </summary>
/// <remarks>
/// <para>
/// A band is measured from the camera to the placement, counting height only when the placement is above the camera
/// (see <see cref="Reach"/>). The game sets its distances for a camera at street level, where the levels of a spot
/// hand over to each other without gaps: detail to its proxy, a proxy to a coarser one. Counting the height of a
/// camera flying over the city, they come apart: the ground below is past where its detail is drawn and still inside
/// where the stand-ins hide, and it opens up. From above, then, a spot is drawn as it would be from beside it.
/// </para>
/// <para>
/// A placement only changes when the camera crosses one of its band edges or LOD switches, so each remembers how much
/// further the camera can travel before that could happen. Chunks of placements and the set as a whole remember the
/// soonest of those, so a pass skips whatever can't have changed, which in practice is nearly everything. Two things change placements without the camera moving:
/// the coarser sector standing in for the set being built, and the sectors replacing a proxy being built. The
/// streamer forces a pass for those.
/// </para>
/// </remarks>
internal sealed class PlacementSet
{
	/// <summary>
	/// The state of a placement that isn't drawn. Drawn placements' state is their LOD.
	/// </summary>
	public const sbyte Hidden = -1;

	/// <summary>
	/// A placement whose state changed: <see cref="Group"/> is its batch, or -1 for a scene object of its own, and
	/// <see cref="Target"/> its index there.
	/// </summary>
	public readonly record struct Change( int Group, int Target, sbyte State );

	/// <summary>
	/// What a pass needs besides the placements: the camera in engine space, how far it has travelled in total, and
	/// for the set, whether its stand-in is still loading. <see cref="GroupLods"/> holds each batch's LOD switch
	/// distances in inches (<see cref="MeshConverter.LodDistances"/>). Proxies hide within their near edge times
	/// <see cref="NearScale"/>, which matches it to how far out the detail replacing them streams in.
	/// </summary>
	public readonly record struct Pass( Vector3 Camera, float Travel, bool Force, bool StandInPending, List<float[]> GroupLods,
		Func<WorldSector[], Vector3, Replacement> Replacements, float NearScale = 1 );

	/// <summary>
	/// Where the detail a proxy stands in for is, at the proxy's position: nowhere from this camera, wanted but still
	/// streaming, or built.
	/// </summary>
	public enum Replacement : byte
	{
		None,
		Pending,
		Built,
	}

	[Flags]
	enum Kind : byte
	{
		None = 0,

		/// <summary>
		/// Beyond its band a coarser stand-in takes over, so it stays drawn while the stand-in is loading.
		/// </summary>
		HandsOver = 1,

		/// <summary>
		/// A proxy that hides up close only once the sectors replacing it are built.
		/// </summary>
		Gated = 2,

		/// <summary>
		/// A gated proxy whose state depends on what's streaming as of the last pass.
		/// </summary>
		Waiting = 4,

		/// <summary>
		/// A gated proxy that also gives way inside its band wherever the detail it stands in for is built.
		/// </summary>
		Yields = 8,
	}

	struct Entry
	{
		public Vector3 Center;
		public float Min;
		public float Max;
		public float RecheckAt;
		public int Group;
		public int Target;
		public sbyte State;
		public Kind Kind;
	}

	/// <summary>
	/// Placements per chunk, as a power of two: a chunk is scanned only when one of its placements is due.
	/// </summary>
	const int ChunkShift = 5;
	const int ChunkSize = 1 << ChunkShift;

	/// <summary>
	/// The least camera travel, inches (about half a meter), between looks at a placement. Placements lingering next
	/// to a band edge or LOD switch would otherwise be looked at every frame; this lets a change land up to that late.
	/// </summary>
	const float MinRecheck = 20;

	Entry[] _entries = new Entry[ChunkSize];
	float[] _chunkRecheck = new float[1];
	Dictionary<int, WorldSector[]> _replacements;
	float _nextRecheck = float.NegativeInfinity;
	int _waiting;

	public int Count { get; private set; }

	/// <summary>
	/// Placements drawn as of the last pass.
	/// </summary>
	public int Drawn { get; private set; }

	/// <summary>
	/// Whether any proxy's state depends on which sectors are streaming or built, so a change to those should force a
	/// pass.
	/// </summary>
	public bool DependsOnStreaming => _waiting > 0;

	/// <summary>
	/// Add a placement, hidden until the next pass. Its band runs from <paramref name="min"/> to
	/// <paramref name="max"/> inches from <paramref name="center"/>; <paramref name="replacements"/> gate a proxy
	/// (see <see cref="Pass.Replacements"/>), and one that <paramref name="yieldsToDetail"/> hides in its band once
	/// they're built.
	/// </summary>
	public void Add( Vector3 center, float min, float max, bool handsOver, WorldSector[] replacements, bool yieldsToDetail, int group, int target )
	{
		if ( Count == _entries.Length )
		{
			Array.Resize( ref _entries, Count * 2 );
			Array.Resize( ref _chunkRecheck, _entries.Length >> ChunkShift );
		}

		var kind = handsOver ? Kind.HandsOver : Kind.None;
		if ( replacements is not null && min > 0 )
		{
			kind |= yieldsToDetail ? Kind.Gated | Kind.Yields : Kind.Gated;
			(_replacements ??= [])[Count] = replacements;
		}

		_entries[Count++] = new Entry
		{
			Center = center,
			Min = min,
			Max = max,
			RecheckAt = float.NegativeInfinity,
			Group = group,
			Target = target,
			State = Hidden,
			Kind = kind,
		};

		_chunkRecheck[(Count - 1) >> ChunkShift] = float.NegativeInfinity;
		_nextRecheck = float.NegativeInfinity;
	}

	/// <summary>
	/// Whether a pass has anything to do: a placement may have changed, or it's forced.
	/// </summary>
	public bool IsDue( in Pass pass ) => pass.Force || pass.Travel >= _nextRecheck;

	/// <summary>
	/// Bring every placement that may have changed up to date, adding those that did to <paramref name="changes"/>.
	/// A forced pass revisits all of them.
	/// </summary>
	public void Update( in Pass pass, List<Change> changes )
	{
		if ( !IsDue( pass ) ) return;

		var travel = pass.Travel;
		var force = pass.Force;
		var next = float.PositiveInfinity;
		var entries = _entries;
		var chunks = (Count + ChunkSize - 1) >> ChunkShift;

		for ( var chunk = 0; chunk < chunks; chunk++ )
		{
			if ( !force && travel < _chunkRecheck[chunk] )
			{
				if ( _chunkRecheck[chunk] < next ) next = _chunkRecheck[chunk];
				continue;
			}

			var chunkNext = float.PositiveInfinity;
			var end = Math.Min( (chunk + 1) << ChunkShift, Count );
			for ( var i = chunk << ChunkShift; i < end; i++ )
				Revisit( ref entries[i], i, pass, force, ref chunkNext, changes );

			_chunkRecheck[chunk] = chunkNext;
			if ( chunkNext < next ) next = chunkNext;
		}

		_nextRecheck = next;
	}

	/// <summary>
	/// The distance a placement's band is measured by: to the camera, but only as high as the camera is. It can't
	/// change by more than the camera has travelled, which is what lets placements wait out their margins.
	/// </summary>
	static float Reach( Vector3 center, Vector3 camera )
	{
		var x = center.x - camera.x;
		var y = center.y - camera.y;
		var rise = MathF.Max( center.z - camera.z, 0 );
		return MathF.Sqrt( x * x + y * y + rise * rise );
	}

	/// <summary>
	/// Decide one placement if it may have changed, and fold when it next needs a look into <paramref name="next"/>.
	/// </summary>
	void Revisit( ref Entry entry, int index, in Pass pass, bool force, ref float next, List<Change> changes )
	{
		if ( !force && pass.Travel < entry.RecheckAt )
		{
			if ( entry.RecheckAt < next ) next = entry.RecheckAt;
			return;
		}

		var distance = Reach( entry.Center, pass.Camera );
		var min = entry.Min * pass.NearScale;
		sbyte state;
		float margin;
		var gated = (entry.Kind & Kind.Gated) != 0;
		var waiting = gated && (distance < min || ((entry.Kind & Kind.Yields) != 0 && distance <= entry.Max));
		var replacement = waiting ? pass.Replacements( _replacements[index], RedSpace.ToGame( entry.Center ) ) : Replacement.None;

		if ( distance < min )
		{
			// Up close it only stays while the detail is still on its way
			margin = min - distance;
			state = replacement == Replacement.Pending ? (sbyte)0 : Hidden;
		}
		else if ( distance <= entry.Max )
		{
			// Like the game, a building's proxy gives way wherever the detail it stands in for has streamed in, not just
			// inside its near edge, which is only a fallback: otherwise it covers the buildings it replaces
			margin = MathF.Min( distance - min, entry.Max - distance );
			state = replacement == Replacement.Built ? Hidden : (sbyte)0;
		}
		else
		{
			margin = distance - entry.Max;
			state = (entry.Kind & Kind.HandsOver) != 0 && pass.StandInPending ? (sbyte)0 : Hidden;
		}

		if ( state == 0 && entry.Group >= 0 && pass.GroupLods[entry.Group] is { Length: > 1 } lods )
		{
			// Detail follows how far away the placement really is: there's always a coarser LOD to draw
			var away = entry.Center.Distance( pass.Camera );
			var lod = 0;
			while ( lod + 1 < lods.Length && lods[lod + 1] <= away ) lod++;

			margin = MathF.Min( margin, away - lods[lod] );
			if ( lod + 1 < lods.Length ) margin = MathF.Min( margin, lods[lod + 1] - away );
			state = (sbyte)lod;
		}

		entry.RecheckAt = pass.Travel + MathF.Max( margin, MinRecheck );
		if ( entry.RecheckAt < next ) next = entry.RecheckAt;

		if ( waiting != ((entry.Kind & Kind.Waiting) != 0) )
		{
			entry.Kind ^= Kind.Waiting;
			_waiting += waiting ? 1 : -1;
		}

		if ( state == entry.State ) return;

		if ( entry.State == Hidden ) Drawn++;
		else if ( state == Hidden ) Drawn--;

		entry.State = state;
		changes.Add( new Change( entry.Group, entry.Target, state ) );
	}
}
