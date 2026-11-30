using System.Buffers;

namespace RealVirtuality;

/// <summary>
/// Batch vegetation by mesh LOD, submitting both neighbours only inside a transition.
/// </summary>
internal sealed class VegetationLods
{
	const float FadeStart = 0.85f;
	readonly Model model;
	readonly ModelLoader.ShadowBuffer shadowBuffer;
	readonly int[] levels;
	readonly float[] thresholds;

	internal GpuPlacementBatch CreateGpuBatch()
	{
		var attributes = createAttributes?.Invoke();
		attributes?.Set( "RvGrassHeight", new Vector2( model.Bounds.Mins.z, 1f / Math.Max( model.Bounds.Size.z, 0.001f ) ) );
		return GpuPlacementBatch.Create( model, levels, thresholds, FadeStart, shadowBuffer, attributes );
	}

	readonly Func<RenderAttributes> createAttributes;
	readonly List<ViewBindings> views = [];

	sealed class ViewBindings
	{
		public Vector4 Eye, Range;
		public ulong Frame;
		public RenderAttributes[] Levels;
		public int BoundLevels;
	}

	internal void Submit( PlacementBatch.PreparedInstances list, Vector3 eye, float metric, Vector3 rangeEye, float distance, bool horizontal )
	{
		RenderAttributes[] bindings = null;
		bool shadow = Graphics.LayerType == SceneLayerType.Shadow;
		int start = 0;
		for ( int i = 0; i < levels.Length; i++ )
		{
			int count = list.Counts[i];
			if ( count == 0 )
				continue;
			bindings ??= BindView( new Vector4( eye, metric ), new Vector4( rangeEye, horizontal ? -distance : distance ), list.Counts );
			SubmitLevel( list.Instances.AsSpan( start, count ), i, bindings[i], shadow );
			start += count;
		}
	}

	void SubmitLevel( Span<Transform> transforms, int level, RenderAttributes attributes, bool shadow )
	{
		int lod = levels[level];
		bool authored = shadow && shadowBuffer is not null && (shadowBuffer.Levels & (1 << lod)) != 0;
		Graphics.DrawModelInstanced( authored ? shadowBuffer.Model : model, transforms, authored ? 0 : lod, attributes );
	}

	/// <param name="detail">Scales every switch distance. Below one the model simplifies sooner.</param>
	public VegetationLods( Model model, Func<RenderAttributes> createAttributes = null, float detail = 1 )
	{
		this.model = model;
		ModelLoader.ShadowBuffers.TryGetValue( model, out shadowBuffer );
		this.createAttributes = createAttributes;
		var info = model.MeshInfo;
		var distances = info.LodSwitchDistances;
		int count = Math.Clamp( Math.Min( info.LodCount, distances.Length ), 1, 8 );
		levels = Enumerable.Range( 0, count ).Where( i => i == 0 || distances[i] > 0 ).ToArray();
		thresholds = levels.Select( i => i == 0 ? 0f : distances[i] * detail ).ToArray();
	}

	// Depth, colour and shadow jobs can be recorded concurrently. Never rewrite
	// attributes used by another view or mesh level during the same frame.
	RenderAttributes[] BindView( Vector4 eye, Vector4 range, ReadOnlySpan<int> counts )
	{
		lock ( views )
		{
			ulong frame = Application.FrameCount;
			ViewBindings free = null;
			bool matched = false;
			foreach ( var candidate in views )
			{
				if ( candidate.Eye.Equals( eye ) && candidate.Range.Equals( range ) )
				{
					free = candidate;
					matched = true;
					break;
				}
				if ( candidate.Frame + 1 < frame )
					free = candidate;
			}
			if ( free is null )
			{
				free = new ViewBindings { Levels = new RenderAttributes[levels.Length] };
				views.Add( free );
			}
			free.Frame = frame;
			if ( !matched )
			{
				free.Eye = eye;
				free.Range = range;
				free.BoundLevels = 0;
			}
			for ( int i = 0; i < levels.Length; i++ )
			{
				if ( counts[i] == 0 || (free.BoundLevels & (1 << i)) != 0 )
					continue;
				var attributes = free.Levels[i];
				if ( attributes is null )
				{
					attributes = free.Levels[i] = createAttributes?.Invoke() ?? new RenderAttributes();
					if ( createAttributes is not null )
					{
						var bounds = model.Bounds;
						attributes.Set( "RvGrassHeight", new Vector2( bounds.Mins.z, 1f / Math.Max( bounds.Size.z, 0.001f ) ) );
					}
					attributes.Set( "RvLodBand", new Vector3( thresholds[i], i + 1 < levels.Length ? thresholds[i + 1] : 0, FadeStart ) );
				}
				attributes.Set( "RvLodEye", eye );
				attributes.Set( "RvRangeEye", range );
				free.BoundLevels |= 1 << i;
			}
			return free.Levels;
		}
	}

