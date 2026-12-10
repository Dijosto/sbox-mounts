using Sandbox;
using UnrealEngine4.Formats;

namespace UnrealEngine4.Spyro;

public sealed partial class SpyroMount
{
	private protected override SurfaceInputs FindInputs( UnrealMaterial material )
	{
		var inputs = base.FindInputs( material );

		// A hill: rock tiled over its sides, and the level's grass where a mask over the whole of it says, in the
		// colours its fields of grass are given.
		if ( material.Textures.ContainsKey( "Mask" ) && material.Vectors.TryGetValue( "Albedo", out var grass ) && material.Vectors.ContainsKey( "Gradient - Top" ) )
		{
			foreach ( string pattern in new[] { "Pattern 1", "Pattern 2" } )
			{
				if ( !material.Vectors.TryGetValue( $"{pattern} - Albedo", out var patch ) ) continue;

				// A pattern covers about half the ground it is spread over, at the strength it is given.
				float share = material.Scalar( $"{pattern} - Str", 0 ) * 0.5f;
				grass = new Color( grass.r + (patch.r - grass.r) * share, grass.g + (patch.g - grass.g) * share, grass.b + (patch.b - grass.b) * share );
			}

			inputs.Blend = ("Mask", 0);
			inputs.BlendTint = grass;
			inputs.Repeat = new Vector2( material.Scalar( "Tiling X", 1 ), material.Scalar( "Tiling Y", 1 ) );
		}

		// Falling water. One texture holds its three masks: where its colour varies, its streaks, and its lines of
		// foam. It is its colour with half its variation and a quarter its streaks, as those masks cover it, the foam
		// laid over where its mask says, all of it running down.
		if ( material.Vectors.TryGetValue( "Water - Foam Color", out var foam ) && material.Vectors.TryGetValue( "Water - Base Color", out var water ) )
		{
			var varied = material.Vector( "Water - Base Variation", default );
			var streaks = material.Vector( "Water - Stripes Color", water );
			var body = new Color( water.r + varied.r * 0.5f, water.g + varied.g * 0.5f, water.b + varied.b * 0.5f );
			inputs.Tint = new Color( body.r + (streaks.r - body.r) * 0.25f, body.g + (streaks.g - body.g) * 0.25f, body.b + (streaks.b - body.b) * 0.25f );
			foreach ( var (texture, sampler) in material.Samples )
			{
				if ( sampler != "SAMPLERTYPE_Masks" ) continue;
				inputs.Blend = (texture, 2);
				inputs.BlendTint = foam;
				break;
			}
			inputs.Scroll = new Vector2( 0, -WaterFall );
		}

		return inputs;
	}

	// How fast falling water's streaks run down it, in lengths of its texture a second.
	const float WaterFall = 0.6f;
}
