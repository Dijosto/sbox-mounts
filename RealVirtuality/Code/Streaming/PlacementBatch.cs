using System.Buffers;

namespace RealVirtuality;

/// <summary>
/// Draws the visible instances of one placement model from its resident cells.
/// </summary>
internal sealed class PlacementBatch : SceneCustomObject
{
	internal const int MinRangeCullInstances = 8;
	readonly Model model;
	internal Model InstanceModel => model;
	readonly VegetationLods vegetation;
	// Small lists are cheaper to submit directly. Hysteresis avoids reallocating
	// buffers when the camera crosses a cell boundary near the cutoff.
	const int EnterGpuCount = 4096;
	const int LeaveGpuCount = 3072;
	readonly object gpuLock = new();
	GpuPlacementBatch gpuBatch;
	int residentCount;
	readonly RvWorldStreaming stream;
	readonly float groundCoverDistance, windMargin;

	/// <summary>
	/// The length of a placed prop, which decides how far away it is still worth drawing.
	/// </summary>
	readonly float propSize;
	readonly float[] switches;
	readonly Dictionary<Vector2Int, Region> regions = [];
	sealed record Cell( Transform[] Instances, BBox[] InstanceBounds, BBox Bounds, BBox Origins );
	sealed record Region( Cell[] Cells, BBox Bounds );
	readonly record struct VisibleCell( int Index, int Planes );
	volatile Region[] resident = [];
	// Owned by one placement batch. The holder serializes preparation and submission.
	internal sealed class PreparedInstances
	{
		internal Transform[] Instances = [];
		internal readonly int[] Counts = new int[8];
		internal Transform[] Reserve( int total )
		{
			if ( Instances.Length < total )
				Instances = new Transform[Math.Max( total, Instances.Length + Instances.Length / 2 )];
			return Instances;
		}
	}

	sealed class CachedList
	{
		public Region[] Snapshot;
		public Frustum Frustum;
		public LodView View;
		public readonly PreparedInstances List = new();
	}
	readonly record struct LodView( Rect Viewport, Vector3 Eye, float Metric, bool Orthographic, Vector3 RangeEye, float Range, bool Shadow );
	sealed class ViewCache
	{
		public CachedList Recent, Previous;
	}
	readonly ViewCache perspectiveViews = new();
	readonly ViewCache shadowViews = new();

	/// <param name="placed">The streamer whose placements these are. Null for ground cover.</param>
	public PlacementBatch( SceneWorld world, Model model, RvWorldStreaming placed, bool isVegetation ) : base( world )
	{
		this.model = model;
		stream = placed;
		if ( isVegetation )
		{
			vegetation = new VegetationLods( model, detail: Math.Clamp( RvWorldStreaming.TreeDetail, 0.1f, 4 ) );
		}
		else
			propSize = model.Bounds.Size.Length;
		var info = model.MeshInfo;
		int count = Math.Min( 8, Math.Min( info.LodCount, info.LodSwitchDistances.Length ) );
		switches = info.LodSwitchDistances[..count];
		Flags.IsOpaque = true;
		// SceneCustomObject starts in the translucent pass. A second submission
		// there can repaint the cutout geometry over dust already on screen.
		Flags.IsTranslucent = false;
		Flags.WantsPrePass = true;
		Flags.CastShadows = true;
	}

	public PlacementBatch( SceneWorld world, Model model, VegetationLods groundCover, float distance, float windMargin )
		: this( world, model, null, false )
	{
		vegetation = groundCover;
		groundCoverDistance = distance;
		this.windMargin = windMargin;
		Flags.CastShadows = false;
	}

	bool dirty;

	public void SetCell( Vector2Int key, Transform[] instances, BBox[] instanceBounds, BBox bounds, BBox origins, bool deferPublish = false )
	{
		PublishCell( key, new Cell( instances, instanceBounds, bounds, origins ), deferPublish );
	}

	public bool RemoveCell( Vector2Int key, bool deferPublish = false ) => PublishCell( key, null, deferPublish );

