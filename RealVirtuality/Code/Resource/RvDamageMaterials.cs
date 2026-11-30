using System.Collections.Concurrent;
using Vec3 = System.Numerics.Vector3;

namespace RealVirtuality;

/// <summary>
/// The material and texture swaps a config's Damage class lists for one damage stage.
/// Each entry is a triple: the intact file, then its half-damaged and destroyed replacements.
/// </summary>
internal sealed class RvDamageMaterials
{
	const uint BinarizedConfig = 0x50617200;

	readonly Dictionary<string, string> materials = new( StringComparer.OrdinalIgnoreCase );
	readonly Dictionary<string, string> textures = new( StringComparer.OrdinalIgnoreCase );
	// Shared by every load of the model, which can run on several threads.
	readonly ConcurrentDictionary<string, OdolModel.ModelMaterial> decoded = new( StringComparer.OrdinalIgnoreCase );

	public bool HasReplacements => materials.Count + textures.Count > 0;

	/// <param name="stage">1 for half-damaged, 2 for destroyed.</param>
	public RvDamageMaterials( RvGameMount host, object[] materialTriples, object[] textureTriples, int stage )
	{
		Read( materialTriples, materials );
		Read( textureTriples, textures );

		void Read( object[] triples, Dictionary<string, string> target )
		{
			for ( int i = 0; i + 2 < triples.Length; i += 3 )
			{
				if ( triples[i] is not string original || triples[i + stage] is not string replacement )
					continue;

				original = RvUtility.NormalizePath( original );
				replacement = RvUtility.NormalizePath( replacement );
				if ( original != replacement && host.FindContent( replacement ) is not null )
					target[original] = replacement;
			}
		}
	}

	/// <summary>
	/// The material for a section at this damage stage.
	/// </summary>
	public Material Surface( RvGameMount host, string texture, OdolModel.ModelMaterial source )
	{
		if ( source is not null && materials.TryGetValue( source.Name, out var path ) )
		{
			if ( !decoded.TryGetValue( path, out var replacement ) )
				replacement = decoded.GetOrAdd( path, ReadMaterial( host.Read( path ), path ) );

			source = replacement ?? source;
		}

		return host.Surface( textures.GetValueOrDefault( texture, texture ), source );
	}

	/// <summary>
	/// For each shader, the RVMAT stage that supplies the base, normal, detail, macro, ambient and specular
	/// textures in turn. Zero keeps the neutral default for a stage the shader leaves out.
	/// </summary>
	static int[] StageLayout( RvConfig config ) => config.Text( "PixelShaderID" )?.ToLowerInvariant() switch
	{
		"multi" => config.Classes.ContainsKey( "Stage14" )
			? [0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14]
			: [0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10],
		"normal" => [],
		"super" or "normalmapdetailmacroasspeculardimap" => [0, 1, 2, 3, 4, 5],
		"normalmapmacroasspeculardimap" => [0, 1, 0, 2, 3, 4],
		"normalmapdetailspeculardimap" => [0, 1, 2, 0, 0, 3],
		"normalmapspeculardimap" or "normalmapspecularmap" => [0, 1, 0, 0, 0, 2],
		_ => null
	};

	/// <summary>
	/// Damage RVMATs aren't referenced by any model, so unlike the materials embedded in a P3D
	/// they have to be read from their own binarized config. Null for shaders the mount can't reproduce.
	/// </summary>
	static OdolModel.ModelMaterial ReadMaterial( byte[] bytes, string path )
	{
		if ( bytes.Length < 16 || BitConverter.ToUInt32( bytes ) != BinarizedConfig )
			return null;

		var config = RvConfig.Read( bytes );
		var stages = StageLayout( config );
		if ( stages is null )
			return null;

		string shader = config.Text( "PixelShaderID" );
		bool layered = string.Equals( shader, "Multi", StringComparison.OrdinalIgnoreCase );
		var kind = layered ? OdolModel.MaterialKind.Layered
			: stages.Length == 0 ? OdolModel.MaterialKind.Basic
			: string.Equals( shader, "NormalMapSpecularMap", StringComparison.OrdinalIgnoreCase ) ? OdolModel.MaterialKind.SpecularMap
			: OdolModel.MaterialKind.Super;

		var layers = new OdolModel.Layer[stages.Length];
		for ( int i = 0; i < layers.Length; i++ )
		{
			layers[i] = OdolModel.Layer.Empty;
			if ( !layered && stages[i] == 0 )
				continue;

			if ( !config.Classes.TryGetValue( $"Stage{stages[i]}", out var stage ) || stage.Text( "texture" ) is not { } texture )
				return null;

			var generator = stage;
			if ( layered )
			{
				// Retail RVMATs encode TexGen references as either strings or numbers.
				if ( !int.TryParse( stage.Text( "texGen" ), out int index ) )
					index = (int)stage.Number( "texGen", 0 );

				if ( !config.Classes.TryGetValue( $"TexGen{index}", out generator ) )
					return null;
			}

			generator.Classes.TryGetValue( "uvTransform", out var uv );
			bool secondUV = string.Equals( generator.Text( "uvSource" ), "tex1", StringComparison.OrdinalIgnoreCase );
			layers[i] = new( RvUtility.NormalizePath( texture ), secondUV ? OdolModel.SecondUV : 0u,
				Vector( uv, "aside", Vec3.UnitX ), Vector( uv, "up", Vec3.UnitY ), Vector( uv, "pos", Vec3.Zero ) );
		}

		float roughness = OdolModel.Roughness( Vector( config, "specular", Vec3.Zero ), config.Number( "specularPower", 0 ) );

		return new( path, layers, kind, Vector( config, "diffuse", Vec3.One ), roughness,
			Vector( config, "ambient", Vec3.One ), Vector( config, "forcedDiffuse", Vec3.Zero ), Vector( config, "emmisive", Vec3.Zero ) );

		static Vec3 Vector( RvConfig node, string field, Vec3 fallback ) =>
			node?.OptionalArray( field ) is { Length: >= 3 } a ? new( Component( a[0] ), Component( a[1] ), Component( a[2] ) ) : fallback;

		// Retail materials hold mistyped components such as "0.7.0".
		static float Component( object value ) =>
			value is string text ? RvArithmetic.Evaluate( text, leading: true ) : RvConfig.ToNumber( value );
	}
}
