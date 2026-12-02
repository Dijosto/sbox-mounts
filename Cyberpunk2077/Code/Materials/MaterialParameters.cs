using Cyberpunk2077.Red;
using System.Collections.Concurrent;

namespace Cyberpunk2077;

/// <summary>
/// The parameters of a material after following its <c>baseMaterial</c> chain (.mi → .mi → .mt/.remt).
/// Values set by instances override those of their bases; the template's parameter defaults come last.
/// </summary>
internal sealed class MaterialParameters
{
	const int MaxChainDepth = 32;

	/// <summary>
	/// Resolved resources by depot hash. Materials share long chains (hair profiles, decal libraries), so each
	/// link is parsed once. Game data doesn't change while mounted, so entries never go stale.
	/// </summary>
	static readonly ConcurrentDictionary<ulong, MaterialParameters> Resolved = new();

	static readonly MaterialParameters Empty = new( null, new( StringComparer.OrdinalIgnoreCase ), new( StringComparer.OrdinalIgnoreCase ) );

	/// <summary>
	/// The depot path of the material template at the end of the chain, lowercase. Null when the chain is broken.
	/// </summary>
	public string Template { get; }

	readonly Dictionary<string, object> _instanceValues;
	readonly Dictionary<string, object> _templateDefaults;

	MaterialParameters( string template, Dictionary<string, object> instanceValues, Dictionary<string, object> templateDefaults )
	{
		Template = template;
		_instanceValues = instanceValues;
		_templateDefaults = templateDefaults;
	}

	/// <summary>
	/// The template's file name without extension, e.g. "metal_base". Empty when unknown.
	/// </summary>
	public string TemplateName => Template is null ? "" : System.IO.Path.GetFileNameWithoutExtension( Template.Replace( '\\', '/' ) );

	/// <summary>
	/// A parameter's value: set by an instance in the chain, else the template's default.
	/// </summary>
	public object this[string key] => _instanceValues.TryGetValue( key, out var value ) ? value : _templateDefaults.GetValueOrDefault( key );

	/// <summary>
	/// Whether an instance in the chain sets the parameter, rather than it being the template's default.
	/// </summary>
	public bool IsSet( string key ) => _instanceValues.ContainsKey( key );

	/// <summary>
	/// These parameters without the resources the game doesn't ship. Materials name maps that aren't there, hundreds of
	/// proxies an emissive mask: taken at their word they'd be drawn with a blank white map, glowing all over. A
	/// parameter naming one reads as the template's default instead. It still counts as set: the material chose a map
	/// for it, only one that isn't there.
	/// </summary>
	public MaterialParameters Shipped( GameMount mount )
	{
		var defaults = Shipped( mount, _templateDefaults, null );
		var values = Shipped( mount, _instanceValues, defaults );
		return values == _instanceValues && defaults == _templateDefaults ? this : new MaterialParameters( Template, values, defaults );
	}

	/// <summary>
	/// The values with each resource that isn't shipped replaced by its <paramref name="fallback"/>, or without
	/// fallbacks, left out. The same dictionary when there are none.
	/// </summary>
	static Dictionary<string, object> Shipped( GameMount mount, Dictionary<string, object> values, Dictionary<string, object> fallback )
	{
		Dictionary<string, object> shipped = null;
		foreach ( var (key, value) in values )
		{
			if ( value is not RedResourceRef { IsEmpty: false } resource || mount.Exists( resource ) ) continue;

			shipped ??= new( values, StringComparer.OrdinalIgnoreCase );
			if ( fallback is null ) shipped.Remove( key );
			else shipped[key] = fallback.GetValueOrDefault( key );
		}

		return shipped ?? values;
	}

	public RedResourceRef Ref( params string[] keys )
	{
		foreach ( var key in keys )
			if ( this[key] is RedResourceRef { IsEmpty: false } texture ) return texture;

		return null;
	}

	public float? Float( string key ) => this[key] switch
	{
		float value => value,
		double value => (float)value,
		_ => null,
	};

	/// <summary>
	/// A Color parameter, converted from the stored sRGB bytes to linear.
	/// </summary>
	public Vector3? Color( string key ) => this[key] switch
	{
		RedObject { Type: "Color" } color => RedColor.ToLinear( color ),
		Vector3 value => value,
		_ => null,
	};

	public Vector4? Vector( string key ) => this[key] is RedObject { Type: "Vector4" or "Vector3" } vector
		? new Vector4( vector.Float( "X" ), vector.Float( "Y" ), vector.Float( "Z" ), vector.Float( "W" ) )
		: null;

