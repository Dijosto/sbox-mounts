using Sandbox;
using Sandbox.Mounting;
using System;
using System.Collections.Generic;
using Unity.Formats;

namespace Unity.Base;

public abstract partial class UnityGameMount
{
	const string UnlitShader = "shaders/unity/unlit.shader";
	const string OutlineShader = "shaders/unity/outline.shader";

	// Unity makes a material's colours linear (the project draws in linear colour) by the sRGB curve.
	static float LinearOf( float c ) => c <= 0.04045f ? c / 12.92f : MathF.Pow( (c + 0.055f) / 1.055f, 2.4f );
	readonly Dictionary<UnityAsset, Material> outlineMaterials = [];

	/// <summary>
	/// The outline the game draws round what a material draws, when its shader has one (an "Outline" pass, 0.7 of a unit
	/// times the vertex's alpha and the outline colour's), or when the material is one drawn again over a mesh only to
	/// outline it (_OutlineThickness units, whatever the vertex): the material's outline colour, its alpha how far the
	/// outline reaches in inches. Null for every other material.
	/// </summary>
	internal Material LoadOutlineMaterial( UnityAsset asset )
	{
		if ( !asset.IsValid || asset.ClassId != ClassId.Material ) return null;
		lock ( outlineMaterials )
		{
			if ( outlineMaterials.TryGetValue( asset, out var made ) ) return made;
		}
		var data = asset.Read();
		var properties = data.Struct( "m_SavedProperties" );
		float? thickness = null;
		foreach ( UnityStruct entry in properties.Array( "m_Floats" ) )
			if ( entry.String( "first" ) == "_OutlineThickness" ) thickness = entry.Float( "second" );
		Material material = null;
		bool outlined = ReadShaderState( asset.Resolve( data.Pointer( "m_Shader" ) ) ).Outlined;
		if ( outlined || thickness is not null )
		{
			var colour = new Color( 0, 0, 0, 0 );
			foreach ( UnityStruct entry in properties.Array( "m_Colors" ) )
				if ( entry.String( "first" ) == "_OutlineColor" ) colour = entry.Rgba( "second" );
			float reach = (outlined ? colour.a * 0.7f : thickness.Value) * UnitsToInches;
			material = Material.Create( $"unity/{asset.Key}/outline", OutlineShader );
			material.Set( "g_vOutlineColor", new Vector4( LinearOf( colour.r ), LinearOf( colour.g ), LinearOf( colour.b ), reach ) );
		}
		lock ( outlineMaterials ) return outlineMaterials[asset] = material;
	}

	/// <summary>
	/// Whether a material draws nothing but a mark in the stencil (no colour), as the game draws one again over a mesh to
	/// keep outlines off it.
	/// </summary>
	internal bool MarksOnly( UnityAsset asset )
	{
		if ( !asset.IsValid || asset.ClassId != ClassId.Material ) return false;
		var state = ReadShaderState( asset.Resolve( asset.Read().Pointer( "m_Shader" ) ) );
		return state.MarksStencil && state.WritesNoColour;
	}

	readonly Dictionary<Material, Material> markedMaterials = [];

	/// <summary>
	/// A material that also marks the stencil where it draws, keeping outlines off it. Only the unlit materials mark.
	/// </summary>
	internal Material MarkedMaterial( Material material )
	{
		if ( material?.Shader?.ResourcePath != UnlitShader ) return material;
		lock ( markedMaterials )
		{
			if ( markedMaterials.TryGetValue( material, out var made ) ) return made;
		}
		var copy = material.CreateCopy( $"{material.Name}/marked" );
		copy.SetFeature( "F_UNITY_STENCIL", 1 );
		lock ( markedMaterials ) return markedMaterials[material] = copy;
	}

	// Shaders for what Unity's draw with no picture of their own: a beam of light, and a pattern that flows.
	const string BeamShader = "shaders/unity/beam.shader", FlowShader = "shaders/unity/flow.shader", WaterShader = "shaders/unity/water.shader";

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

		/// <summary>
		/// Whether the shader's first pass marks the stencil where it draws (the game's outlines keep off those pixels).
		/// </summary>
		public bool MarksStencil { get; init; }

		/// <summary>
		/// Whether the shader's first pass writes no colour at all (its colour mask is empty).
		/// </summary>
		public bool WritesNoColour { get; init; }

