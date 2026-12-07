using System.Collections.Generic;

namespace CounterStrike2;

public sealed partial class CounterStrikeMount
{
	protected override (float Visible, float Lighting) GetSkyExposure( Sandbox.Material material )
	{
		float lighting = material.GetVector4( "g_flBrightnessExposureBias" ).x;
		return (lighting + material.GetVector4( "g_flRenderOnlyExposureBias" ).x, lighting);
	}

	protected override Sandbox.Material CreateTonemappingMaterial( string profilePath, IReadOnlyDictionary<string, object> curve )
		=> CreateFilmicMaterial( profilePath, curve, clampToWhite: true );
}