	/// <summary>
	/// Publishes any deferred cell edits as a single immutable snapshot for the render thread.
	/// </summary>
	public void Publish()
	{
		if ( !dirty )
			return;

		dirty = false;
		var snapshot = regions.Values.ToArray();
		if ( snapshot.Length > 0 )
		{
			var combined = snapshot[0].Bounds;
			for ( int i = 1; i < snapshot.Length; i++ )
				combined = combined.AddBBox( snapshot[i].Bounds );
			Bounds = combined;
		}
		lock ( gpuLock )
		{
			if ( gpuBatch is null && residentCount >= EnterGpuCount )
			{
				if ( vegetation is not null ) gpuBatch = vegetation.CreateGpuBatch();
				else
				{
					var lods = Enumerable.Range( 0, Math.Max( switches.Length, 1 ) ).Where( i => i == 0 || switches[i] > 0 ).ToArray();
					gpuBatch = GpuPlacementBatch.Create( model, lods, lods.Select( i => i == 0 ? 0f : switches[i] ).ToArray(), 1, null );
				}
			}
			if ( gpuBatch is not null && residentCount < LeaveGpuCount )
			{
				gpuBatch.Dispose();
				gpuBatch = null;
			}
			if ( gpuBatch is not null )
			{
				var cells = snapshot.SelectMany( region => region.Cells ).Where( cell => cell is not null )
					.Select( cell => cell.Instances ).ToArray();
				gpuBatch.Upload( cells );
			}
		}
		resident = snapshot;
	}

	public void Release()
	{
		lock ( gpuLock )
		{
			gpuBatch?.Dispose();
			gpuBatch = null;
		}
		Delete();
	}

	// Render jobs retain their snapshot. Copy only the edited 4x4 region's cells.
	bool PublishCell( Vector2Int key, Cell replacement, bool deferPublish )
	{
		var regionKey = new Vector2Int( key.x >> 2, key.y >> 2 );
		var cells = new Cell[16];
		if ( regions.TryGetValue( regionKey, out var region ) )
			Array.Copy( region.Cells, cells, cells.Length );
		int slot = (key.y & 3) * 4 + (key.x & 3);
		residentCount += (replacement?.Instances.Length ?? 0) - (cells[slot]?.Instances.Length ?? 0);
		cells[slot] = replacement;
		BBox? bounds = null;
		foreach ( var cell in cells )
		{
			if ( cell is not null )
				bounds = bounds?.AddBBox( cell.Bounds ) ?? cell.Bounds;
		}
		if ( bounds.HasValue )
			regions[regionKey] = new Region( cells, bounds.Value );
		else
			regions.Remove( regionKey );

		dirty = true;
		if ( !deferPublish )
			Publish();

		return regions.Count > 0;
	}

	public override void RenderSceneObject()
	{
		var snapshot = resident;
		if ( snapshot.Length == 0 )
			return;
		var frustum = Graphics.Frustum;
		var eye = Graphics.CameraPosition;
		bool groundCover = vegetation is not null && stream is null;
		if ( groundCover && Bounds.ClosestPoint( eye ).Distance( eye ) > groundCoverDistance )
			return;
		var viewport = Graphics.Viewport;
		float pixelScale = 100f / Math.Max( 1, viewport.Width );
		bool orthographic = !groundCover && (frustum.LeftPlane.Normal + frustum.RightPlane.Normal).LengthSquared < 1e-8f;
		float metric = orthographic
			? 0.5f * (frustum.LeftPlane.GetDistance( eye ) + frustum.RightPlane.GetDistance( eye )) * pixelScale
			: MathF.Tan( Graphics.FieldOfView * MathF.PI / 360f ) * pixelScale;
		var layer = Graphics.LayerType;

		// A tree keeps the full draw distance. A prop's depends on its size class, and nothing far away needs a shadow.
		float range = stream is null ? groundCoverDistance : vegetation is null ? PropDrawRange( propSize ) : RvWorldStreaming.DrawRange;
		bool shadow = layer == SceneLayerType.Shadow;
		if ( stream is not null && shadow )
		{
			if ( vegetation is null && propSize < 48f )
				return;

			range = Math.Min( range, vegetation is null ? RvWorldStreaming.ShadowRange : RvWorldStreaming.TreeShadowRange );
		}

		var view = vegetation is null && switches.Length <= 1 && stream is null ? default
			: new LodView( viewport, eye, metric, orthographic, groundCover ? eye : stream?.ViewPosition ?? default, range, shadow );
		lock ( gpuLock )
		{
			if ( gpuBatch is not null && HasDenseView( snapshot, frustum, view ) )
			{
				gpuBatch.Draw( frustum, new( eye, orthographic ? -metric : metric ), new( view.RangeEye, groundCover ? range : -range ), shadow, windMargin );
				return;
			}
		}
		var cache = layer == SceneLayerType.Shadow ? shadowViews : perspectiveViews;
		if ( layer != SceneLayerType.Shadow && (orthographic || layer is not (SceneLayerType.DepthPrepass or SceneLayerType.Opaque)) )
		{
			RenderCells( snapshot, frustum, view, null );
			return;
		}

		// The two directional cascades have different planes from the player and
		// water views. Keep their prepared transforms independently.
		lock ( cache )
		{
			ref var recent = ref cache.Recent;
			if ( !Matches( recent, snapshot, frustum, view ) )
			{
				(cache.Previous, recent) = (recent, cache.Previous);
				if ( !Matches( recent, snapshot, frustum, view ) )
				{
					recent ??= new CachedList();
					recent.Snapshot = null;
					Array.Clear( recent.List.Counts );
					RenderCells( snapshot, frustum, view, recent.List );
					recent.Frustum = frustum;
					recent.View = view;
					recent.Snapshot = snapshot;
				}
			}
			if ( vegetation is not null )
				vegetation.Submit( recent.List, eye, orthographic ? -metric : metric, view.RangeEye, view.Range, horizontal: !groundCover );
			else
				SubmitOpaque( recent.List.Instances, recent.List.Counts );
		}
	}