		/// <summary>
		/// Whether the shader has an "Outline" pass, which the game's Tower Outlines feature draws after everything solid.
		/// </summary>
		public bool Outlined { get; init; }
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
		if ( change.Scroll != default )
		{
			copy.Set( "g_flScrollHeld", 1f );
			copy.Set( "g_flScrollRate", change.Scroll.x + change.Scroll.y );
			copy.Set( "g_vScrollAxis", change.Scroll.x != 0 ? new Vector2( 1, 0 ) : new Vector2( 0, 1 ) );
			copy.Set( "g_vScrollRange", change.ScrollRange );
			copy.Set( "g_vScrollFlip", change.ScrollFlip );
		}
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
	/// makes one like it: beams of light, water and lightning. Null for any other.
	/// </summary>
	Material CreateMadeUp( UnityAsset asset, UnityStruct data, UnityStruct properties, Dictionary<string, float> floats, string name )
	{
		var state = ReadShaderState( asset.Resolve( data.Pointer( "m_Shader" ) ) );
		string shader = state.Name;
		if ( Array.IndexOf( WaterShaders, shader ) is >= 0 and var kind ) return CreateWater( asset, data, properties, floats, name, kind, state );
		bool beam = shader is "Shader Graphs/BeamLightMesh" or "Shader Graphs/BeamLight";
		bool lightning = shader is "DartlingLightning" or "Lightning";
		if ( !beam && !lightning ) return null;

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

		// Lightning runs along its strip, in the material's colour if it has one of its own.
		var tint = colors.TryGetValue( "_Color0", out var own ) && own.r + own.g + own.b > 0 ? own : Color.White;
		var runs = colors.GetValueOrDefault( "_LightningSpd", new Color( 0, -1, 0, 0 ) );
		material.Set( "g_vFlowLight", new Vector3( MathF.Max( tint.r, 0.6f ), MathF.Max( tint.g, 0.6f ), MathF.Max( tint.b, 0.6f ) ) );
		material.Set( "g_vFlowDark", new Vector3( tint.r, tint.g, tint.b ) );
		material.Set( "g_vFlowA", new Vector2( runs.r, runs.g ) );
		material.Set( "g_vFlowB", new Vector2( runs.r * 1.6f, runs.g * 1.6f ) );
		return material;
	}

	// The game's water shaders, in the order of water.shader's F_WATER, and the pictures each reads, in the order of
	// its g_tWater slots.
	static readonly string[] WaterShaders = ["Shader Graphs/WaterPanning", "Shader Graphs/Waterfall", "Shader Graphs/WaterfallSulfur",
		"Shader Graphs/WaterSplash", "Shader Graphs/WaterRipples", "Shader Graphs/ShoreFoam", "NinjaKiwi/BTD6/Pool",
		"Shader Graphs/Swirl", "Shader Graphs/Puke", "NinjaKiwi/BTD6/MoonDistort"];
	static readonly string[][] WaterPictures = [["_Water_Texture"], ["_Foam_Noise_Texture", "_Water_Noise_Texture"], ["_Foam_Noise_Texture", "_Water_Noise_Texture"],
		["_Noise_Texture"], ["_Noise_Texture"],
		["_SampleTexture2D_8f16b3254c0c4ba4bb7e69aca5ae4986_Texture_1_Texture2D", "_SampleTexture2D_ae18947572464f7899e224625f88de5f_Texture_1_Texture2D", "_SampleTexture2D_f112c068983b43cf9082332f98d22981_Texture_1_Texture2D"],
		["_DistortionTex", "_NoiseTex"], ["_Swirl_Texture"], ["_Noise01", "_Noise02"], ["_MainTex", "_DistortTex", "_MaskTex"]];

	// Water whose vertices move in its own object's space: each renderer of it gets a copy that knows that space.
	readonly HashSet<Material> framedWater = [];
	readonly Dictionary<(Material, System.Numerics.Matrix4x4), Material> framedMaterials = [];

