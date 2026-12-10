using System;
using System.Collections.Generic;

namespace UnrealEngine4.Formats;

/// <summary>
/// Follows the wires of a master material's node graph from each of its inputs back to the texture
/// that feeds it: through arithmetic, switches, material attributes and the functions it calls.
/// </summary>
internal sealed class UnrealMaterialGraph
{
	/// <summary>
	/// The texture found for an input: the parameter that names it, if it is one an instance can set,
	/// the texture the master itself uses, and the channel read, or less than zero for all of them.
	/// </summary>
	internal readonly record struct Source( string Parameter, string Texture, int Channel );

	public static readonly string[] Inputs = ["BaseColor", "Normal", "Roughness", "Metallic", "AmbientOcclusion", "EmissiveColor", "Opacity", "OpacityMask"];

	// The outputs of the node that splits material attributes apart, in order.
	static readonly string[] BrokenOut = ["BaseColor", "Metallic", "Specular", "Roughness", "EmissiveColor", "Opacity", "OpacityMask", "Normal", "WorldPositionOffset", "WorldDisplacement", "TessellationMultiplier", "SubsurfaceColor", "ClearCoat", "ClearCoatRoughness", "AmbientOcclusion"];

	const int Deepest = 64;

	// A function being looked into: the call that led in, and where that call sits.
	sealed record Frame( UnrealPackage Package, UnrealProperties Call, Frame Outer );

	readonly Dictionary<UnrealPackage, Dictionary<string, UnrealPackage.Export>> named = [];
	readonly Dictionary<UnrealPackage.Export, UnrealProperties> read = [];

	/// <summary>
	/// The texture behind each input of a master material that has one.
	/// </summary>
	public static Dictionary<string, Source> Trace( UnrealExport material )
	{
		var graph = new UnrealMaterialGraph();
		var found = new Dictionary<string, Source>();
		var properties = material.Properties();
		foreach ( var input in Inputs )
		{
			Source? source = null;
			try
			{
				if ( properties.Get( input ) is UnrealExpressionInput { IsConnected: true } wire ) source = graph.Follow( material.Package, wire, input, null, 0 );
				else if ( properties.Get( "MaterialAttributes" ) is UnrealExpressionInput { IsConnected: true } attributes ) source = graph.Follow( material.Package, attributes, input, null, 0 );
			}
			catch ( Exception )
			{
				// A node that can't be read ends the search for this input.
			}
			if ( source is { } known ) found[input] = known;
		}
		return found;
	}

	UnrealPackage.Export Expression( UnrealPackage package, string name )
	{
		if ( !named.TryGetValue( package, out var exports ) )
		{
			named[package] = exports = new Dictionary<string, UnrealPackage.Export>( StringComparer.OrdinalIgnoreCase );
			foreach ( var export in package.Exports ) exports.TryAdd( export.Name, export );
		}
		return exports.GetValueOrDefault( name );
	}

	UnrealProperties Properties( UnrealPackage package, UnrealPackage.Export export )
	{
		if ( !read.TryGetValue( export, out var properties ) ) read[export] = properties = new UnrealExport( package, export ).Properties();
		return properties;
	}