	/// <summary>
	/// Parameters of a material resource (.mi, .mt or .remt) and everything it inherits.
	/// </summary>
	public static MaterialParameters Resolve( GameMount mount, RedResourceRef resource ) => Resolve( mount, resource, 0 );

	/// <summary>
	/// Parameters of a material instance that isn't a resource of its own, such as one embedded in a mesh.
	/// </summary>
	public static MaterialParameters Resolve( GameMount mount, RedObject material ) => Resolve( mount, material, null, 0 );

	public static void ClearCache() => Resolved.Clear();

	static MaterialParameters Resolve( GameMount mount, RedResourceRef resource, int depth )
	{
		if ( resource is null || resource.IsEmpty ) return Empty;
		if ( Resolved.TryGetValue( resource.Hash, out var cached ) ) return cached;

		var root = mount.OpenCr2w( resource )?.Root;
		var resolved = root is null ? Empty : Resolve( mount, root, resource, depth );
		return Resolved.GetOrAdd( resource.Hash, resolved );
	}

	static MaterialParameters Resolve( GameMount mount, RedObject material, RedResourceRef resource, int depth )
	{
		if ( depth > MaxChainDepth ) throw new InvalidDataException( $"Material chain through {resource} is too deep or circular." );

		if ( material.Type == "CMaterialInstance" )
		{
			var parent = Resolve( mount, material.Ref( "baseMaterial" ), depth + 1 );
			var values = new Dictionary<string, object>( parent._instanceValues, StringComparer.OrdinalIgnoreCase );

			foreach ( var pair in material.Objects( "values" ) )
			{
				if ( pair.String( "key" ) is { Length: > 0 } key && pair["value"] is RedVariant variant )
					values[key] = variant.Value;
			}

			return new MaterialParameters( parent.Template, values, parent._templateDefaults );
		}

		// CMaterialTemplate (.mt, .remt) and other material definitions: parameter defaults per render stage.
		var defaults = new Dictionary<string, object>( StringComparer.OrdinalIgnoreCase );
		foreach ( var stage in material.Array( "parameters" ) )
		{
			if ( stage is not IReadOnlyList<object> parameters ) continue;

			foreach ( var parameter in parameters.OfType<RedObject>() )
			{
				if ( parameter.String( "parameterName" ) is not { Length: > 0 } name || defaults.ContainsKey( name ) ) continue;
				if ( DefaultValue( parameter ) is { } value ) defaults[name] = value;
			}
		}

		return new MaterialParameters( resource?.Path?.ToLowerInvariant(), new( StringComparer.OrdinalIgnoreCase ), defaults );
	}

	/// <summary>
	/// A template parameter's default. A Color's channels are each omitted when 0, so an EmissiveColor without any is
	/// black: emissive templates (metal_base_proxy) leave it that way, and an emissive mask alone doesn't glow until an
	/// instance colours it. Other colours left out keep falling back to whatever their mapping assumes.
	/// </summary>
	static object DefaultValue( RedObject parameter ) => parameter.Type switch
	{
		"CMaterialParameterTexture" or "CMaterialParameterTextureArray" or "CMaterialParameterDynamicTexture" => parameter.Ref( "texture" ),
		"CMaterialParameterColor" => (object)parameter.Object( "color" ) ?? (parameter.String( "parameterName" ) == "EmissiveColor" ? Vector3.Zero : null),
		"CMaterialParameterVector" => parameter.Object( "vector" ),
		"CMaterialParameterScalar" => parameter.Float( "scalar" ),
		"CMaterialParameterMultilayerSetup" => parameter.Ref( "setup" ),
		"CMaterialParameterMultilayerMask" => parameter.Ref( "mask" ),
		"CMaterialParameterHairParameters" => parameter.Ref( "hairProfile" ),
		_ => null,
	};
}

/// <summary>
/// RED <c>Color</c> structs: 8-bit sRGB channels, each omitted when 0.
/// </summary>
internal static class RedColor
{
	public static Vector3 ToLinear( RedObject color ) => new(
		ToLinear( color.Integer( "Red" ) ),
		ToLinear( color.Integer( "Green" ) ),
		ToLinear( color.Integer( "Blue" ) ) );

	public static float ToLinear( long channel )
	{
		var c = Math.Clamp( channel, 0, 255 ) / 255f;
		return c <= 0.04045f ? c / 12.92f : MathF.Pow( (c + 0.055f) / 1.055f, 2.4f );
	}
}
