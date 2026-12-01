using Cyberpunk2077.Red;

namespace Cyberpunk2077;

/// <summary>
/// Maps resolved game material parameters onto <see cref="MaterialDescription"/>. The game has hundreds of
/// material templates; this covers the parameter names shared by the common ones (metal_base, pbr_simple,
/// skin, mesh_decal*, glass*, speedtree*, hair, multilayered*) and falls back to whatever color and normal
/// maps a material names.
/// </summary>
internal static class MaterialMapping
{
	static readonly string[] ColorKeys = ["BaseColor", "DiffuseTexture", "Albedo", "DiffuseMap", "Diffuse", "MainTexture", "ColorTexture", "BaseTexture"];
	static readonly string[] TintKeys = ["BaseColorScale", "DiffuseColor", "BaseColor", "Color", "ColorScale"];
	static readonly string[] NormalKeys = ["Normal", "NormalTexture", "NormalMap", "GlobalNormal", "BakedNormal"];
	static readonly string[] RoughnessKeys = ["Roughness", "RoughnessTexture", "RoughnessMap"];
	static readonly string[] MetalnessKeys = ["Metalness", "MetalnessTexture", "MetalnessMap"];
	static readonly string[] EmissiveKeys = ["Emissive", "EmissiveTexture", "EmissiveMap"];

	const float DefaultRoughness = 0.6f;
	const float HairRoughness = 0.45f;
	const float GlassOpacity = 0.3f;
	const float CutoutReference = 0.5f;
	const float MaxEmissiveScale = 16f;
	static readonly Vector3 UntexturedGrey = new( 0.5f );

	public static MaterialDescription Describe( GameMount mount, MaterialParameters parameters, string name )
	{
		var description = new MaterialDescription { Name = name };
		var template = parameters.TemplateName;

		if ( parameters.Ref( "MultilayerSetup" ) is { } setup && MultilayerApproximation.Apply( mount, parameters, setup, description ) )
		{
			// Layered surfaces: the base layer stands in for the blend.
		}
		else if ( parameters.Ref( "HairProfile" ) is { } profile && parameters.Ref( "Strand_Gradient" ) is not null )
		{
			Hair( mount, parameters, profile, description );
		}
		else
		{
			Standard( parameters, description );
		}

		if ( template.Contains( "decal" ) )
		{
			description.Translucent = true;
			description.Opacity *= parameters.Float( "DiffuseAlpha" ) ?? 1;
		}
		else if ( template.Contains( "glass" ) )
		{
			description.Translucent = true;
			description.Opacity = parameters.IsSet( "Opacity" ) ? description.Opacity : GlassOpacity;
			description.RoughnessRange = new( 0.05f, 0.05f );
			description.MetalnessRange = default;
			description.Tint *= Tint( parameters, "TintColor" ) ?? Vector3.One;
		}
		else if ( template.StartsWith( "speedtree" ) || template.Contains( "foliage" ) )
		{
			description.AlphaTest = CutoutReference;
		}

		if ( template.Contains( "twosided" ) || template.Contains( "double_sided" ) ) description.TwoSided = true;
		if ( description.Translucent ) description.AlphaTest = 0;

		description.ColorSrgb = description.ColorMap is null || TextureConverter.NeedsShaderSrgbDecode( mount, description.ColorMap );
		description.EmissiveSrgb = description.EmissiveMap is null || TextureConverter.NeedsShaderSrgbDecode( mount, description.EmissiveMap );
		description.GradientSrgb = description.GradientPixels is not null || (description.GradientMap is not null && TextureConverter.NeedsShaderSrgbDecode( mount, description.GradientMap ));

		return description;
	}

	/// <summary>
	/// A Color, Vector3 or Vector4 parameter as a linear RGB multiplier.
	/// </summary>
	static Vector3? Tint( MaterialParameters parameters, string key )
	{
		if ( parameters.Color( key ) is { } color ) return color;
		if ( parameters.Vector( key ) is { } vector ) return new Vector3( vector.x, vector.y, vector.z );
		return null;
	}