	public void Draw( Span<Transform> instances, Vector3 eye, float metric, bool orthographic,
		Vector3 rangeEye, float distance, bool horizontal, PlacementBatch.PreparedInstances prepare = null )
	{
		bool shadow = Graphics.LayerType == SceneLayerType.Shadow;
		Span<int> counts = stackalloc int[8];
		counts.Clear();
		var rented = instances.Length > 256 ? ArrayPool<byte>.Shared.Rent( instances.Length ) : null;
		Span<byte> masks = rented is null ? stackalloc byte[instances.Length] : rented;
		Transform[] sorted = null;
		try
		{
			int total = 0;
			for ( int i = 0; i < instances.Length; i++ )
			{
				var t = instances[i];
				var delta = t.Position - rangeEye;
				if ( horizontal )
					delta.z = 0;
				masks[i] = 0;
				if ( delta.LengthSquared >= distance * distance )
					continue;
				float projected = (orthographic ? metric : metric * eye.Distance( t.Position )) / Math.Max( t.UniformScale, 0.0001f );
				int level = levels.Length - 1;
				while ( level > 0 && projected < thresholds[level] )
					level--;
				masks[i] = (byte)(1 << level);
				counts[level]++;
				total++;
				if ( level + 1 < levels.Length && projected > thresholds[level + 1] * FadeStart )
				{
					masks[i] |= (byte)(1 << (level + 1));
					counts[level + 1]++;
					total++;
				}
			}

			if ( total == 0 )
				return;
			if ( prepare is not null )
				counts.CopyTo( prepare.Counts );
			var bindings = prepare is null ? BindView( new Vector4( eye, orthographic ? -metric : metric ),
				new Vector4( rangeEye, horizontal ? -distance : distance ), counts ) : null;

			Span<int> offsets = stackalloc int[8];
			int end = 0;
			for ( int level = 0; level < levels.Length; level++ )
			{
				if ( total == instances.Length && counts[level] == total )
				{
					if ( prepare is not null )
						instances.CopyTo( prepare.Reserve( total ) );
					else
						SubmitLevel( instances, level, bindings[level], shadow );
					return;
				}
				offsets[level] = end;
				end += counts[level];
			}
			sorted = prepare?.Reserve( total ) ?? ArrayPool<Transform>.Shared.Rent( total );
			for ( int i = 0; i < instances.Length; i++ )
			{
				for ( int mask = masks[i]; mask != 0; mask &= mask - 1 )
				{
					int level = System.Numerics.BitOperations.TrailingZeroCount( (uint)mask );
					sorted[offsets[level]++] = instances[i];
				}
			}
			if ( prepare is not null )
				return;
			for ( int level = 0; level < levels.Length; level++ )
				if ( counts[level] > 0 )
					SubmitLevel( sorted.AsSpan( offsets[level] - counts[level], counts[level] ), level, bindings[level], shadow );
		}
		finally
		{
			if ( rented is not null )
				ArrayPool<byte>.Shared.Return( rented );
			if ( prepare is null && sorted is not null )
				ArrayPool<Transform>.Shared.Return( sorted );
		}
	}
}
