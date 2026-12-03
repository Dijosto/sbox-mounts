namespace Cyberpunk2077;

/// <summary>
/// A sector's copies of one opaque model in one small area, drawn with GPU instancing: a draw per material rather than
/// one per copy. The batch is culled, hidden by distance and drawn at one LOD as a whole, by its nearest point to the
/// camera, so batches cover small areas.
/// </summary>
internal sealed class InstanceBatch : SceneCustomObject
{
	readonly Model _model;
	readonly float[] _lodDistances;
	readonly List<Transform> _adding = [];
	Transform[] _transforms = [];
	BBox _bounds;
	float _far;
	int _lod;

	/// <summary>
	/// Whether the batch is drawn, kept here: asking the engine costs far more than the rest of an update.
	/// </summary>
	bool _visible;

	public Model BatchedModel => _model;
	public bool IsDrawn => _visible;
	public int Lod => _lod;
	public int Count => _transforms.Length;

	/// <param name="lodDistances">The camera distances in inches each LOD starts at (<see cref="MeshConverter.LodDistances"/>).</param>
	public InstanceBatch( SceneWorld world, Model model, float[] lodDistances, bool castShadows ) : base( world )
	{
		_model = model;
		_lodDistances = lodDistances.Length > 0 ? lodDistances : [0];

		Flags.IsOpaque = true;
		Flags.IsTranslucent = false;
		Flags.CastShadows = castShadows;
		Flags.WantsPrePass = true;
		RenderingEnabled = false;
	}

	/// <summary>
	/// Add a copy, drawn out to <paramref name="far"/> inches. Drawn from <see cref="Finish"/>.
	/// </summary>
	public void Add( Transform transform, BBox bounds, float far )
	{
		_bounds = _adding.Count == 0 ? bounds : _bounds.AddBBox( bounds );
		_far = MathF.Max( _far, far );
		_adding.Add( transform );
	}

	/// <summary>
	/// Done adding: the copies are drawn from the next <see cref="Update"/>.
	/// </summary>
	public void Finish()
	{
		_transforms = [.. _adding];
		_adding.Clear();
		Bounds = _bounds;
	}

	/// <summary>
	/// Show or hide the batch and pick its LOD for a camera position.
	/// </summary>
	public void Update( Vector3 camera )
	{
		var closest = _bounds.ClosestPoint( camera );
		var visible = _transforms.Length > 0 && NightCityStreamer.Reach( closest, camera ) <= _far;
		if ( visible != _visible )
		{
			_visible = visible;
			RenderingEnabled = visible;
		}

		if ( !visible ) return;

		var distance = closest.Distance( camera );
		var lod = 0;
		while ( lod + 1 < _lodDistances.Length && _lodDistances[lod + 1] <= distance ) lod++;
		_lod = lod;
	}

	public override void RenderSceneObject()
	{
		Graphics.DrawModelInstanced( _model, _transforms, _lod, Attributes );
	}
}
