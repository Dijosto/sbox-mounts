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
	/// <summary>
	/// The texture parameters no instance set: they are as the master has them.
	/// </summary>
	public HashSet<string> Inherited { get; } = new( StringComparer.OrdinalIgnoreCase );
	/// <summary>
	/// The texture the master's graph wires into each of its inputs, by the input's name.
	/// </summary>
	public Dictionary<string, UnrealMaterialGraph.Source> Graph { get; private set; } = [];
	/// <summary>
	/// The textures the master samples without naming them as parameters, each with the kind of sampler it is read through.
	/// </summary>
	public List<(string Texture, string Sampler)> Samples { get; private set; } = [];
	public Dictionary<string, float> Scalars { get; } = new( StringComparer.OrdinalIgnoreCase );
	public Dictionary<string, Color> Vectors { get; } = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>
	/// The switches the material's shader was built with: each a branch of its master's graph taken or left.
	/// </summary>
	public Dictionary<string, bool> Switches { get; } = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>
	/// Whether the master's opacity mask is a dithered fade, not a shape cut out of the surface.
	/// </summary>
	public bool DitheredMask { get; private set; }

	/// <summary>
	/// Whether parts of the surface are cut away where its opacity mask is low.
	/// </summary>
	/// <summary>
	/// Whether an instance itself asks to be cut out, whatever its master does with its own mask.
	/// </summary>
	public bool MaskedByInstance { get; private set; }

	public bool IsMasked => BlendMode == "BLEND_Masked" && (!DitheredMask || MaskedByInstance);
	public bool IsTranslucent => BlendMode is "BLEND_Translucent" or "BLEND_Additive" or "BLEND_Modulate" or "BLEND_AlphaComposite";
	public bool IsUnlit => ShadingModel == "MSM_Unlit";

	public float Scalar( string name, float fallback ) => Scalars.TryGetValue( name, out var value ) ? value : fallback;
	public Color Vector( string name, Color fallback ) => Vectors.TryGetValue( name, out var value ) ? value : fallback;

	/// <summary>
	/// Reads a material. The masters read along the way are kept in the dictionary given, by path:
	/// finding a master's own values means reading every function it is built from.
	/// </summary>
	public static UnrealMaterial Read( UnrealExport export, Dictionary<string, UnrealMaterial> masters = null )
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
				material.DitheredMask = properties.Bool( "DitherOpacityMask" );

				// What the instances leave unset is as the master's own parameters have it.
				UnrealMaterial defaults;
				lock ( masters ?? (masters = []) )
				{
					if ( !masters.TryGetValue( export.Path, out defaults ) )
					{
						defaults = new UnrealMaterial();
						ReadParameters( defaults, export.Package, [] );
						defaults.Graph = UnrealMaterialGraph.Trace( export );
						masters[export.Path] = defaults;
					}
				}
				foreach ( var (name, value) in defaults.Textures )
					if ( material.Textures.TryAdd( name, value ) ) material.Inherited.Add( name );
				material.Graph = defaults.Graph;
				material.Samples = defaults.Samples;
				foreach ( var (name, value) in defaults.Scalars ) material.Scalars.TryAdd( name, value );
				foreach ( var (name, value) in defaults.Vectors ) material.Vectors.TryAdd( name, value );
				foreach ( var (name, value) in defaults.Switches ) material.Switches.TryAdd( name, value );
				break;
			}

			if ( properties.Struct( "BasePropertyOverrides" ) is { } overrides )
			{
				if ( overrides.Has( "BlendMode" ) && material.BlendMode is null )
				{
					material.BlendMode = overrides.String( "BlendMode" );
					material.MaskedByInstance = material.BlendMode == "BLEND_Masked";
				}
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
			if ( properties.Struct( "StaticParameters" ) is { } statics )
				foreach ( var item in statics.Array( "StaticSwitchParameters" ) )
					if ( item is UnrealProperties value && value.Bool( "bOverride" ) ) material.Switches.TryAdd( ParameterName( value ), value.Bool( "Value" ) );
			export = export.Content.Resolve( properties.Object( "Parent" ) );
		}
		material.BlendMode ??= "BLEND_Opaque";
		material.ShadingModel ??= "MSM_DefaultLit";
		material.TwoSided = twoSided ?? false;
		material.OpacityClip = clip ?? 0.3333f;
		return material;
	}

	/// <summary>
	/// Gathers the parameters a package's material expressions declare, with the values they start at,
	/// from the package and from every material function it uses.
	/// </summary>
	static void ReadParameters( UnrealMaterial material, UnrealPackage package, HashSet<string> seen )
	{
		if ( package is null || !seen.Add( package.Name ) ) return;
		foreach ( var export in package.Exports )
		{
			string type = package.ClassName( export );
			if ( type is null || !type.StartsWith( "MaterialExpression" ) ) continue;
			if ( type == "MaterialExpressionTextureSample" && seen.Count == 1 )
			{
				try
				{
					var sample = new UnrealExport( package, export ).Properties();
					if ( sample.Object( "Texture" ) is { IsNull: false } sampled ) material.Samples.Add( (sampled.Path, sample.String( "SamplerType", "SAMPLERTYPE_Color" )) );
				}
				catch ( Exception )
				{
				}
				continue;
			}
			if ( !type.Contains( "Parameter" ) ) continue;
			UnrealProperties properties;
			try
			{
				properties = new UnrealExport( package, export ).Properties();
			}
			catch ( Exception )
			{
				continue;
			}
			if ( properties.String( "ParameterName" ) is not { } name ) continue;
			if ( type.Contains( "Texture" ) )
			{
				if ( properties.Object( "Texture" ) is { IsNull: false } texture ) material.Textures.TryAdd( name, texture.Path );
			}
			else if ( type is "MaterialExpressionStaticSwitchParameter" or "MaterialExpressionStaticBoolParameter" ) material.Switches.TryAdd( name, properties.Bool( "DefaultValue" ) );
			else if ( type == "MaterialExpressionScalarParameter" ) material.Scalars.TryAdd( name, properties.Float( "DefaultValue" ) );
			else if ( type == "MaterialExpressionVectorParameter" ) material.Vectors.TryAdd( name, properties.Get<Color>( "DefaultValue" ) );
		}

		for ( int i = 0; i < package.Imports.Length; i++ )
		{
			if ( package.Imports[i].ClassName == "MaterialFunction" ) ReadParameters( material, package.Content.Package( package.ObjectPackage( -i - 1 ) ), seen );
			if ( package.Imports[i].ClassName == "MaterialParameterCollection" ) ReadCollection( material, package.Content.Package( package.ObjectPackage( -i - 1 ) ) );
		}
	}

	/// <summary>
	/// Adds the values of a parameter collection: what a level's materials share, such as the colour of its grass.
	/// A material's own parameter of the same name stands.
	/// </summary>
	static void ReadCollection( UnrealMaterial material, UnrealPackage package )
	{
		if ( package is null ) return;
		foreach ( var export in package.Exports )
		{
			if ( package.ClassName( export ) != "MaterialParameterCollection" ) continue;
			UnrealProperties properties;
			try
			{
				properties = new UnrealExport( package, export ).Properties();
			}
			catch ( Exception )
			{
				continue;
			}
			foreach ( var entry in properties.Array( "ScalarParameters" ) )
				if ( entry is UnrealProperties scalar && scalar.String( "ParameterName" ) is { } name ) material.Scalars.TryAdd( name, scalar.Float( "DefaultValue" ) );
			foreach ( var entry in properties.Array( "VectorParameters" ) )
				if ( entry is UnrealProperties vector && vector.String( "ParameterName" ) is { } name ) material.Vectors.TryAdd( name, vector.Get<Color>( "DefaultValue" ) );
		}
	}

	static string ParameterName( UnrealProperties value ) => value.Struct( "ParameterInfo" )?.String( "Name" ) ?? value.String( "ParameterName" ) ?? "";
}
