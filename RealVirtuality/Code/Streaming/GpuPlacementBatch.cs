using Sandbox.Rendering;

namespace RealVirtuality;

/// <summary>Resident placement transforms, compacted for each view and mesh LOD entirely on the GPU.</summary>
internal sealed class GpuPlacementBatch : IDisposable
{
	static readonly ComputeShader Cull = new( "shaders/rv_placement_cull.shader" );
	readonly RenderAttributes attributes;
	readonly RenderAttributes opaqueDraw = new();
	readonly bool crossFade;
	readonly Model model;
	readonly Level[] levels;
	readonly Dictionary<Transform[], int> offsets = [];
	GpuBuffer<GpuInstanceTransform> placements;
	readonly GpuBuffer<GpuInstanceTransform>[] visible;
	int count;

	sealed class DrawRange( Model model, int lod, GpuBuffer.IndirectDrawIndexedArguments[] template ) : IDisposable
	{
		GpuBuffer<GpuBuffer.IndirectDrawIndexedArguments> args;

		public void Submit( GpuBuffer<GpuInstanceTransform> instances, RenderAttributes bindings )
		{
			if ( args is null )
			{
				args = new( template.Length, GpuBuffer.UsageFlags.IndirectDrawArguments );
				args.SetData( template );
			}
			Graphics.ResourceBarrierTransition( args, ResourceState.CopyDestination );
			for ( int i = 0; i < template.Length; i++ )
				instances.CopyStructureCount( args, i * args.ElementSize + sizeof( uint ) );
			Graphics.ResourceBarrierTransition( args, ResourceState.CopyDestination, ResourceState.IndirectArgument );
			Graphics.DrawModelInstancedIndirect( model, instances, args, 0, lod, bindings );
		}

		public void Dispose() => args?.Dispose();
	}

	sealed record Level( Vector3 Band, DrawRange[] Color, DrawRange[] Shadow );

	GpuPlacementBatch( Model model, Level[] levels, bool crossFade, RenderAttributes attributes )
	{
		this.model = model;
		this.levels = levels;
		visible = new GpuBuffer<GpuInstanceTransform>[levels.Length];
		this.attributes = attributes ?? new();
		this.crossFade = crossFade;
		float Switch( int i ) => i < levels.Length ? levels[i].Band.x : 0;
		this.attributes.Set( "RvSwitches0", new Vector4( Switch( 0 ), Switch( 1 ), Switch( 2 ), Switch( 3 ) ) );
		this.attributes.Set( "RvSwitches1", new Vector4( Switch( 4 ), Switch( 5 ), Switch( 6 ), Switch( 7 ) ) );
		this.attributes.Set( "RvLevelCount", levels.Length );
		this.attributes.Set( "RvFadeStart", levels[0].Band.z );
	}

	public static GpuPlacementBatch Create( Model model, int[] lods, float[] thresholds, float fadeStart, ModelLoader.ShadowBuffer caster, RenderAttributes attributes = null )
	{
		static DrawRange[] Ranges( Model source, int lod )
		{
			if ( !ModelLoader.PlacementDrawMeshes.TryGetValue( source, out var levels ) || levels[lod] is not { } parts ) return null;
			return parts.Select( ModelLoader.IndirectPart ).Select( part => new DrawRange( part, 0, part.MeshInfo.Meshes.Single().DrawCalls.Select( d =>
				new GpuBuffer.IndirectDrawIndexedArguments
				{
					IndexCount = (uint)d.Indices, FirstIndex = (uint)d.StartIndex, BaseVertex = d.BaseVertex
				} ).ToArray() ) ).ToArray();
		}

		var levels = new Level[lods.Length];
		for ( int i = 0; i < levels.Length; i++ )
		{
			var color = Ranges( model, lods[i] );
			var shadow = caster is not null && (caster.Levels & (1 << lods[i])) != 0 ? Ranges( caster.Model, 0 ) : color;
			if ( color is null || shadow is null ) return null;
			levels[i] = new( new( thresholds[i], i + 1 < levels.Length ? thresholds[i + 1] : 0, fadeStart ), color, shadow );
		}
		return new( model, levels, fadeStart < 1, attributes );
	}