	// A crowded island can still have a sparse camera view or shadow cascade.
	// Reject blocks first so a handful of visible cells can use the direct draw path.
	static bool HasDenseView( Region[] snapshot, in Frustum frustum, in LodView view )
	{
		ReadOnlySpan<Plane> planes = [frustum.LeftPlane, frustum.RightPlane, frustum.TopPlane,
			frustum.BottomPlane, frustum.NearPlane, frustum.FarPlane];
		int candidates = 0;
		foreach ( var region in snapshot )
		{
			int mask = IntersectingPlanes( planes, 63, region.Bounds );
			if ( mask < 0 ) continue;
			foreach ( var cell in region.Cells )
			{
				if ( cell is null || !MayBeVisible( planes, mask, cell.Bounds ) ) continue;
				var delta = (cell.Bounds.ClosestPoint( view.RangeEye ) - view.RangeEye).WithZ( 0 );
				if ( delta.LengthSquared >= view.Range * view.Range ) continue;
				candidates += cell.Instances.Length;
				if ( candidates >= EnterGpuCount ) return true;
			}
		}
		return false;
	}

	static bool Matches( CachedList list, Region[] snapshot, in Frustum frustum, in LodView view )
	{
		if ( list?.Snapshot != snapshot || list.View != view )
			return false;
		// Plane.Equals compares normals approximately; thin geometry at a frustum edge needs exact planes.
		static bool Same( Plane a, Plane b ) => a.Normal.Equals( b.Normal ) && a.Distance == b.Distance;
		return Same( list.Frustum.LeftPlane, frustum.LeftPlane ) && Same( list.Frustum.RightPlane, frustum.RightPlane )
			&& Same( list.Frustum.TopPlane, frustum.TopPlane ) && Same( list.Frustum.BottomPlane, frustum.BottomPlane )
			&& Same( list.Frustum.NearPlane, frustum.NearPlane ) && Same( list.Frustum.FarPlane, frustum.FarPlane );
	}

	void RenderCells( Region[] snapshot, in Frustum frustum, in LodView view, PreparedInstances prepare )
	{
		int capacity = snapshot.Length * 16;
		var rented = capacity > 256 ? ArrayPool<VisibleCell>.Shared.Rent( capacity ) : null;
		Span<VisibleCell> visible = rented is null ? stackalloc VisibleCell[capacity] : rented;
		try
		{
			DrawVisibleCells( snapshot, visible, frustum, view, prepare );
		}
		finally
		{
			if ( rented is not null )
				ArrayPool<VisibleCell>.Shared.Return( rented );
		}
	}