	/// <summary>
	/// The game's water, worked out by water.shader as its own shader works it out. Every property the game's shader
	/// has is set, as g and its name, from the material or else from the shader's default; colours made linear, as
	/// Unity hands them to its shaders.
	/// </summary>
	Material CreateWater( UnityAsset asset, UnityStruct data, UnityStruct properties, Dictionary<string, float> floats, string name, int kind, ShaderState state )
	{
		var material = Material.Create( name, WaterShader );
		material.SetFeature( "F_WATER", kind );
		// The waterfalls, splashes, ripples, foam and the puke wave lie over what is behind them (as their shaders
		// blend); the sea, pools, whirlpools and moonlit terrain hide it.
		material.SetFeature( "F_TRANSLUCENT", kind is >= 1 and <= 5 or 8 ? 1 : 0 );
		material.SetFeature( "F_UNITY_ADDITIVE", 0 );
		material.SetFeature( "F_RENDER_BACKFACES", state.Cull.Of( floats ) == 0 ? 1 : 0 );
		material.Set( "g_flAlphaRef", -1f );
		material.Set( "g_flUnitScale", UnitsToInches );

		var colors = new Dictionary<string, Color>();
		foreach ( UnityStruct entry in properties.Array( "m_Colors" ) ) colors[entry.String( "first" )] = entry.Rgba( "second" );
		var props = asset.Resolve( data.Pointer( "m_Shader" ) ).Read().Struct( "m_ParsedForm" )?.Struct( "m_PropInfo" )?.Array( "m_Props" ) ?? [];
		foreach ( UnityStruct prop in props )
		{
			string property = prop.String( "m_Name" );
			var fallback = new Color( prop.Float( "m_DefValue[0]" ), prop.Float( "m_DefValue[1]" ), prop.Float( "m_DefValue[2]" ), prop.Float( "m_DefValue[3]" ) );
			// Unity's property types: 0 a colour, 1 a vector, 2 a float, 3 a range, 4 a texture, 5 an integer.
			switch ( prop.Int( "m_Type" ) )
			{
				case 0:
					var colour = colors.GetValueOrDefault( property, fallback );
					material.Set( "g" + property, new Vector4( LinearOf( colour.r ), LinearOf( colour.g ), LinearOf( colour.b ), colour.a ) );
					break;
				case 1:
					var vector = colors.GetValueOrDefault( property, fallback );
					material.Set( "g" + property, new Vector4( vector.r, vector.g, vector.b, vector.a ) );
					break;
				case 2 or 3 or 5:
					material.Set( "g" + property, floats.GetValueOrDefault( property, fallback.r ) );
					break;
			}
		}

		var pictures = WaterPictures[kind];
		for ( int i = 0; i < 3; i++ ) material.Set( $"g_tWater{i}", Texture.White );
		foreach ( UnityStruct entry in properties.Array( "m_TexEnvs" ) )
		{
			int slot = Array.IndexOf( pictures, entry.String( "first" ) );
			if ( slot < 0 ) continue;
			var picture = entry.Struct( "second" );
			var image = picture.Pointer( "m_Texture" ).IsNull ? default : asset.Resolve( picture.Pointer( "m_Texture" ) );
			if ( image.IsValid && LoadTexture( image ) is { } texture ) material.Set( $"g_tWater{slot}", texture );
			if ( image.IsValid && image.ClassId == ClassId.Texture2D )
			{
				// What Unity gives a shader of its texture's size, and whether the picture is held at its edges.
				var read = image.Read();
				float width = read.Int( "m_Width" ), height = read.Int( "m_Height" );
				material.Set( $"g{entry.String( "first" )}_TexelSize", new Vector4( 1 / width, 1 / height, width, height ) );
				material.Set( $"g_flWater{slot}Clamped", read.Struct( "m_TextureSettings" )?.Int( "m_WrapU" ) == 1 ? 1f : 0f );
			}
			var scale = picture.Struct( "m_Scale" );
			var offset = picture.Struct( "m_Offset" );
			material.Set( $"g_vWater{slot}ST", new Vector4( scale.Float( "x" ), scale.Float( "y" ), offset.Float( "x" ), offset.Float( "y" ) ) );
		}

		bool moves = kind == 0 ? floats.GetValueOrDefault( "_Vertex_Animation" ) != 0 : kind is 1 or 2 && floats.GetValueOrDefault( "_Use_Vertex_Animation" ) != 0;
		if ( moves ) lock ( framedWater ) framedWater.Add( material );
		return material;
	}

	/// <summary>
	/// A water material whose vertices move in its object's own space, for the renderer placed in the model by this
	/// transform (Unity's, from the object to the model's space); any other material as it is.
	/// </summary>
	internal Material PlaceMaterial( Material material, System.Numerics.Matrix4x4 placement )
	{
		lock ( framedWater )
		{
			if ( !framedWater.Contains( material ) ) return material;
			if ( framedMaterials.TryGetValue( (material, placement), out var made ) ) return made;
		}

		System.Numerics.Matrix4x4.Invert( placement, out var inverse );
		var copy = material.CreateCopy( $"{material.Name}/placed{framedMaterials.Count}" );
		// Unity's matrices take a row vector: a row here is a column there, with its translation last.
		copy.Set( "g_vFromObject0", new Vector4( placement.M11, placement.M21, placement.M31, placement.M41 ) );
		copy.Set( "g_vFromObject1", new Vector4( placement.M12, placement.M22, placement.M32, placement.M42 ) );
		copy.Set( "g_vFromObject2", new Vector4( placement.M13, placement.M23, placement.M33, placement.M43 ) );
		copy.Set( "g_vToObject0", new Vector4( inverse.M11, inverse.M21, inverse.M31, inverse.M41 ) );
		copy.Set( "g_vToObject1", new Vector4( inverse.M12, inverse.M22, inverse.M32, inverse.M42 ) );
		copy.Set( "g_vToObject2", new Vector4( inverse.M13, inverse.M23, inverse.M33, inverse.M43 ) );
		lock ( framedWater )
		{
			if ( framedMaterials.TryGetValue( (material, placement), out var made ) ) return made;
			return framedMaterials[(material, placement)] = copy;
		}
	}

