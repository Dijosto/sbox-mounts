namespace Cyberpunk2077;

/// <summary>
/// What a loaded sector draws. Everything has a band of camera distances it's drawn within: proxies, the game's low
/// detail stand-ins, the game's own (hiding up close where the detail takes over, and far away where a coarser proxy
/// does), everything else out to where the game hands it over to a proxy, or a distance that grows with its size.
/// </summary>
/// <remarks>
/// The game sets its distances for a camera at street level. Distances count height only where the object is above
/// the camera, so flying over the city, the ground below is drawn as from beside it rather than dropping out between
/// the levels.
/// </remarks>
public sealed partial class NightCityStreamer
{
	/// <summary>
	/// Objects are drawn at least this far (inches, about 50 m), however small.
	/// </summary>
	const float MinDrawDistance = 2000;

	/// <summary>
	/// Objects smaller than this radius (inches, about 1.5 m) don't cast shadows: each caster is drawn again into every
	/// shadow cascade, and small props barely show in them.
	/// </summary>
	const float MinShadowRadius = 60;

	/// <summary>
	/// Side of the square areas a sector's copies of a model are batched over, inches (about 128 m): batches are culled
	/// and drawn at one LOD as a whole, so they mustn't spread far.
	/// </summary>
	const float BatchTileSize = 128 * RedSpace.MetersToInches;

	/// <summary>
	/// Sectors on this grid size or larger (exterior levels 5 and 6) hold the coarsest proxies, which nothing takes over
	/// from further out: they ignore the game's far-hide distance. Terrain is covered at every level, so it keeps it.
	/// </summary>
	const float CoarsestSize = 2048;

	/// <summary>
	/// How far the camera moves, inches, before what's drawn is decided again, and the milliseconds a frame spends
	/// deciding it. A whole city takes several milliseconds; a pass carries on over the next frames, sector by sector.
	/// </summary>
	const float VisibilityStep = 50;
	const float VisibilityBudget = 1;

	/// <summary>
	/// A scene object of its own, drawn between <see cref="Near"/> and <see cref="Far"/> inches from the camera.
	/// Whether it's drawn is kept here too: asking the scene object goes through the engine, which for tens of
	/// thousands of objects a pass costs milliseconds.
	/// </summary>
	sealed class StreamedObject( SceneObject scene, Vector3 center, float near, float far )
	{
		public readonly SceneObject Object = scene;
		public readonly Vector3 Center = center;
		public readonly float Near = near;
		public readonly float Far = far;
		public bool Visible;
	}

	/// <summary>
	/// Built sectors, which passes go round from <see cref="_visibilityCursor"/>, and how many the current pass has left.
	/// </summary>
	readonly List<StreamedSector> _drawing = [];
	int _visibilityCursor;
	int _visibilityLeft;
	Vector3 _decidedAt;

	/// <summary>
	/// The game's far-hide distance for a placement, meters: 0 for none, infinite for the coarsest proxies.
	/// </summary>
	static float FarHide( WorldSector sector, in MeshPlacement placement ) =>
		placement.HideBeyond > 0 && sector.Size >= CoarsestSize && !placement.IsTerrain ? float.PositiveInfinity : placement.HideBeyond;

	/// <summary>
	/// Place a built model, drawn between <paramref name="hideWithin"/> and <paramref name="hideBeyond"/> meters from
	/// the camera when the game gives those, otherwise out to its <paramref name="streamingDistance"/> or its size's
	/// draw distance, whichever is nearer. Opaque copies of a model join their area's batch unless they're proxies,
	/// which are drawn by distances of their own.
	/// </summary>
	void Place( StreamedSector sector, ModelAsset asset, Transform transform, float hideWithin = 0, float hideBeyond = 0, float streamingDistance = 0, bool batched = true )
	{
		var bounds = asset.Model.Bounds.Transform( transform );
		var radius = bounds.Size.Length * 0.5f;
		var castShadows = radius >= MinShadowRadius;

		var near = hideWithin * RedSpace.MetersToInches;
		var far = MathF.Max( radius * DrawDistanceScale, MinDrawDistance );
		if ( hideBeyond > 0 ) far = hideBeyond * RedSpace.MetersToInches;
		else if ( streamingDistance > 0 ) far = MathF.Min( far, streamingDistance * RedSpace.MetersToInches );

		if ( batched && near <= 0 && asset.Draw.Opaque )
		{
			var key = (asset, castShadows, (int)MathF.Floor( bounds.Center.x / BatchTileSize ), (int)MathF.Floor( bounds.Center.y / BatchTileSize ));
			if ( !sector.BatchKeys.TryGetValue( key, out var batch ) )
			{
				batch = new InstanceBatch( Scene.SceneWorld, asset.Model, asset.Draw.LodDistances, castShadows );
				batch.Tags.Add( WorldTag );
				sector.BatchKeys[key] = batch;
				sector.Batches.Add( batch );
			}

			batch.Add( transform, bounds, far );
			return;
		}

		var scene = new SceneObject( Scene.SceneWorld, asset.Model, transform ) { RenderingEnabled = false };
		scene.Flags.CastShadows = castShadows;
		scene.Tags.Add( WorldTag );
		sector.Objects.Add( new StreamedObject( scene, bounds.Center, near, far ) );
	}

	/// <summary>
	/// Once the camera has moved far enough, go round the built sectors deciding what they draw, as many a frame as
	/// the budget allows.
	/// </summary>
	void UpdateVisibility()
	{
		if ( _camera.DistanceSquared( _decidedAt ) >= VisibilityStep * VisibilityStep )
		{
			_decidedAt = _camera;
			_visibilityLeft = _drawing.Count;
		}

		var start = _frame.Elapsed.TotalMilliseconds;
		for ( ; _visibilityLeft > 0 && _drawing.Count > 0 && _frame.Elapsed.TotalMilliseconds - start < VisibilityBudget; _visibilityLeft-- )
		{
			_visibilityCursor = (_visibilityCursor + 1) % _drawing.Count;
			Decide( _drawing[_visibilityCursor] );
		}
	}

	/// <summary>
	/// Show and hide what a sector draws, and pick its batches' LODs.
	/// </summary>
	void Decide( StreamedSector sector )
	{
		foreach ( var drawn in sector.Objects )
		{
			var distance = Reach( drawn.Center, _camera );
			var visible = distance >= drawn.Near && distance <= drawn.Far;
			if ( drawn.Visible == visible ) continue;

			drawn.Visible = visible;
			drawn.Object.RenderingEnabled = visible;
		}

		foreach ( var batch in sector.Batches )
			batch.Update( _camera );
	}

	/// <summary>
	/// The distance a draw band is measured by: to the camera, counting height only where the point is above it.
	/// </summary>
	internal static float Reach( Vector3 point, Vector3 camera )
	{
		var x = point.x - camera.x;
		var y = point.y - camera.y;
		var rise = MathF.Max( point.z - camera.z, 0 );
		return MathF.Sqrt( x * x + y * y + rise * rise );
	}
}