	// Descendant boxes only need the planes their parent intersects.
	// A negative result means the box is entirely outside one of those planes.
	static int IntersectingPlanes( ReadOnlySpan<Plane> planes, int mask, in BBox box )
	{
		int remaining = mask;
		for ( int bits = mask; bits != 0; bits &= bits - 1 )
		{
			int i = System.Numerics.BitOperations.TrailingZeroCount( (uint)bits );
			if ( !planes[i].IsInFront( box, partially: true ) )
				return -1;
			if ( planes[i].IsInFront( box ) )
				remaining &= ~(1 << i);
		}
		return remaining;
	}

	static bool MayBeVisible( ReadOnlySpan<Plane> planes, int mask, in BBox box )
	{
		for ( int bits = mask; bits != 0; bits &= bits - 1 )
		{
			int i = System.Numerics.BitOperations.TrailingZeroCount( (uint)bits );
			if ( !planes[i].IsInFront( box, partially: true ) )
				return false;
		}
		return true;
	}

	void DrawVisibleCells( Region[] snapshot, Span<VisibleCell> visible, in Frustum frustum, in LodView view, PreparedInstances prepare )
	{
		// Reject whole regions for this pass, but merge survivors across regions before drawing.
		ReadOnlySpan<Plane> planes = [frustum.LeftPlane, frustum.RightPlane, frustum.TopPlane,
			frustum.BottomPlane, frustum.NearPlane, frustum.FarPlane];
		const int allPlanes = (1 << 6) - 1;
		float rangeSquared = view.Range * view.Range;
		int count = 0, length = 0;
		for ( int i = 0; i < snapshot.Length; i++ )
		{
			var region = snapshot[i];
			int regionPlanes = IntersectingPlanes( planes, allPlanes, region.Bounds );
			if ( regionPlanes < 0 )
				continue;
			for ( int j = 0; j < region.Cells.Length; j++ )
			{
				var cell = region.Cells[j];
				if ( cell is null )
					continue;
				int cellPlanes = IntersectingPlanes( planes, regionPlanes, cell.Bounds );
				if ( cellPlanes < 0 )
					continue;
				if ( vegetation is not null && cell.Instances.Length >= MinRangeCullInstances )
				{
					// VegetationLods tests instance origins. Card bounds may miss their planting origin.
					var delta = cell.Origins.ClosestPoint( view.RangeEye ) - view.RangeEye;
					if ( stream is not null )
						delta.z = 0;
					if ( delta.LengthSquared >= rangeSquared )
						continue;
				}
				if ( vegetation is null && stream is not null )
				{
					// Props come and go a cell at a time.
					var away = (cell.Bounds.ClosestPoint( view.RangeEye ) - view.RangeEye).WithZ( 0 );
					if ( away.LengthSquared >= rangeSquared )
						continue;
				}
				visible[count++] = new( i * 16 + j, cellPlanes );
				length += cell.Instances.Length;
			}
		}
		if ( count == 0 )
			return;
		if ( count == 1 )
		{
			var entry = visible[0];
			var only = snapshot[entry.Index >> 4].Cells[entry.Index & 15];
			if ( length == 1 || only.InstanceBounds is null || entry.Planes == 0 )
			{
				Draw( only.Instances, view, prepare );
				return;
			}
		}
		bool directlyPrepared = prepare is not null && vegetation is null && switches.Length <= 1;
		var merged = directlyPrepared ? prepare.Reserve( length ) : ArrayPool<Transform>.Shared.Rent( length );
		try
		{
			int offset = 0;
			foreach ( var entry in visible[..count] )
			{
				var cell = snapshot[entry.Index >> 4].Cells[entry.Index & 15];
				if ( cell.Instances.Length == 1 || cell.InstanceBounds is null || entry.Planes == 0 )
				{
					cell.Instances.CopyTo( merged, offset );
					offset += cell.Instances.Length;
					continue;
				}
				for ( int i = 0; i < cell.Instances.Length; i++ )
					if ( MayBeVisible( planes, entry.Planes, cell.InstanceBounds[i] ) )
						merged[offset++] = cell.Instances[i];
			}
			if ( directlyPrepared )
				prepare.Counts[0] = offset;
			else if ( offset > 0 )
				Draw( merged.AsSpan( 0, offset ), view, prepare );
		}
		finally
		{
			if ( !directlyPrepared )
				ArrayPool<Transform>.Shared.Return( merged );
		}
	}