	// The game's shaders that a ScrollTexture slides, by their _ScrollX and _ScrollY.
	static readonly string[] ScrolledShaders = ["NinjaKiwi/BTD6/UnlitWithDiffuseScrolling", "NinjaKiwi/BTD6/UnlitWithDiffuseTransparent",
		"NinjaKiwi/BTD6/LitTransparentScroll"];

	/// <summary>
	/// Whether a material's shader is one the game's ScrollTexture slides.
	/// </summary>
	internal bool ReadsScroll( UnityAsset material )
	{
		if ( !material.IsValid || material.ClassId != ClassId.Material ) return false;
		return Array.IndexOf( ScrolledShaders, ReadShaderState( material.Resolve( material.Read().Pointer( "m_Shader" ) ) ).Name ) >= 0;
	}

	// The game's shaders that leave out their picture's tiling and offset.
	static readonly string[] UnscaledShaders = ["NinjaKiwi/BTD6/UnlitWithDiffuse", "NinjaKiwi/BTD6/UnlitWithDiffuseScrolling",
		"NinjaKiwi/BTD6/UnlitWithDiffuseTransparent", "NinjaKiwi/BTD6/LitTransparentScroll"];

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
		// Where the game's shader marks the stencil, its outlines are kept off.
		if ( ReadShaderState( asset.Resolve( data.Pointer( "m_Shader" ) ) ).MarksStencil ) material.SetFeature( "F_UNITY_STENCIL", 1 );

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
			// The game's own unlit shaders read the mesh's UV as it is, moved only by their _ScrollX and _ScrollY.
			var shaderName = ReadShaderState( asset.Resolve( data.Pointer( "m_Shader" ) ) ).Name;
			if ( Array.IndexOf( UnscaledShaders, shaderName ) >= 0 )
			{
				float x = floats.GetValueOrDefault( "_ScrollX" ), y = floats.GetValueOrDefault( "_ScrollY" );
				// The lit one adds both to both.
				if ( shaderName == "NinjaKiwi/BTD6/LitTransparentScroll" )
				{
					x = y = x + y;
					material.Set( "g_flScrollBoth", 1f );
				}
				material.Set( "g_vTexCoordScale", Vector2.One );
				material.Set( "g_vTexCoordOffset", new Vector2( x, -y ) );
			}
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
		// Replacing the stencil with 2 or more is what keeps the game's outlines (drawn where it is 1 or less) off.
		var stencil = pass?.Struct( "stencilOp" );
		bool marks = stencil is not null && stencil.Struct( "pass" )?.Float( "val" ) == 2 && (pass.Struct( "stencilRef" )?.Float( "val" ) ?? 0) >= 2;
		bool outlined = false;
		if ( parsed?.Array( "m_SubShaders" ) is { Length: > 0 } all )
			foreach ( UnityStruct each in ((UnityStruct)all[0]).Array( "m_Passes" ) )
				foreach ( UnityStruct tag in each.Struct( "m_State" )?.Struct( "m_Tags" )?.Array( "tags" ) ?? [] )
					outlined |= tag.String( "first" ) == "LIGHTMODE" && tag.String( "second" ) == "Outline";
		var state = new ShaderState( parsed?.String( "m_Name" ) ?? "",
			Setting.Read( blend, "srcBlend", 1 ), Setting.Read( blend, "destBlend", 0 ), Setting.Read( pass, "zWrite", 1 ), Setting.Read( pass, "culling", 2 ) )
		{ MarksStencil = marks, Outlined = outlined, WritesNoColour = blend?.Struct( "colMask" )?.Float( "val" ) == 0 };
		lock ( shaderStates ) return shaderStates[shader] = state;
	}

	sealed class MaterialLoader( UnityAsset asset ) : ResourceLoader<UnityGameMount>
	{
		protected override object Load() => Host.LoadMaterial( asset, Path );
	}
}
