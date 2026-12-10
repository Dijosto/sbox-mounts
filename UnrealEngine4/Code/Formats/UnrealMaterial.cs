using System;
using System.Collections.Generic;

namespace UnrealEngine4.Formats;

/// <summary>
/// A material as its master sees it: the master's name and how it blends, with every parameter
/// the chain of instances above it sets, the nearest instance winning.
/// </summary>
internal sealed class UnrealMaterial
{
	/// <summary>
	/// The root material's name, such as M_Standard.
	/// </summary>
	public string Master { get; private set; }

	/// <summary>
	/// Unreal's blend mode, such as BLEND_Masked.
	/// </summary>
	public string BlendMode { get; private set; }

	/// <summary>
	/// Unreal's shading model, such as MSM_DefaultLit.
	/// </summary>
	public string ShadingModel { get; private set; }
	public bool TwoSided { get; private set; }
	public float OpacityClip { get; private set; } = 0.3333f;

	/// <summary>
	/// Texture parameters, as the paths of the textures they name.
	/// </summary>
	public Dictionary<string, string> Textures { get; } = new( StringComparer.OrdinalIgnoreCase );
	public Dictionary<string, float> Scalars { get; } = new( StringComparer.OrdinalIgnoreCase );
	public Dictionary<string, Color> Vectors { get; } = new( StringComparer.OrdinalIgnoreCase );

	public bool IsMasked => BlendMode == "BLEND_Masked";
	public bool IsTranslucent => BlendMode is "BLEND_Translucent" or "BLEND_Additive" or "BLEND_Modulate" or "BLEND_AlphaComposite";
	public bool IsUnlit => ShadingModel == "MSM_Unlit";

	public float Scalar( string name, float fallback ) => Scalars.TryGetValue( name, out var value ) ? value : fallback;
	public Color Vector( string name, Color fallback ) => Vectors.TryGetValue( name, out var value ) ? value : fallback;

	public static UnrealMaterial Read( UnrealExport export )
	{
		var material = new UnrealMaterial();
		bool? twoSided = null;
		float? clip = null;
		for ( int depth = 0; export is not null && depth < 16; depth++ )
		{
			var properties = export.Properties();
			if ( export.Class == "Material" )
			{
				material.Master = export.Name;
				material.BlendMode ??= properties.String( "BlendMode", "BLEND_Opaque" );
				material.ShadingModel ??= properties.String( "ShadingModel", "MSM_DefaultLit" );
				twoSided ??= properties.Bool( "TwoSided" );
				clip ??= properties.Float( "OpacityMaskClipValue", 0.3333f );
				break;
			}

			if ( properties.Struct( "BasePropertyOverrides" ) is { } overrides )
			{
				if ( overrides.Has( "BlendMode" ) ) material.BlendMode ??= overrides.String( "BlendMode" );
				if ( overrides.Has( "ShadingModel" ) ) material.ShadingModel ??= overrides.String( "ShadingModel" );
				if ( overrides.Has( "TwoSided" ) ) twoSided ??= overrides.Bool( "TwoSided" );
				if ( overrides.Has( "OpacityMaskClipValue" ) ) clip ??= overrides.Float( "OpacityMaskClipValue" );
			}
			foreach ( UnrealProperties value in properties.Array( "TextureParameterValues" ) )
				if ( value.Object( "ParameterValue" ) is { IsNull: false } texture ) material.Textures.TryAdd( ParameterName( value ), texture.Path );
			foreach ( UnrealProperties value in properties.Array( "ScalarParameterValues" ) )
				material.Scalars.TryAdd( ParameterName( value ), value.Float( "ParameterValue" ) );
			foreach ( UnrealProperties value in properties.Array( "VectorParameterValues" ) )
				material.Vectors.TryAdd( ParameterName( value ), value.Get<Color>( "ParameterValue" ) );
			export = export.Content.Resolve( properties.Object( "Parent" ) );
		}
		material.BlendMode ??= "BLEND_Opaque";
		material.ShadingModel ??= "MSM_DefaultLit";
		material.TwoSided = twoSided ?? false;
		material.OpacityClip = clip ?? 0.3333f;
		return material;
	}

	static string ParameterName( UnrealProperties value ) => value.Struct( "ParameterInfo" )?.String( "Name" ) ?? value.String( "ParameterName" ) ?? "";
}
