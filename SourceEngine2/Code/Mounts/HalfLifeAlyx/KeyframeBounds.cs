using Sandbox;
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace HalfLifeAlyx;

public sealed partial class AlyxMount
{
	internal const string PositionKeys = "texture_based_animation_position_keys";
	readonly ConditionalWeakTable<Texture, Dictionary<string, BBox>> animationBounds = new();

	internal BBox GetAnimationBounds( MapLoader.ObjectEntry entity, Model model, Texture position )
	{
		var min = entity.GetValue<Vector3>( "anim_bounds_min" );
		var max = entity.GetValue<Vector3>( "anim_bounds_max" );
		if ( min.x < max.x && min.y < max.y && min.z < max.z ) return new BBox( min, max );

		var cached = animationBounds.GetOrCreateValue( position );
		if ( cached.TryGetValue( model.Name, out var bounds ) ) return bounds;

		bounds = model.RenderBounds;
		bool half = position.ImageFormat == ImageFormat.RGBA16161616F;
		if ( !half && position.ImageFormat != ImageFormat.RGBA32323232F ) return bounds;
		var pixels = ReadTexturePixels( entity, PositionKeys );
		int width = position.Width, stride = half ? 8 : 16;
		if ( pixels.Length != (long)width * position.Height * stride ) return bounds;

		var pivots = new Vector3[width];
		var radii = new float[width];
		var vertices = model.MeshInfo.LodCount <= 1 ? model.GetVertices() : null;
		for ( int x = 0; x < width; x++ )
		{
			pivots[x] = PositionKey( pixels.Slice( x * stride ), half );
			// GetVertices covers LOD 0. The model box bounds the radius for every LOD.
			radii[x] = vertices is { Length: > 0 } ? -1 : Vector3.Max( (pivots[x] - bounds.Mins).Abs(), (pivots[x] - bounds.Maxs).Abs() ).Length;
		}

		if ( vertices is not null )
		{
			foreach ( var vertex in vertices )
			{
				float column = Math.Clamp( vertex.TexCoord1.x * width - 0.5f, 0, width - 1 );
				int left = (int)column, right = Math.Min( left + 1, width - 1 );
				var pivot = Vector3.Lerp( pivots[left], pivots[right], column - left );
				float radius = (vertex.Position - pivot).Length;
				radii[left] = Math.Max( radii[left], radius );
				if ( column > left ) radii[right] = Math.Max( radii[right], radius );
			}
		}

		// Rotation preserves distance to the pivot. Linear filtering stays inside the bounds of the contributing keys.
		for ( int row = 0, offset = 0; row < position.Height; row++ )
		{
			for ( int x = 0; x < width; x++, offset += stride )
			{
				if ( radii[x] < 0 ) continue;
				var center = pivots[x];
				if ( row != 0 ) center += PositionKey( pixels.Slice( offset ), half );
				bounds.Mins = Vector3.Min( bounds.Mins, center - radii[x] );
				bounds.Maxs = Vector3.Max( bounds.Maxs, center + radii[x] );
			}
		}

		cached[model.Name] = bounds;
		return bounds;
	}

	static Vector3 PositionKey( ReadOnlySpan<byte> texel, bool half ) => half
		? new Vector3( (float)BitConverter.ToHalf( texel[4..] ), (float)BitConverter.ToHalf( texel ), (float)BitConverter.ToHalf( texel[2..] ) )
		: new Vector3( BitConverter.ToSingle( texel[8..] ), BitConverter.ToSingle( texel ), BitConverter.ToSingle( texel[4..] ) );
}

internal sealed class KeyframeRenderer : ModelRenderer
{
	internal BBox AnimationBounds { get; set; }

	protected override void OnEnabled()
	{
		base.OnEnabled();
		ApplyAnimationBounds();
		Transform.OnTransformChanged += ApplyAnimationBounds;
	}

	protected override void OnDisabled()
	{
		Transform.OnTransformChanged -= ApplyAnimationBounds;
		base.OnDisabled();
	}

	void ApplyAnimationBounds()
	{
		if ( SceneObject.IsValid() ) SceneObject.LocalBounds = AnimationBounds;
	}
}
