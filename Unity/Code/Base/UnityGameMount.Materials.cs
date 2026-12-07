using Sandbox;
using Sandbox.Mounting;
using System;
using System.Collections.Generic;
using Unity.Formats;

namespace Unity.Base;

public abstract partial class UnityGameMount
{
	const string UnlitShader = "shaders/unity/unlit.shader";

	// Shaders for what Unity's draw with no picture of their own: a beam of light, and a pattern that flows.
	const string BeamShader = "shaders/unity/beam.shader", FlowShader = "shaders/unity/flow.shader";

	// The names shaders give their main texture and tint, most common first.
	static readonly string[] colorTextures = ["_MainTex", "_BaseMap", "_Main_Texture", "_MainTexture", "_BaseTex", "_Texture2D"];
	static readonly string[] tints = ["_Color", "_BaseColor", "_TintColor"];

	readonly Dictionary<UnityAsset, Material> materials = [];
	readonly Dictionary<UnityAsset, ShaderState> shaderStates = [];
	readonly HashSet<UnityAsset> overlays = [];

	/// <summary>
	/// What a shader's first pass says of how it draws. A setting can be left to a property of the material.
	/// </summary>
	readonly record struct ShaderState( string Name, Setting SourceBlend, Setting TargetBlend, Setting DepthWrite, Setting Cull )
	{
		public static readonly ShaderState Unknown = new( "", new( 1, null ), new( 0, null ), new( 1, null ), new( 2, null ) );
	}

	readonly record struct Setting( float Value, string Property )
	{
		public float Of( Dictionary<string, float> floats ) => Property is not null && floats.TryGetValue( Property, out float value ) ? value : Value;

		public static Setting Read( UnityStruct state, string name, float fallback )
		{
			var setting = state?.Struct( name );
			if ( setting is null ) return new( fallback, null );
			var property = setting.String( "name" );
			return new( setting.Float( "val" ), property is { Length: > 0 } && property[0] == '_' ? property : null );
		}
	}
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

	readonly Dictionary<UnityAsset, Material> paintedMaterials = [];
	readonly Dictionary<(Material, string), Material> changedMaterials = [];

	/// <summary>
	/// A copy of a material that one of the game's scripts changes as it plays: its picture slides across it,
	/// or its colour moves between two. A script that colours a sprite sets its colour outright.
	/// </summary>
	internal Material ChangeMaterial( Material material, MaterialChange change )
	{
		var key = (material, change.Key);
		lock ( changedMaterials )
		{
			if ( changedMaterials.TryGetValue( key, out var made ) ) return made;
		}

		var copy = material.CreateCopy( $"{material.Name}/changed{changedMaterials.Count}" );
		if ( change.Scroll != default ) copy.Set( "g_vTexCoordScrollSpeed", change.Scroll );
		if ( change.Pulses )
		{
			copy.SetFeature( "F_UNITY_PULSE", 1 );
			copy.Set( "g_vColorTint", Vector3.One );
			copy.Set( "g_flTintOpacity", 1f );
			copy.Set( "g_vPulseFrom", new Vector4( change.First.r, change.First.g, change.First.b, change.First.a ) );
			copy.Set( "g_vPulseTo", new Vector4( change.Last.r, change.Last.g, change.Last.b, change.Last.a ) );
			copy.Set( "g_flPulseLength", change.Length );
			copy.Set( "g_flPulseLoops", change.Loops ? 1f : 0f );
			for ( int i = 0; i < MaterialChange.PointCount / 4; i++ )
				copy.Set( $"g_vPulse{i}", new Vector4( change.Points[i * 4], change.Points[i * 4 + 1], change.Points[i * 4 + 2], change.Points[i * 4 + 3] ) );
		}
		lock ( changedMaterials )
		{
			if ( changedMaterials.TryGetValue( key, out var made ) ) return made;
			return changedMaterials[key] = copy;
		}
	}

