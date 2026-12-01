namespace Cyberpunk2077;

/// <summary>
/// The streamed copies of one opaque model in one area, drawn with GPU instancing: a draw per material and LOD in use
/// rather than one per copy. The renderer culls the batch as a whole by its bounds, so batches cover small areas.
/// </summary>
/// <remarks>
/// The streamer sets each copy's state, hidden or the LOD it's drawn at (<see cref="Set"/>), and commits the batches
/// that changed. A commit rebuilds the per-LOD transform arrays and replaces them whole, so a render always reads one
/// consistent set.
/// </remarks>
internal sealed class InstanceBatch : SceneCustomObject
{
	readonly Model _model;
	readonly int _lods;
	readonly List<Transform> _transforms = [];
	readonly List<sbyte> _states = [];
	Transform[][] _drawn;
	BBox _bounds;
	bool _boundsChanged;
	bool _dirty;

	public InstanceBatch( SceneWorld world, Model model, int lods, bool castShadows ) : base( world )
	{
		_model = model;
		_lods = Math.Max( lods, 1 );
		_drawn = new Transform[_lods][];
		for ( var lod = 0; lod < _lods; lod++ )
			_drawn[lod] = [];

		Flags.IsOpaque = true;
		Flags.IsTranslucent = false;
		Flags.CastShadows = castShadows;
		Flags.WantsPrePass = true;
		RenderingEnabled = false;
	}

	/// <summary>
	/// Add a copy, hidden until it's <see cref="Set"/>. Returns its index.
	/// </summary>
	public int Add( Transform transform, BBox bounds )
	{
		_bounds = _transforms.Count == 0 ? bounds : _bounds.AddBBox( bounds );
		_boundsChanged = true;
		_transforms.Add( transform );
		_states.Add( PlacementSet.Hidden );
		return _transforms.Count - 1;
	}

	/// <summary>
	/// Hide a copy, or draw it at a LOD, from the next <see cref="Commit"/>. True when this is the batch's first change
	/// since its last commit, so the caller knows to commit it.
	/// </summary>
	public bool Set( int index, sbyte state )
	{
		state = Math.Min( state, (sbyte)(_lods - 1) );
		if ( _states[index] == state ) return false;

		_states[index] = state;
		if ( _dirty ) return false;

		_dirty = true;
		return true;
	}

	/// <summary>
	/// Draw the copies as they're set now.
	/// </summary>
	public void Commit()
	{
		if ( !_dirty ) return;
		_dirty = false;

		var counts = new int[_lods];
		foreach ( var state in _states )
			if ( state >= 0 ) counts[state]++;

		var drawn = new Transform[_lods][];
		var any = false;
		for ( var lod = 0; lod < _lods; lod++ )
		{
			drawn[lod] = counts[lod] == 0 ? [] : new Transform[counts[lod]];
			any |= counts[lod] > 0;
			counts[lod] = 0;
		}

		for ( var i = 0; i < _states.Count; i++ )
		{
			var state = _states[i];
			if ( state >= 0 ) drawn[state][counts[state]++] = _transforms[i];
		}

		_drawn = drawn;

		if ( _boundsChanged )
		{
			Bounds = _bounds;
			_boundsChanged = false;
		}

		if ( any != RenderingEnabled )
			RenderingEnabled = any;
	}

	public override void RenderSceneObject()
	{
		var drawn = _drawn;
		for ( var lod = 0; lod < drawn.Length; lod++ )
		{
			var transforms = drawn[lod];
			if ( transforms.Length > 0 )
				Graphics.DrawModelInstanced( _model, transforms, lod );
		}
	}
}
