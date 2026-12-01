using Cyberpunk2077.Red;
using System.Collections.Concurrent;

namespace Cyberpunk2077;

/// <summary>
/// Multilayered materials blend up to 20 tiled surface layers (.mltemplate) through a mask atlas (.mlmask).
/// That blend needs the mask atlas and per-layer shading, so this keeps only the first layer, which covers the
/// whole surface underneath the others: its tiled color/roughness/metalness with the setup's color and
/// level overrides, and the material's own untiled global normal map when it has one.
/// </summary>
internal static class MultilayerApproximation
{
	sealed record BaseLayer( RedResourceRef Color, RedResourceRef Normal, RedResourceRef Roughness, RedResourceRef Metalness,
		Vector4 Uv, Vector3 Tint, Vector2 RoughnessRange, Vector2 MetalnessRange, float NormalStrength );

	static readonly ConcurrentDictionary<ulong, BaseLayer> Layers = new();

	public static void ClearCache() => Layers.Clear();

	/// <summary>
	/// False when the setup or its first layer can't be read, so the caller falls back to plain parameters.
	/// </summary>
	public static bool Apply( GameMount mount, MaterialParameters parameters, RedResourceRef setup, MaterialDescription description )
	{
		if ( Layers.GetOrAdd( setup.Hash, _ => ReadBaseLayer( mount, setup ) ) is not { } layer ) return false;

		description.ColorMap = layer.Color;
		description.RoughnessMap = layer.Roughness;
		description.MetalnessMap = layer.Metalness;
		description.ColorUv = layer.Uv;
		description.Tint = layer.Tint;
		description.RoughnessRange = layer.RoughnessRange;
		description.MetalnessRange = layer.MetalnessRange;

		if ( parameters.Ref( "GlobalNormal", "BakedNormal" ) is { } globalNormal )
		{
			description.NormalMap = globalNormal;
		}
		else
		{
			description.NormalMap = layer.Normal;
			description.NormalUv = layer.Uv;
			description.NormalStrength = layer.NormalStrength;
		}

		return true;
	}

	static BaseLayer ReadBaseLayer( GameMount mount, RedResourceRef setup )
	{
		var layer = mount.OpenCr2w( setup )?.Root?.Objects( "layers" ).FirstOrDefault();
		if ( layer is null ) return null;

		var template = mount.OpenCr2w( layer.Ref( "material" ) )?.Root;
		if ( template?.Type != "Multilayer_LayerTemplate" ) return null;

		var overrides = template.Object( "overrides" );
		var tile = Positive( layer.Float( "matTile", 1 ) ) * Positive( template.Float( "tilingMultiplier", 1 ) );
		var color = Override( overrides, "colorScale", layer.String( "colorScale" ) )?.Array( "v" ).Select( ToFloat ).ToArray();

		return new BaseLayer(
			template.Ref( "colorTexture" ),
			template.Ref( "normalTexture" ),
			template.Ref( "roughnessTexture" ),
			template.Ref( "metalnessTexture" ),
			new Vector4( tile, tile, layer.Float( "offsetU" ), layer.Float( "offsetV" ) ),
			color is { Length: >= 3 } ? new Vector3( color[0], color[1], color[2] ) : Vector3.One,
			Levels( Override( overrides, "roughLevelsOut", layer.String( "roughLevelsOut" ) ) ),
			Levels( Override( overrides, "metalLevelsOut", layer.String( "metalLevelsOut" ) ) ),
			Override( overrides, "normalStrength", layer.String( "normalStrength" ) )?.Float( "v", 1 ) ?? 1 );
	}

	/// <summary>
	/// The template's override entry named by the layer; layers name "null" for the template's neutral entry.
	/// </summary>
	static RedObject Override( RedObject overrides, string list, string name )
	{
		if ( overrides is null ) return null;

		var entries = overrides.Objects( list ).ToList();
		return entries.FirstOrDefault( e => e.String( "n" ) == (name ?? "null") ) ?? entries.FirstOrDefault( e => e.String( "n" ) == "null" );
	}

	/// <summary>
	/// Output levels are stored as [high, low].
	/// </summary>
	static Vector2 Levels( RedObject levels )
	{
		var v = levels?.Array( "v" ).Select( ToFloat ).ToArray();
		return v is { Length: >= 2 } ? new Vector2( Math.Clamp( v[1], 0, 1 ), Math.Clamp( v[0], 0, 1 ) ) : new Vector2( 0, 1 );
	}

	static float ToFloat( object value ) => value switch
	{
		float f => f,
		double d => (float)d,
		_ => 0,
	};

	static float Positive( float value ) => value > 0 ? value : 1;
}