	/// <summary>
	/// Whether a material has no picture to colour its surface with: a mesh with colours of its own is drawn in those.
	/// </summary>
	internal bool IsUnpictured( UnityAsset asset )
	{
		return asset.ClassId == ClassId.Material && FindColorTexture( asset.Read().Struct( "m_SavedProperties" ) ) is null;
	}

	/// <summary>
	/// A material for a mesh drawn in its own colours, which stand where one of the material's colours otherwise would.
	/// </summary>
	internal Material LoadPaintedMaterial( UnityAsset asset )
	{
		lock ( paintedMaterials )
		{
			if ( paintedMaterials.TryGetValue( asset, out var loaded ) ) return loaded;
			return paintedMaterials[asset] = CreateMaterial( asset, $"unity/{asset.Key}/painted", painted: true );
		}
	}

	/// <summary>
	/// A material of one of the shaders that make their picture up, for which the mount has a shader that
	/// makes one like it: beams of light, ripples, foam and lightning. Null for any other.
	/// </summary>
	Material CreateMadeUp( UnityAsset asset, UnityStruct data, UnityStruct properties, Dictionary<string, float> floats, string name )
	{
		string shader = ReadShaderState( asset.Resolve( data.Pointer( "m_Shader" ) ) ).Name;
		bool beam = shader is "Shader Graphs/BeamLightMesh" or "Shader Graphs/BeamLight", ripples = shader == "Shader Graphs/WaterRipples", foam = shader == "Shader Graphs/ShoreFoam";
		bool lightning = shader is "DartlingLightning" or "Lightning";
		if ( !beam && !ripples && !foam && !lightning ) return null;

		var colors = new Dictionary<string, Color>();
		foreach ( UnityStruct entry in properties.Array( "m_Colors" ) ) colors[entry.String( "first" )] = entry.Rgba( "second" );
		Vector3 Colour( string named, Color otherwise )
		{
			var color = colors.GetValueOrDefault( named, otherwise );
			return new( color.r, color.g, color.b );
		}

		var material = Material.Create( name, beam ? BeamShader : FlowShader );
		material.Set( "g_tColor", Texture.White );
		material.Set( "g_flTintOpacity", 1f );
		material.SetFeature( "F_TRANSLUCENT", 1 );
		material.SetFeature( "F_RENDER_BACKFACES", 1 );
		material.SetFeature( "F_UNITY_ADDITIVE", beam || lightning ? 1 : 0 );
		material.Set( "g_flAlphaRef", -1f );
		if ( beam )
		{
			// Its glow, in the two colours it names for it, or else in the colours of its tint; as bright as it says.
			bool glows = colors.ContainsKey( "_Glow_Light" );
			material.Set( "g_vGlowLight", Colour( glows ? "_Glow_Light" : "_Color", Color.White ) );
			material.Set( "g_vGlowDark", Colour( glows ? "_Glow_Dark" : "_Color2", Color.White ) );
			material.Set( "g_flBrightness", floats.GetValueOrDefault( "_ColorBrightness", 1 ) );
			material.Set( "g_flBeamWidth", floats.GetValueOrDefault( "_Beam_Width", 0.14f ) );
			material.Set( "g_flCentre", floats.GetValueOrDefault( "_CentreBrightness", 5 ) );
			material.Set( "g_flScroll", colors.GetValueOrDefault( "_Speed", new Color( 0, 6, 0, 0 ) ).g );
			return material;
		}

		// The pattern is the first picture the material has.
		foreach ( UnityStruct entry in properties.Array( "m_TexEnvs" ) )
		{
			var slot = entry.Struct( "second" );
			if ( slot.Pointer( "m_Texture" ).IsNull || LoadTexture( asset.Resolve( slot.Pointer( "m_Texture" ) ) ) is not { } texture ) continue;
			material.Set( "g_tColor", texture );
			break;
		}
		if ( ripples )
		{
			material.Set( "g_vFlowLight", Colour( "_Ripple_Colour", Color.White ) );
			material.Set( "g_vFlowDark", Colour( "_Ripple_Colour", Color.White ) * 0.8f );
			material.Set( "g_flRings", floats.GetValueOrDefault( "_Ripple_Frequency", 30 ) );
			material.Set( "g_flRingSpeed", MathF.Abs( floats.GetValueOrDefault( "_Ripple_Speed", 2 ) ) * 2 );
		}
		else if ( foam )
		{
			material.Set( "g_vFlowLight", Colour( "_Wave_Colour", Color.White ) );
			material.Set( "g_vFlowDark", Colour( "_WaterLight", Color.White ) );
			material.Set( "g_flFlowTiling", 4f );
			material.Set( "g_vFlowA", new Vector2( 0, floats.GetValueOrDefault( "_Wave_Scroll_Speed", 0.3f ) * 0.3f ) );
			material.Set( "g_vFlowB", new Vector2( 0.02f, -0.05f ) );
		}
		else
		{
			// Lightning runs along its strip, in the material's colour if it has one of its own.
			var tint = colors.TryGetValue( "_Color0", out var own ) && own.r + own.g + own.b > 0 ? own : Color.White;
			var runs = colors.GetValueOrDefault( "_LightningSpd", new Color( 0, -1, 0, 0 ) );
			material.Set( "g_vFlowLight", new Vector3( MathF.Max( tint.r, 0.6f ), MathF.Max( tint.g, 0.6f ), MathF.Max( tint.b, 0.6f ) ) );
			material.Set( "g_vFlowDark", new Vector3( tint.r, tint.g, tint.b ) );
			material.Set( "g_vFlowA", new Vector2( runs.r, runs.g ) );
			material.Set( "g_vFlowB", new Vector2( runs.r * 1.6f, runs.g * 1.6f ) );
		}
		return material;
	}