	public void Upload( Transform[][] cells )
	{
		count = cells.Sum( c => c.Length );
		if ( count == 0 ) return;
		if ( placements is null || placements.ElementCount < count )
		{
			int capacity = Math.Max( count, (placements?.ElementCount ?? 0) * 3 / 2 );
			placements?.Dispose();
			foreach ( var buffer in visible ) buffer?.Dispose();
			placements = new( capacity );
			for ( int i = 0; i < visible.Length; i++ )
				visible[i] = new( capacity, GpuBuffer.UsageFlags.Structured | GpuBuffer.UsageFlags.Append );
			for ( int i = 0; i < 8; i++ )
				attributes.Set( $"RvVisible{i}", visible[i < levels.Length ? i : 0] );
			offsets.Clear();
		}
		var previous = new Dictionary<Transform[], int>( offsets );
		offsets.Clear();
		int start = 0;
		foreach ( var cell in cells )
		{
			if ( !previous.TryGetValue( cell, out int old ) || old != start )
			{
				var data = new GpuInstanceTransform[cell.Length];
				for ( int i = 0; i < data.Length; i++ ) data[i] = GpuInstanceTransform.From( cell[i] );
				placements.SetData( data, start );
			}
			offsets[cell] = start;
			start += cell.Length;
		}
	}

	public void Draw( Frustum frustum, Vector4 eye, Vector4 rangeEye, bool shadow, float windMargin )
	{
		if ( count == 0 ) return;
		static Vector4 Equation( Plane plane ) => new( plane.Normal, -plane.Distance );
		attributes.Set( "RvPlacementCount", count );
		attributes.Set( "RvPlacements", placements );
		attributes.Set( "RvPlacementCenter", model.Bounds.Center );
		attributes.Set( "RvPlacementExtent", model.Bounds.Size * 0.5f );
		attributes.Set( "RvLodEye", eye );
		attributes.Set( "RvRangeEye", rangeEye );
		attributes.Set( "RvLeftPlane", Equation( frustum.LeftPlane ) );
		attributes.Set( "RvRightPlane", Equation( frustum.RightPlane ) );
		attributes.Set( "RvTopPlane", Equation( frustum.TopPlane ) );
		attributes.Set( "RvBottomPlane", Equation( frustum.BottomPlane ) );
		attributes.Set( "RvNearPlane", Equation( frustum.NearPlane ) );
		attributes.Set( "RvFarPlane", Equation( frustum.FarPlane ) );

		attributes.Set( "RvWindMargin", windMargin );
		attributes.Set( "RvDistantShadow", !crossFade && shadow ? Math.Min( Math.Abs( rangeEye.w ) * 0.5f, 200f * RvUtility.Inches ) : -1f );
		for ( int i = 0; i < levels.Length; i++ )
		{
			Graphics.ResourceBarrierTransition( visible[i], ResourceState.GenericRead, ResourceState.UnorderedAccess );
			visible[i].SetCounterValue( 0 );
		}
		Cull.DispatchWithAttributes( attributes, count, 1, 1 );
		for ( int i = 0; i < levels.Length; i++ )
		{
			var level = levels[i];
			attributes.Set( "RvLodBand", level.Band );
			Graphics.UavBarrier( visible[i] );
			Graphics.ResourceBarrierTransition( visible[i], ResourceState.UnorderedAccess, ResourceState.GenericRead );
			foreach ( var part in shadow ? level.Shadow : level.Color )
				part.Submit( visible[i], crossFade ? attributes : opaqueDraw );
		}
	}

	public void Dispose()
	{
		count = 0;
		placements?.Dispose();
		foreach ( var buffer in visible ) buffer?.Dispose();
		foreach ( var level in levels )
		{
			foreach ( var part in level.Color ) part.Dispose();
			if ( level.Color != level.Shadow )
				foreach ( var part in level.Shadow ) part.Dispose();
		}
	}
}
