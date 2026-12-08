using Sandbox;
using Sandbox.Mounting;
using System.Collections.Generic;

namespace SourceEngine2;

public abstract partial class Source2GameMount : Source2BaseMount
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

	protected static Material CreateFilmicMaterial( string profilePath, IReadOnlyDictionary<string, object> curve, bool clampToWhite )
	{
		float Read( string name, float fallback ) => curve.TryGetValue( name, out var value ) ? System.Convert.ToSingle( value ) : fallback;
		float shoulder = Read( "m_flShoulderStrength", 0.15f );
		float linear = Read( "m_flLinearStrength", 0.5f );
		float angle = Read( "m_flLinearAngle", 0.1f );
		float toe = Read( "m_flToeStrength", 0.2f );
		float numerator = Read( "m_flToeNum", 0.02f );
		float denominator = Read( "m_flToeDenom", 0.3f );
		float white = System.MathF.Pow( 2, Read( "m_flWhitePoint", 4 ) );

		// Factor the filmic curve before normalizing. Nearly linear curves lose precision when subtracting the toe offset.
		var coefficients = new Vector4( shoulder * (denominator - numerator), linear * (angle * denominator - numerator), shoulder, linear );
		float toeOffset = toe * denominator;
		float scale = (white * (white * shoulder + linear) + toeOffset) / (white * (white * coefficients.x + coefficients.y));
		if ( !float.IsFinite( scale ) || denominator <= 0 || toeOffset < 0 || (toeOffset == 0 && linear <= 0) ) return null;

		var material = Material.Create( profilePath + "/tonemapping.vmat", "shaders/cs2/tonemapping.shader" );
		material?.Set( "Curve", coefficients );
		material?.Set( "Range", new Vector4( toeOffset, clampToWhite ? white : float.MaxValue, scale, 2.8f * System.MathF.Pow( 2, Read( "m_flExposureBias", 0 ) ) ) );
		return material;
	}

	protected override PrefabFile CreateCompiledPrefab( string path, Dictionary<string, object> data )
		=> ParticlePrefab.Create( Ident, path, data );
}