	void Draw( Span<Transform> instances, in LodView view, PreparedInstances prepare )
	{
		if ( vegetation is null && switches.Length <= 1 )
		{
			if ( prepare is null )
				Graphics.DrawModelInstanced( model, instances, 0 );
			else
			{
				instances.CopyTo( prepare.Reserve( instances.Length ) );
				prepare.Counts[0] = instances.Length;
			}
			return;
		}
		if ( vegetation is not null )
		{
			vegetation.Draw( instances, view.Eye, view.Metric, view.Orthographic, view.RangeEye, view.Range, stream is not null, prepare );
			return;
		}
		var rentedLevels = instances.Length > 256 ? ArrayPool<byte>.Shared.Rent( instances.Length ) : null;
		Span<byte> levels = rentedLevels is null ? stackalloc byte[instances.Length] : rentedLevels;
		Transform[] rentedTransforms = null;
		try
		{
			Span<int> counts = stackalloc int[8];
			counts.Clear();
			int coarsestLod = switches.Length - 1;
			while ( coarsestLod > 0 && switches[coarsestLod] <= 0 )
				coarsestLod--;
			float distantShadowRange = view.Shadow ? Math.Min( view.Range * 0.5f, 200f * RvUtility.Inches ) : 0f;
			float distantShadowSq = distantShadowRange * distantShadowRange;
			for ( int i = 0; i < instances.Length; i++ )
			{
				int lod;
				if ( view.Shadow && (instances[i].Position - view.RangeEye).WithZ( 0 ).LengthSquared >= distantShadowSq )
				{
					lod = coarsestLod;
				}
				else
				{
					float range = view.Orthographic ? view.Metric : instances[i].Position.Distance( view.Eye ) * view.Metric;
					lod = switches.Length - 1;
					while ( lod > 0 && (switches[lod] <= 0 || range <= switches[lod] * instances[i].UniformScale) )
						lod--;
				}
				levels[i] = (byte)lod;
				counts[lod]++;
			}

			if ( prepare is not null )
				counts.CopyTo( prepare.Counts );
			Span<int> offsets = stackalloc int[8];
			int total = 0;
			for ( int lod = 0; lod < switches.Length; lod++ )
			{
				if ( counts[lod] == instances.Length )
				{
					if ( prepare is null )
						Graphics.DrawModelInstanced( model, instances, lod );
					else
						instances.CopyTo( prepare.Reserve( instances.Length ) );
					return;
				}
				offsets[lod] = total;
				total += counts[lod];
			}
			var sorted = prepare?.Reserve( total ) ?? (rentedTransforms = ArrayPool<Transform>.Shared.Rent( total ));
			for ( int i = 0; i < instances.Length; i++ )
				sorted[offsets[levels[i]]++] = instances[i];
			if ( prepare is null )
				SubmitOpaque( sorted, counts );
		}
		finally
		{
			if ( rentedLevels is not null )
				ArrayPool<byte>.Shared.Return( rentedLevels );
			if ( rentedTransforms is not null )
				ArrayPool<Transform>.Shared.Return( rentedTransforms );
		}
	}
	static float PropDrawRange( float size )
	{
		float range = RvWorldStreaming.PropRange( size );
		if ( RvWorldStreaming.PropDistance <= 0 )
			return range;

		float cap = size switch
		{
			< 40f => 180f * RvUtility.Inches,
			< 120f => 450f * RvUtility.Inches,
			< 400f => 1000f * RvUtility.Inches,
			_ => float.MaxValue
		};
		return Math.Min( range, cap );
	}

	void SubmitOpaque( Transform[] instances, ReadOnlySpan<int> counts )
	{
		int start = 0;
		for ( int lod = 0; lod < Math.Max( 1, switches.Length ); lod++ )
		{
			if ( counts[lod] == 0 )
				continue;
			Graphics.DrawModelInstanced( model, instances.AsSpan( start, counts[lod] ), lod );
			start += counts[lod];
		}
	}

}
