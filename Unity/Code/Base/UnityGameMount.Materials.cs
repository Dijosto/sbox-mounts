using Sandbox;
using Sandbox.Mounting;
using System;
using System.Collections.Generic;
using Unity.Formats;

namespace Unity.Base;

public abstract partial class UnityGameMount
{
	const string UnlitShader = "shaders/unity/unlit.shader";

	// The names shaders give their main texture and tint, most common first.
	static readonly string[] colorTextures = ["_MainTex", "_BaseMap", "_Main_Texture", "_MainTexture", "_BaseTex", "_Texture2D"];
	static readonly string[] tints = ["_Color", "_BaseColor", "_TintColor"];

	readonly Dictionary<UnityAsset, Material> materials = [];
	readonly Dictionary<UnityAsset, string> shaderNames = [];
	readonly Dictionary<(UnityAsset Texture, bool Additive, Color Tint), Material> spriteMaterials = [];

	/// <summary>
	/// The material an object describes. Loaded once, however many models use it.
	/// </summary>
	internal Material LoadMaterial( UnityAsset asset, string name = null )
	{
		if ( asset.ClassId != ClassId.Material ) return Material.Load( "materials/default.vmat" );
		lock ( materials )
		{
			if ( materials.TryGetValue( asset, out var loaded ) ) return loaded;
		}

		var material = CreateMaterial( asset, name ?? $"unity/{asset.Key}" );
		lock ( materials )
		{
			if ( materials.TryGetValue( asset, out var loaded ) ) return loaded;
			return materials[asset] = material;
		}
	}

	Material CreateMaterial( UnityAsset asset, string name )
	{
		var data = asset.Read();
		var properties = data.Struct( "m_SavedProperties" );
		var floats = new Dictionary<string, float>();
		foreach ( UnityStruct entry in properties.Array( "m_Floats" ) ) floats[entry.String( "first" )] = entry.Float( "second" );

		var material = Material.Create( name, UnlitShader );

		// Without a texture of a known name, the first one the material sets stands in.
		UnityStruct colorTexture = null;
		int rank = int.MaxValue;
		foreach ( UnityStruct entry in properties.Array( "m_TexEnvs" ) )
		{
			var slot = entry.Struct( "second" );
			if ( slot.Pointer( "m_Texture" ).IsNull ) continue;
			int index = Array.IndexOf( colorTextures, entry.String( "first" ) );
			if ( index < 0 ) index = colorTextures.Length;
			if ( index >= rank ) continue;
			rank = index;
			colorTexture = slot;
		}
		if ( colorTexture is not null )
		{
			if ( LoadTexture( asset.Resolve( colorTexture.Pointer( "m_Texture" ) ) ) is { } texture ) material.Set( "g_tColor", texture );
			var scale = colorTexture.Struct( "m_Scale" );
			var offset = colorTexture.Struct( "m_Offset" );
			// Textures are turned upright, so their V axis runs the other way.
			material.Set( "g_vTexCoordScale", new Vector2( scale.Float( "x" ), scale.Float( "y" ) ) );
			material.Set( "g_vTexCoordOffset", new Vector2( offset.Float( "x" ), 1 - scale.Float( "y" ) - offset.Float( "y" ) ) );
		}

		var tint = Color.White;
		foreach ( UnityStruct entry in properties.Array( "m_Colors" ) )
		{
			if ( Array.IndexOf( tints, entry.String( "first" ) ) < 0 ) continue;
			var color = entry.Struct( "second" );
			tint = new Color( color.Float( "r" ), color.Float( "g" ), color.Float( "b" ), color.Float( "a" ) );
			break;
		}
		material.Set( "g_vColorTint", new Vector3( tint.r, tint.g, tint.b ) );
		material.Set( "g_flTintOpacity", tint.a );

		var shader = ShaderName( asset.Resolve( data.Pointer( "m_Shader" ) ) );
		int queue = data.Int( "m_CustomRenderQueue" );
		bool additive = floats.GetValueOrDefault( "_Blend" ) == 2 || floats.GetValueOrDefault( "_DstBlend" ) == 1
			|| IsAdditive( shader );
		bool translucent = additive || floats.GetValueOrDefault( "_Surface" ) == 1 || floats.GetValueOrDefault( "_DstBlend" ) > 1 || queue >= 3000
			|| shader.Contains( "Transparent", StringComparison.OrdinalIgnoreCase ) || shader.Contains( "Particle", StringComparison.OrdinalIgnoreCase )
			|| shader.Contains( "AlphaBlend", StringComparison.OrdinalIgnoreCase );
		bool masked = !translucent && (floats.GetValueOrDefault( "_AlphaClip" ) == 1 || queue is >= 2450 and < 3000);

		material.SetFeature( "F_TRANSLUCENT", translucent ? 1 : 0 );
		material.SetFeature( "F_UNITY_ADDITIVE", additive ? 1 : 0 );
		material.SetFeature( "F_RENDER_BACKFACES", translucent || (floats.TryGetValue( "_Cull", out float cull ) && cull == 0) ? 1 : 0 );
		material.Set( "g_flAlphaRef", masked ? floats.GetValueOrDefault( "_Cutoff", 0.5f ) : -1f );
		return material;
	}

	/// <summary>
	/// A material drawing a sprite's texture, tinted and blended the way its renderer asks.
	/// </summary>
	internal Material LoadSpriteMaterial( UnityAsset texture, UnityAsset renderMaterial, Color tint )
	{
		bool additive = renderMaterial.ClassId == ClassId.Material && IsAdditive( ShaderName( renderMaterial.Resolve( renderMaterial.Read().Pointer( "m_Shader" ) ) ) );
		var key = (texture, additive, tint);
		lock ( spriteMaterials )
		{
			if ( spriteMaterials.TryGetValue( key, out var loaded ) ) return loaded;

			var material = Material.Create( $"unity/sprite/{texture.Key}/{spriteMaterials.Count}", UnlitShader );
			if ( LoadTexture( texture ) is { } image ) material.Set( "g_tColor", image );
			material.Set( "g_vTexCoordScale", Vector2.One );
			material.Set( "g_vTexCoordOffset", Vector2.Zero );
			material.Set( "g_vColorTint", new Vector3( tint.r, tint.g, tint.b ) );
			material.Set( "g_flTintOpacity", tint.a );
			material.SetFeature( "F_TRANSLUCENT", 1 );
			material.SetFeature( "F_UNITY_ADDITIVE", additive ? 1 : 0 );
			material.SetFeature( "F_RENDER_BACKFACES", 1 );
			material.Set( "g_flAlphaRef", -1f );
			return spriteMaterials[key] = material;
		}
	}

	static bool IsAdditive( string shader ) =>
		shader.Contains( "Additive", StringComparison.OrdinalIgnoreCase ) || shader.Contains( "Addictive", StringComparison.OrdinalIgnoreCase );

	string ShaderName( UnityAsset shader )
	{
		if ( shader.ClassId != ClassId.Shader ) return "";
		lock ( shaderNames )
		{
			if ( shaderNames.TryGetValue( shader, out var name ) ) return name;
		}
		var parsed = shader.Read().Struct( "m_ParsedForm" )?.String( "m_Name" ) ?? "";
		lock ( shaderNames ) return shaderNames[shader] = parsed;
	}

	sealed class MaterialLoader( UnityAsset asset ) : ResourceLoader<UnityGameMount>
	{
		protected override object Load() => Host.LoadMaterial( asset, Path );
	}
}