	static void Standard( MaterialParameters parameters, MaterialDescription description )
	{
		description.ColorMap = parameters.Ref( ColorKeys );

		Vector3? tint = null;
		foreach ( var key in TintKeys )
			if ( (tint = Tint( parameters, key )) is not null ) break;

		description.Tint = tint ?? (description.ColorMap is null ? UntexturedGrey : Vector3.One);

		if ( parameters.Ref( "GradientMap" ) is { } gradient && description.ColorMap is not null )
		{
			description.GradientMode = 1;
			description.GradientMap = gradient;
			description.OpacityMap = parameters.Ref( "MaskTexture" );
		}

		description.NormalMap = parameters.Ref( NormalKeys );
		description.NormalStrength = parameters.Float( "NormalStrength" ) ?? 1;

		description.RoughnessMap = parameters.Ref( RoughnessKeys );
		description.RoughnessRange = description.RoughnessMap is not null
			? Range( parameters.Float( "RoughnessBias" ) ?? 0, parameters.Float( "RoughnessScale" ) ?? 1 )
			: Constant( parameters.Float( "Roughness" ) ?? DefaultRoughness );

		description.MetalnessMap = parameters.Ref( MetalnessKeys );
		description.MetalnessRange = description.MetalnessMap is not null
			? Range( parameters.Float( "MetalnessBias" ) ?? 0, parameters.Float( "MetalnessScale" ) ?? 1 )
			: Constant( parameters.Float( "Metalness" ) ?? 0 );

		if ( parameters.Ref( EmissiveKeys ) is { } emissive )
		{
			var color = Tint( parameters, "EmissiveColor" ) ?? Vector3.One;
			if ( color != Vector3.Zero )
			{
				description.EmissiveMap = emissive;
				description.Emission = color * EmissiveScale( parameters.Float( "EmissiveEV" ) ?? 0 );
			}
		}

		if ( parameters.IsSet( "AlphaThreshold" ) && parameters.Float( "AlphaThreshold" ) is > 0 and < 1 and var threshold )
			description.AlphaTest = threshold;

		if ( parameters.IsSet( "Opacity" ) && parameters.Float( "Opacity" ) is < 1 and var opacity )
		{
			description.Opacity = Math.Max( opacity, 0 );
			description.Translucent = true;
		}
	}

	/// <summary>
	/// Hair cards: color comes from the hair profile's gradients, looked up by the strand gradient and ID maps.
	/// </summary>
	static void Hair( GameMount mount, MaterialParameters parameters, RedResourceRef profile, MaterialDescription description )
	{
		var root = mount.OpenCr2w( profile )?.Root;

		description.ColorMap = parameters.Ref( "Strand_Gradient" );
		description.MaskMap = parameters.Ref( "Strand_ID" );
		description.OpacityMap = parameters.Ref( "Strand_Alpha" );
		description.RoughnessRange = Constant( HairRoughness );
		description.TwoSided = true;
		description.AlphaTest = parameters.Float( "AlphaCutoff" ) is > 0 and < 1 and var cutoff ? cutoff : CutoutReference;

		if ( root?.Type == "CHairProfile" )
		{
			description.GradientMode = 2;
			description.GradientPixels = HairGradient( root );
		}
		else
		{
			description.Tint = UntexturedGrey;
		}
	}

	/// <summary>
	/// Row 0: root-to-tip gradient. Row 1: strand ID gradient. sRGB RGBA8.
	/// </summary>
	static byte[] HairGradient( RedObject profile )
	{
		const int width = MaterialDescription.GradientWidth;
		var pixels = new byte[width * 2 * 4];
		FillGradient( profile.Objects( "gradientEntriesRootToTip" ), pixels.AsSpan( 0, width * 4 ) );
		FillGradient( profile.Objects( "gradientEntriesID" ), pixels.AsSpan( width * 4, width * 4 ) );
		return pixels;
	}

	static void FillGradient( IEnumerable<RedObject> entries, Span<byte> row )
	{
		var stops = entries
			.Select( e => (Position: e.Float( "value" ), Color: e.Object( "color" )) )
			.OrderBy( s => s.Position )
			.ToArray();

		var count = row.Length / 4;
		for ( var i = 0; i < count; i++ )
		{
			var t = i / (float)(count - 1);
			var color = stops.Length == 0 ? new Vector4( 255 ) : Sample( stops, t );
			row[i * 4 + 0] = (byte)color.x;
			row[i * 4 + 1] = (byte)color.y;
			row[i * 4 + 2] = (byte)color.z;
			row[i * 4 + 3] = 255;
		}
	}

	static Vector4 Sample( (float Position, RedObject Color)[] stops, float t )
	{
		static Vector4 Bytes( RedObject color ) => color is null
			? new Vector4( 0, 0, 0, 255 )
			: new Vector4( color.Integer( "Red" ), color.Integer( "Green" ), color.Integer( "Blue" ), color.Integer( "Alpha" ) );

		if ( t <= stops[0].Position ) return Bytes( stops[0].Color );

		for ( var i = 1; i < stops.Length; i++ )
		{
			if ( t > stops[i].Position ) continue;

			var span = stops[i].Position - stops[i - 1].Position;
			var f = span > 0 ? (t - stops[i - 1].Position) / span : 1;
			return Vector4.Lerp( Bytes( stops[i - 1].Color ), Bytes( stops[i].Color ), f );
		}

		return Bytes( stops[^1].Color );
	}

	/// <summary>
	/// value = map * scale + bias, as a lerp range.
	/// </summary>
	public static Vector2 Range( float bias, float scale ) => new( Math.Clamp( bias, 0, 1 ), Math.Clamp( bias + scale, 0, 1 ) );

	public static Vector2 Constant( float value ) => new( Math.Clamp( value, 0, 1 ), Math.Clamp( value, 0, 1 ) );

	/// <summary>
	/// Game emissives are in exposure values relative to the scene; s&amp;box has no matching exposure, so
	/// brighter EVs are clamped to stay readable instead of blowing out.
	/// </summary>
	static float EmissiveScale( float ev ) => Math.Min( MathF.Pow( 2, ev ), MaxEmissiveScale );
}
