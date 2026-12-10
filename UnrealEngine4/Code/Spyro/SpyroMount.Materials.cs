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

		return inputs;
	}
}