	// Unity's texture formats that hold no alpha: RGB24, RGB565, DXT1, ETC and ETC2.
	internal static readonly int[] OpaqueFormats = [3, 7, 10, 34, 45];

	Material CreateMaterial( UnityAsset asset, string name, bool painted = false )
	{
		var data = asset.Read();
		var properties = data.Struct( "m_SavedProperties" );
		var floats = new Dictionary<string, float>();
		foreach ( UnityStruct entry in properties.Array( "m_Floats" ) ) floats[entry.String( "first" )] = entry.Float( "second" );

		if ( CreateMadeUp( asset, data, properties, floats, name ) is { } madeUp ) return madeUp;
		var material = Material.Create( name, UnlitShader );

		var colorTexture = FindColorTexture( properties );
		bool opaque = false;
		// With no texture, the tint alone colours the surface.
		material.Set( "g_tColor", Texture.White );
		if ( colorTexture is not null )
		{
			var picture = asset.Resolve( colorTexture.Pointer( "m_Texture" ) );
			opaque = picture.ClassId == ClassId.Texture2D && Array.IndexOf( OpaqueFormats, picture.Read().Int( "m_TextureFormat" ) ) >= 0;
			if ( LoadTexture( picture ) is { } texture ) material.Set( "g_tColor", texture );
			var scale = colorTexture.Struct( "m_Scale" );
			var offset = colorTexture.Struct( "m_Offset" );
			// Textures are turned upright, so their V axis runs the other way.
			material.Set( "g_vTexCoordScale", new Vector2( scale.Float( "x" ), scale.Float( "y" ) ) );
			material.Set( "g_vTexCoordOffset", new Vector2( offset.Float( "x" ), 1 - scale.Float( "y" ) - offset.Float( "y" ) ) );
		}

		var tint = Color.White;
		Color? flat = null;
		bool tinted = false;
		foreach ( UnityStruct entry in properties.Array( "m_Colors" ) )
		{
			var color = entry.Rgba( "second" );
			var colorName = entry.String( "first" );
			if ( Array.IndexOf( tints, colorName ) >= 0 )
			{
				if ( !tinted ) tint = color;
				tinted = true;
				continue;
			}
			// The first real colour among a shader's own settings: not an emission, and not left white or black.
			float brightest = MathF.Max( color.r, MathF.Max( color.g, color.b ) ), darkest = MathF.Min( color.r, MathF.Min( color.g, color.b ) );
			bool named = colorName.Contains( "Color", StringComparison.OrdinalIgnoreCase ) || colorName.Contains( "Colour", StringComparison.OrdinalIgnoreCase )
				|| colorName.Contains( "Dark", StringComparison.OrdinalIgnoreCase ) || colorName.Contains( "Light", StringComparison.OrdinalIgnoreCase );
			if ( flat is null && named && !colorName.Contains( "Emission", StringComparison.OrdinalIgnoreCase ) && brightest <= 1 && darkest >= 0 && brightest > 0 && darkest < 1 )
				flat = color.WithAlpha( 1 );
		}
		// Water, fire and the like are drawn by shaders that make their picture up: such a surface gets one of its colours.
		if ( colorTexture is null && !painted && flat is { } stand && tint.r >= 1 && tint.g >= 1 && tint.b >= 1 ) tint = stand.WithAlpha( tint.a );

		var state = ReadShaderState( asset.Resolve( data.Pointer( "m_Shader" ) ) );
		var shader = state.Name;
		int queue = data.Int( "m_CustomRenderQueue" );
		// Unity's blend factors: 1 is one, 10 is one minus the source's alpha.
		float targetBlend = state.TargetBlend.Of( floats );
		bool blends = targetBlend != 0 && state.DepthWrite.Of( floats ) == 0;
		bool additive = IsAdditive( state, floats );
		// A picture with no alpha, blended by a shader of the game's own with nothing see-through in its tint, is
		// a mask the shader makes a shape from, whether or not it hides what is behind it. Added to what is
		// behind it, the mask's black is clear, in one of the material's colours.
		if ( targetBlend != 0 && !additive && opaque && !painted && tint.a >= 1 && shader.StartsWith( "Shader Graphs/" ) )
		{
			additive = true;
			if ( flat is { } glow && tint.r >= 1 && tint.g >= 1 && tint.b >= 1 ) tint = glow;
		}
		material.Set( "g_vColorTint", new Vector3( tint.r, tint.g, tint.b ) );
		material.Set( "g_flTintOpacity", tint.a );
		bool translucent = blends || additive || floats.GetValueOrDefault( "_Surface" ) == 1 || floats.GetValueOrDefault( "_DstBlend" ) > 1 || queue >= 3000
			|| shader.Contains( "Transparent", StringComparison.OrdinalIgnoreCase ) || shader.Contains( "Particle", StringComparison.OrdinalIgnoreCase )
			|| shader.Contains( "AlphaBlend", StringComparison.OrdinalIgnoreCase );
		bool masked = !translucent && (floats.GetValueOrDefault( "_AlphaClip" ) == 1 || queue is >= 2450 and < 3000);

		// Light shafts, foam and ripples are laid over what is behind them by shaders that make their picture up.
		// Without that picture they would be sheets of one colour, so they aren't drawn.
		if ( colorTexture is null && blends )
		{
			lock ( materials ) overlays.Add( asset );
		}

		material.SetFeature( "F_TRANSLUCENT", translucent ? 1 : 0 );
		material.SetFeature( "F_UNITY_ADDITIVE", additive ? 1 : 0 );
		material.SetFeature( "F_RENDER_BACKFACES", translucent || state.Cull.Of( floats ) == 0 || (floats.TryGetValue( "_Cull", out float cull ) && cull == 0) ? 1 : 0 );
		material.Set( "g_flAlphaRef", masked ? floats.GetValueOrDefault( "_Cutoff", 0.5f ) : -1f );
		return material;
	}

