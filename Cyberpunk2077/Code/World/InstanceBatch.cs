namespace Cyberpunk2077;

/// <summary>
/// The streamed copies of one opaque model in one area, drawn with GPU instancing: a draw per material and LOD in use
/// rather than one per copy. The renderer culls the batch as a whole by its bounds, so batches cover small areas.
/// </summary>
/// <remarks>
/// The streamer's visibility pass decides which copies are drawn: it <see cref="Gather"/>s them and then
/// <see cref="Commit"/>s. Each LOD's transforms are rebuilt only when its set of copies changes, and replaced as a
/// whole, so a render always reads one consistent set.
/// </remarks>
internal sealed class InstanceBatch : SceneCustomObject
{
	readonly Model _model;
	readonly float[] _lodSwitches;
	readonly List<Transform> _transforms = [];
	readonly List<int>[] _gathered;
	int[][] _committed;
	Transform[][] _drawn;
	BBox _bounds;
	bool _boundsChanged;

	public InstanceBatch( SceneWorld world, Model model, float[] lodSwitches, bool castShadows ) : base( world )
	{
		_model = model;
		_lodSwitches = lodSwitches;

		var lods = Math.Max( lodSwitches.Length, 1 );
		_gathered = new List<int>[lods];
		_committed = new int[lods][];
		_drawn = new Transform[lods][];
		for ( var lod = 0; lod < lods; lod++ )
		{
			_gathered[lod] = [];
			_committed[lod] = [];
			_drawn[lod] = [];
		}

		Flags.IsOpaque = true;
		Flags.IsTranslucent = false;
		Flags.CastShadows = castShadows;
		Flags.WantsPrePass = true;
		RenderingEnabled = false;
	}

	/// <summary>
	/// Add a copy, not drawn until a visibility pass gathers it. Returns its index for <see cref="Gather"/>.
	/// </summary>
	public int Add( Transform transform, BBox bounds )
	{
		_bounds = _transforms.Count == 0 ? bounds : _bounds.AddBBox( bounds );
		_boundsChanged = true;
		_transforms.Add( transform );
		return _transforms.Count - 1;
	}

	/// <summary>
	/// Draw a copy until the next <see cref="Commit"/>, at the LOD for its distance in inches.
	/// </summary>
	public void Gather( int index, float distance ) => _gathered[MeshConverter.LodFor( _lodSwitches, distance )].Add( index );

	/// <summary>
	/// Draw what was gathered since the last commit.
	/// </summary>
	public void Commit()
	{
		var drawn = false;
		for ( var lod = 0; lod < _gathered.Length; lod++ )
		{
			var gathered = _gathered[lod];
			drawn |= gathered.Count > 0;
			if ( !SameAs( gathered, _committed[lod] ) )
			{
				var transforms = new Transform[gathered.Count];
				for ( var i = 0; i < transforms.Length; i++ )
					transforms[i] = _transforms[gathered[i]];

				_committed[lod] = gathered.ToArray();
				_drawn[lod] = transforms;
			}

			gathered.Clear();
		}

		if ( _boundsChanged )
		{
			Bounds = _bounds;
			_boundsChanged = false;
		}

		if ( drawn != RenderingEnabled )
			RenderingEnabled = drawn;
	}

	static bool SameAs( List<int> gathered, int[] committed )
	{
		if ( gathered.Count != committed.Length ) return false;

		for ( var i = 0; i < committed.Length; i++ )
		{
			if ( gathered[i] != committed[i] ) return false;
		}

		return true;
	}

	public override void RenderSceneObject()
	{
		for ( var lod = 0; lod < _drawn.Length; lod++ )
		{
			var transforms = _drawn[lod];
			if ( transforms.Length > 0 )
				Graphics.DrawModelInstanced( _model, transforms, lod );
		}
	}
}
