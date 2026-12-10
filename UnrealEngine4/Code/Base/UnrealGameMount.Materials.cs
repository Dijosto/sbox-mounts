using Sandbox;
using Sandbox.Mounting;
using System;
using System.Collections.Generic;
using UnrealEngine4.Formats;

namespace UnrealEngine4.Base;

public abstract partial class UnrealGameMount
{
	const string SurfaceShader = "shaders/ue4/surface.shader";

	readonly Dictionary<string, Material> materials = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>
	/// The material at an object path. Made once, however many meshes use it.
	/// </summary>
	internal Material LoadMaterial( string path )
	{
		if ( path is null ) return null;
		lock ( materials )
		{
			if ( materials.TryGetValue( path, out var loaded ) ) return loaded;
		}

		Material material = null;
		if ( Content.Find( path ) is { } export ) material = CreateMaterial( UnrealMaterial.Read( export ), $"{ResourcePath( path )}.vmat" );
		lock ( materials )
		{
			if ( materials.TryGetValue( path, out var loaded ) ) return loaded;
			return materials[path] = material;
		}
	}

	/// <summary>
	/// Which of a material's texture parameters feeds each input of a surface, and from which channel.
	/// </summary>
	protected sealed class SurfaceInputs
	{
		public string Color, Normal, Emission;
		public (string Texture, int Channel) Roughness, Metalness, Occlusion, Opacity;
	}

	/// <summary>
	/// Picks a material's surface inputs by the names its master gives its parameters. A game whose
	/// masters name or pack theirs another way overrides this.
	/// </summary>
	private protected virtual SurfaceInputs FindInputs( UnrealMaterial material )
	{
		var inputs = new SurfaceInputs
		{
			Color = First( material, "Diffuse Map", "Albedo", "Color map", "Color01", "Albedo - Map", "Color Map", "Diffuse", "Color", "BaseColor", "Base Color", "Texture", "Tips - Albedo Texture" ),
			Normal = First( material, "Normal Map", "Normal", "Normal01", "Normal_Map", "Normals - Map", "Normal Map - Texture", "NormalMap", "Normal_01" ),
			Emission = First( material, "Emissive Map", "Emissive" )
		};

		// Packed maps are named for their channels in order: ORM is occlusion, roughness, metalness.
		foreach ( var packed in new[] { "ORM", "ORM01", "ARME Map", "RMSE_Map" } )
		{
			if ( !material.Textures.ContainsKey( packed ) ) continue;
			string letters = packed.Split( ' ', '_' )[0].TrimEnd( '0', '1' );
			for ( int channel = 0; channel < letters.Length; channel++ )
			{
				switch ( letters[channel] )
				{
					case 'O' or 'A': inputs.Occlusion = (packed, channel); break;
					case 'R': inputs.Roughness = (packed, channel); break;
					case 'M': inputs.Metalness = (packed, channel); break;
				}
			}
			break;
		}

		if ( inputs.Roughness.Texture is null && First( material, "Roughness Map", "Roughness", "Roughness - Map" ) is { } roughness ) inputs.Roughness = (roughness, 0);
		if ( inputs.Metalness.Texture is null && First( material, "Metal Map", "Metallic", "Metallic - Map" ) is { } metalness ) inputs.Metalness = (metalness, 0);
		if ( First( material, "OpacityMask", "Opacity Mask", "Alpha" ) is { } opacity ) inputs.Opacity = (opacity, 0);
		else if ( inputs.Color is not null && (material.IsMasked || material.IsTranslucent) ) inputs.Opacity = (inputs.Color, 3);
		return inputs;
	}

	static string First( UnrealMaterial material, params string[] names )
	{
		foreach ( var name in names )
			if ( material.Textures.ContainsKey( name ) ) return name;
		return null;
	}

	Material CreateMaterial( UnrealMaterial source, string name )
	{
		var material = Material.Create( name, SurfaceShader );
		var inputs = FindInputs( source );
		material.SetFeature( "F_ALPHA_TEST", source.IsMasked ? 1 : 0 );
		material.SetFeature( "F_TRANSLUCENT", source.IsTranslucent ? 1 : 0 );
		material.SetFeature( "F_RENDER_BACKFACES", source.TwoSided ? 1 : 0 );
		material.Set( "g_flAlphaReference", source.OpacityClip );
		material.Set( "g_flUnlit", source.IsUnlit ? 1f : 0f );

		Bind( material, source, "Color", inputs.Color, 0 );
		Bind( material, source, "Normal", inputs.Normal, 0 );
		Bind( material, source, "Emission", inputs.Emission, 0 );
		Bind( material, source, "Roughness", inputs.Roughness.Texture, inputs.Roughness.Channel );
		Bind( material, source, "Metalness", inputs.Metalness.Texture, inputs.Metalness.Channel );
		Bind( material, source, "Occlusion", inputs.Occlusion.Texture, inputs.Occlusion.Channel );
		Bind( material, source, "Opacity", inputs.Opacity.Texture, inputs.Opacity.Channel );
		return material;
	}

	/// <summary>
	/// Gives one input of the surface shader its texture, saying which channel to read and whether
	/// the texture holds sRGB. An input left without a texture keeps the shader's default.
	/// </summary>
	void Bind( Material material, UnrealMaterial source, string input, string parameter, int channel )
	{
		if ( parameter is null || !source.Textures.TryGetValue( parameter, out var path ) || LoadTexture( path ) is not { } texture ) return;
		material.Set( $"g_t{input}Texture", texture );
		// The use: 1 marks a texture bound, 2 one holding sRGB.
		material.Set( $"g_v{input}Use", new Vector2( IsSrgb( path ) ? 2 : 1, channel ) );
	}

	sealed class MaterialLoader( string source ) : ResourceLoader<UnrealGameMount>
	{
		protected override object Load() => Host.LoadMaterial( source );
	}
}