	/// <summary>
	/// A material drawing a sprite's texture, tinted and blended the way its renderer asks.
	/// </summary>
	/// <summary>
	/// Whether a material is an overlay this mount has no picture for.
	/// </summary>
	internal bool IsOverlay( UnityAsset asset )
	{
		if ( asset.ClassId != ClassId.Material ) return false;
		LoadMaterial( asset );
		lock ( materials ) return overlays.Contains( asset );
	}

	internal Material LoadSpriteMaterial( UnityAsset texture, UnityAsset renderMaterial, Color tint )
	{
		bool additive = renderMaterial.ClassId == ClassId.Material && IsAdditive( ShaderName( renderMaterial.Resolve( renderMaterial.Read().Pointer( "m_Shader" ) ) ) );
		return LoadBlendedMaterial( texture, tint, additive );
	}

	/// <summary>
	/// A material that is one picture, tinted, blended with what is behind it or added to it, and seen from both sides.
	/// </summary>
	internal Material LoadBlendedMaterial( UnityAsset texture, Color tint, bool additive )
	{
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

	/// <summary>
	/// The texture slot holding a surface's colour. A shader of the game's own can name its textures anything,
	/// and most of those are noise and masks for effects this mount doesn't draw: only one that says it holds
	/// the colour stands in. Returns null if none does.
	/// </summary>
	static UnityStruct FindColorTexture( UnityStruct properties )
	{
		UnityStruct colorTexture = null;
		int rank = int.MaxValue;
		foreach ( UnityStruct entry in properties.Array( "m_TexEnvs" ) )
		{
			var slot = entry.Struct( "second" );
			if ( slot.Pointer( "m_Texture" ).IsNull ) continue;
			var slotName = entry.String( "first" );
			int index = Array.IndexOf( colorTextures, slotName );
			if ( index < 0 && !slotName.Contains( "Diffuse", StringComparison.OrdinalIgnoreCase ) && !slotName.Contains( "Albedo", StringComparison.OrdinalIgnoreCase ) ) continue;
			if ( index < 0 ) index = colorTextures.Length;
			if ( index >= rank ) continue;
			rank = index;
			colorTexture = slot;
		}
		return colorTexture;
	}

	/// <summary>
	/// Whether a material adds its colour to what is behind it, going by its shader's blending, the
	/// settings shaders commonly leave to the material, and the shader's name.
	/// </summary>
	static bool IsAdditive( ShaderState state, Dictionary<string, float> floats )
	{
		// Unity's blend factors: 1 is one.
		float targetBlend = state.TargetBlend.Of( floats );
		bool blends = targetBlend != 0 && state.DepthWrite.Of( floats ) == 0;
		return (blends && targetBlend == 1) || floats.GetValueOrDefault( "_Blend" ) == 2 || floats.GetValueOrDefault( "_DstBlend" ) == 1 || IsAdditive( state.Name );
	}

	static bool IsAdditive( string shader ) =>
		shader.Contains( "Additive", StringComparison.OrdinalIgnoreCase ) || shader.Contains( "Addictive", StringComparison.OrdinalIgnoreCase );

	string ShaderName( UnityAsset shader ) => ReadShaderState( shader ).Name;

	ShaderState ReadShaderState( UnityAsset shader )
	{
		if ( shader.ClassId != ClassId.Shader ) return ShaderState.Unknown;
		lock ( shaderStates )
		{
			if ( shaderStates.TryGetValue( shader, out var known ) ) return known;
		}

		var parsed = shader.Read().Struct( "m_ParsedForm" );
		UnityStruct pass = null;
		if ( parsed?.Array( "m_SubShaders" ) is { Length: > 0 } subShaders && ((UnityStruct)subShaders[0]).Array( "m_Passes" ) is { Length: > 0 } passes )
			pass = ((UnityStruct)passes[0]).Struct( "m_State" );
		var blend = pass?.Struct( "rtBlend0" );
		var state = new ShaderState( parsed?.String( "m_Name" ) ?? "",
			Setting.Read( blend, "srcBlend", 1 ), Setting.Read( blend, "destBlend", 0 ), Setting.Read( pass, "zWrite", 1 ), Setting.Read( pass, "culling", 2 ) );
		lock ( shaderStates ) return shaderStates[shader] = state;
	}

	sealed class MaterialLoader( UnityAsset asset ) : ResourceLoader<UnityGameMount>
	{
		protected override object Load() => Host.LoadMaterial( asset, Path );
	}
}
