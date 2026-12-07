using Sandbox;
using Sandbox.Mounting;
using System.Collections.Generic;

namespace SourceEngine2;

public abstract class Source2GameMount : Source2BaseMount
{
	static readonly string[] PrefabExtensions = [".vpcf_c"];

	protected override IReadOnlyList<string> CompiledPrefabExtensions => PrefabExtensions;

	protected override Material GetPostProcessingMaterial( string profilePath )
	{
		var grade = GetColorCorrectionTexture( profilePath );
		if ( grade is not { IsError: false } ) return null;

		var material = Material.Create( profilePath + "/color_correction.vmat", "shaders/source2/color_correction.shader" );
		if ( material is null ) return null;

		float texel = 1.0f / grade.Width;
		material.Set( "GradingUvTransform", new Vector2( 1 - texel, 0.5f * texel ) );
		material.Set( "g_tGradingVolume", grade );
		return material;
	}

	protected override PrefabFile CreateCompiledPrefab( string path, Dictionary<string, object> data )
		=> ParticlePrefab.Create( Ident, path, data );
}