	Source? Follow( UnrealPackage package, UnrealExpressionInput wire, string attribute, Frame frame, int depth )
	{
		if ( depth > Deepest || !wire.IsConnected || Expression( package, wire.Expression ) is not { } export ) return null;
		var properties = Properties( package, export );
		string type = package.ClassName( export ) ?? "";
		if ( type.StartsWith( "MaterialExpression" ) ) type = type["MaterialExpression".Length..];

		// The channel the wire keeps, if it keeps one.
		int channel = wire.Mask == 0 ? -1 : wire.MaskR != 0 ? 0 : wire.MaskG != 0 ? 1 : wire.MaskB != 0 ? 2 : 3;
		Source? source = null;
		Source? Along( string name, string wanted = null ) => properties.Get( name ) is UnrealExpressionInput next ? Follow( package, next, wanted ?? attribute, frame, depth + 1 ) : null;

		if ( type.StartsWith( "TextureSample" ) )
		{
			// A sample gives its colour, then each channel on an output of its own.
			if ( channel < 0 && wire.OutputIndex is >= 1 and <= 4 ) channel = wire.OutputIndex - 1;
			string parameter = type.Contains( "Parameter" ) ? properties.String( "ParameterName" ) : null;
			string texture = properties.Object( "Texture" ).Path;
			if ( Along( "TextureObject" ) is { } given ) (parameter, texture) = (given.Parameter, given.Texture);
			if ( texture is not null || parameter is not null ) source = new Source( parameter, texture, -1 );
		}
		else if ( type.StartsWith( "TextureObject" ) )
		{
			source = new Source( type.Contains( "Parameter" ) ? properties.String( "ParameterName" ) : null, properties.Object( "Texture" ).Path, -1 );
		}
		else if ( type == "MaterialFunctionCall" )
		{
			var outputs = properties.Array( "FunctionOutputs" );
			if ( package.Content.Resolve( properties.Object( "MaterialFunction" ) ) is { } function && outputs.Length > 0 )
			{
				var output = outputs[Math.Clamp( wire.OutputIndex, 0, outputs.Length - 1 )] as UnrealProperties;
				var id = output?.Get<Guid>( "ExpressionOutputId" ) ?? default;
				foreach ( var inner in function.Package.Exports )
				{
					if ( function.Package.ClassName( inner ) != "MaterialExpressionFunctionOutput" ) continue;
					var result = Properties( function.Package, inner );
					if ( result.Get<Guid>( "Id" ) != id || result.Get( "A" ) is not UnrealExpressionInput from ) continue;
					source = Follow( function.Package, from, attribute, new Frame( package, properties, frame ), depth + 1 );
					break;
				}
			}
		}
		else if ( type == "FunctionInput" )
		{
			// What the caller wired into this input, or else what the function previews it with.
			if ( frame is not null )
			{
				var id = properties.Get<Guid>( "Id" );
				foreach ( UnrealProperties given in frame.Call.Array( "FunctionInputs" ) )
				{
					if ( given.Get<Guid>( "ExpressionInputId" ) != id || given.Get( "Input" ) is not UnrealExpressionInput from ) continue;
					source = Follow( frame.Package, from, attribute, frame.Outer, depth + 1 );
					break;
				}
			}
			source ??= Along( "Preview" );
		}
		else if ( type == "MakeMaterialAttributes" ) source = Along( attribute );
		else if ( type == "BreakMaterialAttributes" )
		{
			string wanted = wire.OutputIndex >= 0 && wire.OutputIndex < BrokenOut.Length ? BrokenOut[wire.OutputIndex] : attribute;
			source = Along( "MaterialAttributes", wanted ) ?? Along( "Struct", wanted );
		}
		else if ( type == "BlendMaterialAttributes" ) source = Along( "A" ) ?? Along( "B" );
		else if ( type.StartsWith( "StaticSwitch" ) )
		{
			bool on = properties.Bool( "DefaultValue" );
			source = Along( on ? "A" : "B" ) ?? Along( on ? "B" : "A" );
		}
		else if ( type == "ComponentMask" )
		{
			source = Along( "Input" );
			int kept = properties.Bool( "R" ) ? 0 : properties.Bool( "G" ) ? 1 : properties.Bool( "B" ) ? 2 : properties.Bool( "A" ) ? 3 : -1;
			if ( source is { Channel: < 0 } whole && kept >= 0 ) source = whole with { Channel = kept };
		}
		else
		{
			// Any other node passes on what its inputs carry: the first that leads to a texture.
			foreach ( var name in properties.Names )
			{
				if ( properties.Get( name ) is not UnrealExpressionInput next || !next.IsConnected ) continue;
				source = Follow( package, next, attribute, frame, depth + 1 );
				if ( source is not null ) break;
			}
		}

		if ( source is { Channel: < 0 } all && channel >= 0 ) source = all with { Channel = channel };
		return source;
	}
}
