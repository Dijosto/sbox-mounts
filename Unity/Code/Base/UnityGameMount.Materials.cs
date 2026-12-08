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
	readonly Dictionary<(UnityAsset, float), Material> outlineMaterials = [];

	/// <summary>
	/// The outline the game draws round what a material draws, when its shader has one (an "Outline" pass, 0.7 of a unit
	/// times the vertex's alpha and the outline colour's), or when the material is one drawn again over a mesh only to
	/// outline it (_OutlineThickness units, whatever the vertex), or when its shader first draws the mesh pushed out along
	/// its normals in the outline colour (0.0016 of a unit of the renderer's own space times the colour's alpha, as far
	/// as its scale makes that): the material's outline colour, its alpha how far the outline reaches in inches. Null for
	/// every other material.
	/// </summary>
	internal Material LoadOutlineMaterial( UnityAsset asset, float scale = 1 )
	{
		if ( !asset.IsValid || asset.ClassId != ClassId.Material ) return null;
		var data = asset.Read();
		var state = ReadShaderState( asset.Resolve( data.Pointer( "m_Shader" ) ) );
		// Only the pushed-out outline depends on the renderer's scale.
		if ( !state.PushedOutline ) scale = 1;
		lock ( outlineMaterials )
		{
			if ( outlineMaterials.TryGetValue( (asset, scale), out var made ) ) return made;
		}
		var properties = data.Struct( "m_SavedProperties" );
		float? thickness = null;
		if ( state.Thickened )
			foreach ( UnityStruct entry in properties.Array( "m_Floats" ) )
				if ( entry.String( "first" ) == "_OutlineThickness" ) thickness = entry.Float( "second" );
		Material material = null;
		if ( state.Outlined || state.PushedOutline || thickness is not null )
		{
			var colour = new Color( 0, 0, 0, 0 );
			foreach ( UnityStruct entry in properties.Array( "m_Colors" ) )
				if ( entry.String( "first" ) == "_OutlineColor" ) colour = entry.Rgba( "second" );
			float reach = (state.Outlined ? colour.a * 0.7f : state.PushedOutline ? colour.a * 0.0016f * scale : thickness.Value) * UnitsToInches;
			material = Material.Create( $"unity/{asset.Key}/outline{(scale == 1 ? "" : $"{scale:0.###}")}", OutlineShader );
			material.Set( "g_vOutlineColor", new Vector4( LinearOf( colour.r ), LinearOf( colour.g ), LinearOf( colour.b ), reach ) );
		}
		lock ( outlineMaterials ) return outlineMaterials[(asset, scale)] = material;
	}

	/// <summary>
	/// Whether a material's outline is as wide everywhere, whatever the mesh's vertex alphas say.
	/// </summary>
	internal bool OutlinesEvenly( UnityAsset asset )
	{
		if ( !asset.IsValid || asset.ClassId != ClassId.Material ) return false;
		return !ReadShaderState( asset.Resolve( asset.Read().Pointer( "m_Shader" ) ) ).Outlined;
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

	/// <summary>
	/// How many models near each other can each keep their outline off only themselves (unlit.shader's marks).
	/// </summary>
	internal const int Marks = 8;

	readonly Dictionary<(Material, int), Material> separatedMaterials = [];

	/// <summary>
	/// The material as it draws for one of <see cref="Marks"/> models: what marks the stencil marks its own mark, and an
	/// outline keeps off only that mark. Others are as they are. Mark 0 is the material itself.
	/// </summary>
	internal Material SeparatedMaterial( Material material, int mark )
	{
		if ( mark <= 0 || material is null ) return material;
		var shader = material.Shader?.ResourcePath;
		bool marking = shader == UnlitShader && material.GetFeature( "F_UNITY_STENCIL" ) == 1;
		if ( !marking && shader != OutlineShader ) return material;
		lock ( separatedMaterials )
		{
			if ( separatedMaterials.TryGetValue( (material, mark), out var made ) ) return made;
		}
		var copy = material.CreateCopy( $"{material.Name}/mark{mark}" );
		if ( marking ) copy.SetFeature( "F_UNITY_STENCIL", 1 + mark );
		else copy.SetFeature( "F_UNITY_OUTLINE_ID", mark );
		lock ( separatedMaterials ) return separatedMaterials[(material, mark)] = copy;
	}

	// Shaders for what Unity's draw with no picture of their own: a beam of light, and a pattern that flows.
	const string BeamShader = "shaders/unity/beam.shader", FlowShader = "shaders/unity/flow.shader", WaterShader = "shaders/unity/water.shader",
		EffectShader = "shaders/unity/effect.shader";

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

		/// <summary>
		/// Whether the shader's first pass is one that draws the mesh pushed out along its normals in the outline colour
		/// (Amplify's ExtraPrePass), before the pass that draws it.
		/// </summary>
		public bool PushedOutline { get; init; }

		/// <summary>
		/// Whether the shader has an _OutlineThickness of its own (a material can keep one its shader no longer reads).
		/// </summary>
		public bool Thickened { get; init; }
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

	/// <summary>
	/// The material a particle system's renderer draws in, when that is one of the game's effect shaders made here;
	/// otherwise null, and the particles are drawn as their picture.
	/// </summary>
	internal Material LoadShadedParticleMaterial( UnityAsset asset )
	{
		if ( asset.ClassId != ClassId.Material ) return null;
		var shader = asset.Resolve( asset.Read().Pointer( "m_Shader" ) );
		return Array.IndexOf( EffectShaders, ReadShaderState( shader ).Name ) >= 0 ? LoadMaterial( asset ) : null;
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
		if ( Array.IndexOf( EffectShaders, shader ) is >= 0 and var effect ) return CreateEffect( asset, data, properties, floats, name, effect, state );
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

	// The game's effect shaders, in the order of effect.shader's F_EFFECT, and the pictures each reads, in the order of its
	// g_tEffect slots.
	static readonly string[] EffectShaders = ["unlit/Flag", "Shader Graphs/Molotov", "Shader Graphs/ParticleGlow", "Shader Graphs/WindBoost", "Shader Graphs/Ethereal", "Shader Graphs/FireballCore", "Shader Graphs/Dissolve", "Shader Graphs/PhayzeCamoDownURP", "Shader Graphs/PhayzeCamoDownDamage", "BenjaminMatrix", "Unlit/DroneLight", "Unlit/ColorChange", "Unlit/WorldGradient", "Shader Graphs/CloudMove", "NinjaKiwi/BTD6/Cloud02", "Shader Graphs/Cloud1", "Shader Graphs/Aurora", "NinjaKiwi/BTD6/GodRay", "NinjaKiwi/BTD6/UnlitScrolling", "NinjaKiwi/BTD6/VertexMoveWPOXZ", "NinjaKiwi/Textures Lerp", "Shader Graphs/UnlitWithDiffuseLerp", "TwoTextureLerp", "Shader Graphs/WPOShadow", "Shader Graphs/FakeLit", "Shader Graphs/MonkeyBoostDiscoFloor", "Shader Graphs/SimpleFresnel", "Shader Graphs/ScrollingCutOut", "Shader Graphs/ScrollingTransparentCutOut", "Unlit/SkyChange", "Shader Graphs/PhayzeSky", "NinjaKiwi/BTD6/SkyGradient", "NinjaKiwi/BTD6/Flame", "NinjaKiwi/BTD6/BottomGlow", "Unlit/ColorSwap", "NinjaKiwi/BTD6/CircusGunFire", "NinjaKiwi/BTD6/3DMoabDesaturate", "NinjaKiwi/BTD6/Gradient_3Color", "Shader Graphs/GrayscaleShader", "NinjaKiwi/BTD6/SpikyBall", "BTD6/ChameleonShader", "NinjaKiwi/BTD6/FireStorm", "Inferno", "NinjaKiwi/BTD6/MatrixRune", "NinjaKiwi/BTD6/Ghost", "NinjaKiwi/BTD6/CartoonParticle", "NinjaKiwi/BTD6/Explosion", "Shader Graphs/Dissolve_Particle_Alpha", "Shader Graphs/Dissolve_Particle_Additive", "BTD6/CartoonAddictive", "NinjaKiwi/BTD6/VFX/Butterfly"];
	static readonly string[][] EffectPictures = [["_MainTex"], ["_MainTexture", "_Flame_Movement_Mask"], ["_MainTex"], ["_Texture2D"], ["_NoiseTex", "_MainTex", "_Emissive"], ["_Pulse"], ["_NoiseTex", "_MainTex"], ["_FXTexture", "_SplitTexture", "_MeshMask", "_MeshTexture"], ["_FXTexture", "_SplitTexture", "_MeshMask", "_MeshTexture"], ["_BenjaminBaseDiffuse"], ["_BaseTex"], [], ["_BaseColor"], [], ["_CloudNoise", "_Noise06"], ["_Cloud_Noise"], ["_Mask"], ["_Noise"], ["_MainTex"], ["_MainTex", "_VertexNoise"], ["_Tex01", "_Tex02", "_Tex03"], ["_SecondTex", "_MainTex"], ["_TextureSample0", "_TextureSample1"], ["_MainTex"], ["_MainTex", "_HighLight"], ["_SampleTexture2D_0f2490f5ae014c0ea96774b0229a9c8d_Texture_1_Texture2D"], [], ["_Diffuse"], ["_Diffuse"], [], ["_FX_Texture"], ["_MainTex"], ["_Mask", "_FireNoise"], ["_MainTex", "_NoiseTex"], ["_MainTex"], ["_caustics", "_Mask"], ["_MainTex", "_NoiseTex"], [], ["_Main_Texture"], ["_MainTex"], ["_MainTex", "_SecondTex"], ["_MainTex"], ["_Noise"], ["_DistortMask", "_MatrixRune"], ["_MainTex"], ["_MainTex"], ["_TextureSample0"], ["_Dissolve", "_Texture"], ["_Dissolve", "_Texture"], ["_MainTex"], ["_MainTex"]];
	// Those that work in their renderer's own space: their vertices move in it, or their colour goes by where in it they are.
	static readonly int[] MovingEffects = [0, 6, 7, 8, 9, 13, 19, 33, 50];
	// What each reads of its material, as the shader leaves it when the material doesn't say (a material made here takes
	// nothing from the shader's own defaults).
	static readonly (string Name, float[] Value)[][] EffectDefaults = [[("g_MainTex_ST", [1.0f, 1.0f, 0.0f, 0.0f]), ("g_Frequency", [1.0f]), ("g_Amplitude", [1.0f]), ("g_Speed", [1.0f]), ("g_Stiffness", [1.0f])], [("g_Flame_Light_Colour", [1.0f, 0.8313726f, 0.0f, 1.0f]), ("g_Blend_Point", [1.0f]), ("g_Flame_Dark_Colour", [1.0f, 0.3333333f, 0.0f, 1.0f]), ("g_Distortion_Amount", [0.0f]), ("g_Flame_Movement_Tiling", [1.0f, 1.0f, 0.0f, 0.0f]), ("g_Flame_Speed", [1.3f]), ("g_Inner_Flame_Secondary_Colour", [1.0f, 0.9113284f, 0.4764151f, 1.0f]), ("g_Inner_Flame_Secondary_Size", [0.0f]), ("g_Inner_Flame_Size", [0.0f]), ("g_Inner_Flame_Colour", [1.0f, 0.9587088f, 0.759434f, 1.0f]), ("g_Ember_Culling", [4.5f]), ("g_Ember_Size", [6.0f]), ("g_Alpha_Clipping", [0.0f])], [("g_Tint", [0.7254902f, 0.7254902f, 0.7254902f, 0.5019608f]), ("g_Glow", [1.0f]), ("g_pow", [0.5f]), ("g_Tiling", [1.0f, 1.0f, 0.0f, 0.0f]), ("g_Offset_Vector", [0.0f, 0.0f, 0.0f, 0.0f])], [("g_Wind_Color", [1.0f, 1.0f, 1.0f, 1.0f]), ("g_Wind_Tiling", [3.0f, 3.0f, 0.0f, 0.0f]), ("g_Speed_Vector", [2.0f, 2.0f, 0.0f, 0.0f]), ("g_WindOpacity", [0.5f]), ("g_Texture2D_ST", [1.0f, 1.0f, 0.0f, 0.0f])], [("g_Opacity", [0.0f]), ("g_Tiling1", [0.005f, 1.0f, 0.0f, 0.0f]), ("g_Colour2", [0.282353f, 0.6980392f, 0.2588235f, 0.0f]), ("g_Colour3", [0.0f, 0.254902f, 0.01176471f, 0.0f])], [("g_FresInner", [1.0f, 0.3568628f, 0.1764706f, 0.0f]), ("g_FresOuter", [1.0f, 0.9058824f, 0.5058824f, 0.0f]), ("g_FlameColor", [1.0f, 0.8626189f, 0.4575472f, 0.0f]), ("g_InnerIntensity", [1.0f]), ("g_OuterIntensity", [1.0f]), ("g_Pulse_Intensity", [1.0f])], [("g_Swipe", [0.0f]), ("g_LineColor", [0.0f, 0.5074851f, 0.5754717f, 0.0f]), ("g_TintColor", [0.02352941f, 0.3490196f, 0.1411765f, 1.0f])], [("g_CloudTiling2", [1.0f, 1.0f, 0.0f, 0.0f]), ("g_CloudTiling1", [-1.0f, -1.0f, 0.0f, 0.0f]), ("g_CloudPanSpeed", [1.0f]), ("g_CloudOpacity", [0.0f]), ("g_ColourTiling", [2.0f, 2.0f, 0.0f, 0.0f]), ("g_Twin1Colour", [0.0f, 0.0f, 0.0f, 0.0f]), ("g_Twin2Colour", [0.0f, 0.0f, 0.0f, 0.0f]), ("g_StarTiling1", [1.0f, 1.0f, 0.0f, 0.0f]), ("g_StarTiling2", [-1.0f, -1.0f, 0.0f, 0.0f]), ("g_StarCycleSpeed", [2.0f]), ("g_Lerp", [0.0f])], [("g_StaticScale", [300.0f]), ("g_CloudTiling2", [1.0f, 1.0f, 0.0f, 0.0f]), ("g_CloudTiling1", [-1.0f, -1.0f, 0.0f, 0.0f]), ("g_CloudPanSpeed", [1.0f]), ("g_CloudOpacity", [0.0f]), ("g_ColourTiling", [2.0f, 2.0f, 0.0f, 0.0f]), ("g_Twin1Colour", [0.0f, 0.0f, 0.0f, 0.0f]), ("g_Twin2Colour", [0.0f, 0.0f, 0.0f, 0.0f]), ("g_StarTiling2", [-1.0f, -1.0f, 0.0f, 0.0f]), ("g_StarTiling1", [1.0f, 1.0f, 0.0f, 0.0f]), ("g_StarCycleSpeed", [2.0f]), ("g_Lerp", [0.0f])], [("g_CellSize", [1.0f]), ("g_OffsetY", [0.0f]), ("g_DisplaceDirection", [0.0f, 1.0f, 0.0f, 0.0f]), ("g_Transform", [0.0f])], [("g_FlashSpeed", [0.0f]), ("g_FlashOnOff", [0.0f]), ("g_ColorTint", [0.1f, 0.1f, 0.1f, 1.0f])], [("g_Color01", [0.2f, 0.5764706f, 0.5882353f, 1.0f]), ("g_Color02", [0.9215687f, 0.7098039f, 0.6470588f, 1.0f]), ("g_Color03", [0.2784314f, 0.4156863f, 0.5882353f, 1.0f]), ("g_LerpTex1Tex2", [0.0f]), ("g_LerpTex2Tex3", [0.0f]), ("g_LerpTex3Tex1", [0.0f]), ("g_Brightness", [1.0f]), ("g_Saturation", [1.0f])], [("g_Multi", [1.0f]), ("g_Offset", [0.0f]), ("g_Color1", [0.7167467f, 0.764151f, 0.5082325f, 0.0f]), ("g_Color2", [1.0f, 0.5251994f, 0.3160377f, 0.0f]), ("g_Color3", [0.2495995f, 0.6373566f, 0.745283f, 0.0f]), ("g_Darker", [0.5f]), ("g_Bright", [1.0f]), ("g_LerpTex1Tex2", [0.0f]), ("g_LerpTex2Tex3", [0.0f]), ("g_LerpTex3Tex1", [0.0f])], [("g_Min", [0.0f]), ("g_Max", [0.0f]), ("g_Strength", [2.0f]), ("g_Color_Top", [1.0f, 1.0f, 1.0f, 0.0f]), ("g_Color_Bottom", [1.0f, 1.0f, 1.0f, 0.0f]), ("g_Rim_Color", [1.0f, 1.0f, 1.0f, 0.0f]), ("g_Color_Under", [1.0f, 1.0f, 1.0f, 0.0f]), ("g_Above_Lighting", [1.0f]), ("g_Under_Lighting", [1.0f]), ("g_Tint", [0.0f, 0.0f, 0.0f, 0.0f]), ("g_Saturation", [0.0f]), ("g_Night_Time_Lerp", [0.0f]), ("g_Flow_Speed", [1.0f]), ("g_Flow_Strength", [1.0f]), ("g_Turbulence", [1.0f]), ("g_Flow_Spread", [3.0f])], [("g_ScrollSpeed", [1.0f]), ("g_NoiseScale", [0.1f]), ("g_NoiseScale1", [1.0f]), ("g_NoiseScale2", [0.5f]), ("g_Color0", [0.0f, 0.0f, 0.0f, 0.0f]), ("g_Color1", [1.0f, 1.0f, 1.0f, 0.0f]), ("g_CloudBrightness", [30.0f]), ("g_Cut", [0.04f]), ("g_StepMax", [0.0f]), ("g_StepOffset", [0.0f])], [("g_Color_0", [0.0f, 0.0f, 0.0f, 0.0f]), ("g_Color_1", [1.0f, 1.0f, 1.0f, 0.0f]), ("g_Light_Brightness", [30.0f]), ("g_Scroll_Speed", [10.0f]), ("g_Noise_Scale", [0.1f]), ("g_Noise_Scale_1", [1.0f]), ("g_Noise_Scale_2", [0.5f])], [("g_NoiseScale", [3.0f]), ("g_NoiseSpeed", [0.1f]), ("g_Dissolve", [-0.36f]), ("g_Alpha", [1.07f]), ("g_MaskPower", [1.25f]), ("g_Color", [0.3683745f, 1.0f, 0.2311321f, 0.0f]), ("g_NoiseTiling", [-0.1f, 8.39f, 0.0f, 0.0f])], [("g_Noise_ST", [1.0f, 1.0f, 0.0f, 0.0f]), ("g_Speed_Vector", [0.01f, -0.02f, 0.0f, 0.0f]), ("g_BottomCut", [17.78f]), ("g_SideCut", [0.912f]), ("g_SideOpacity", [1.3f]), ("g_OverallOpacity", [10.0f]), ("g_BeamColor", [0.8396226f, 0.6610465f, 0.01980242f, 0.0f])], [("g_Rate", [1.0f]), ("g_Scroll", [0.0f, 0.0f, 0.0f, 0.0f]), ("g_Flip", [0.0f, 0.0f, 0.0f, 0.0f])], [("g_Tint", [0.0f, 0.0f, 0.0f, 0.0f]), ("g_WorldRandomScale", [0.06f]), ("g_Speed", [0.09411767f]), ("g_BendAmountX", [0.09411767f]), ("g_BendAmountZ", [0.09411767f])], [("g_LerpTex1Tex2", [0.0f]), ("g_LerpTex2Tex3", [0.0f]), ("g_LerpTex3Tex1", [0.0f])], [("g_Lerp", [0.0f])], [("g_TextureSample0_ST", [1.0f, 1.0f, 0.0f, 0.0f]), ("g_TextureSample1_ST", [1.0f, 1.0f, 0.0f, 0.0f]), ("g_Lerp", [0.0f])], [("g_GradientPos", [-5.5f]), ("g_GradientPos1", [1.0f]), ("g_Color0", [0.0f, 0.0f, 0.0f, 0.0f])], [("g_WorldXOffset", [0.0f]), ("g_WorldZOffset", [0.0f]), ("g_WorldScale", [1.0f]), ("g_Mul", [1.0f]), ("g_Pow", [1.0f]), ("g_Color", [1.0f, 1.0f, 1.0f, 0.0f])], [("g_Speed", [1.0f]), ("g_HueShift", [50.0f])], [("g_Intensity", [1.0f]), ("g_Light_Colour", [1.0f, 1.0f, 1.0f, 0.0f]), ("g_Fresnel_Pow", [2.47f])], [("g_Direction", [0.0f, 0.0f, 0.0f, 0.0f]), ("g_Clip_Threshold", [0.0f]), ("g_Scale", [0.0f, 0.0f, 0.0f, 0.0f])], [("g_Direction", [0.0f, 0.0f, 0.0f, 0.0f]), ("g_Clip_Threshold", [0.0f]), ("g_Scale", [0.0f, 0.0f, 0.0f, 0.0f])], [("g_Sky1Color1", [0.2783019f, 0.8342768f, 1.0f, 1.0f]), ("g_Sky1Color2", [0.2783019f, 0.8342768f, 1.0f, 1.0f]), ("g_Sky2Color1", [0.2783019f, 0.8342768f, 1.0f, 1.0f]), ("g_Sky2Color2", [0.2783019f, 0.8342768f, 1.0f, 1.0f]), ("g_Sky3Color1", [0.2783019f, 0.8342768f, 1.0f, 1.0f]), ("g_Sky3Color2", [0.2783019f, 0.8342768f, 1.0f, 1.0f]), ("g_GradientPosition", [1.0f]), ("g_LerpTex1Tex2", [0.0f]), ("g_LerpTex2Tex3", [0.0f]), ("g_LerpTex3Tex1", [0.0f])], [("g_Cloud_Opacity", [0.5f]), ("g_Cloud_Tiling_1", [-1.0f, -1.0f, 0.0f, 0.0f]), ("g_Cloud_Tiling_2", [1.0f, 1.0f, 0.0f, 0.0f]), ("g_Cloud_Pan_Speed", [0.9f]), ("g_Cloud_Colour_1", [1.0f, 1.0f, 1.0f, 0.0f]), ("g_Cloud_Colour_2", [1.0f, 1.0f, 1.0f, 0.0f]), ("g_Star_Fade_speed", [3.0f]), ("g_Star_Tiling_1", [1.0f, 1.0f, 0.0f, 0.0f]), ("g_Star_Tiling_2", [-1.0f, -1.0f, 0.0f, 0.0f])], [("g_MainTex_ST", [1.0f, 1.0f, 0.0f, 0.0f]), ("g_ColorTop", [1.0f, 1.0f, 1.0f, 1.0f]), ("g_ColorMid", [1.0f, 1.0f, 1.0f, 1.0f]), ("g_ColorBot", [1.0f, 1.0f, 1.0f, 1.0f]), ("g_Middle", [1.0f]), ("g_speedX", [0.0f]), ("g_CloudUVOffset", [1.0f, 1.0f, 0.0f, 0.0f]), ("g_MoonColor", [1.0f, 1.0f, 1.0f, 1.0f])], [("g_Cutoff", [0.5f]), ("g_Mask_ST", [1.0f, 1.0f, 0.0f, 0.0f]), ("g_FireNoise_ST", [1.0f, 1.0f, 0.0f, 0.0f]), ("g_FlameSpeed", [0.0f]), ("g_OverlyPow", [2.0f]), ("g_MaskPow", [2.0f]), ("g_NoisePow", [1.0f]), ("g_OuterClip", [0.06f]), ("g_MiddleClip", [0.34f]), ("g_InnerClip", [0.5f]), ("g_NoiseFlame", [0.8396226f, 0.6610465f, 0.01980242f, 0.0f]), ("g_BaseFlame", [0.9339623f, 0.2580341f, 0.09251513f, 0.0f]), ("g_BaseFlameIntensity", [1.0f]), ("g_InnerFlame", [1.0f, 1.0f, 1.0f, 0.0f]), ("g_InnerFlameIntensity", [1.0f])], [("g_Tint", [0.0f, 0.0f, 0.0f, 0.0f]), ("g_TintIntensity", [0.0f]), ("g_GlowColor", [0.0f, 0.0f, 0.0f, 0.0f]), ("g_GlowIntensity", [0.0f]), ("g_StartingPoint", [0.0f]), ("g_GlowDistribution", [0.0f]), ("g_NoiseTex_ST", [1.0f, 1.0f, 0.0f, 0.0f])], [("g_Color1", [0.9150943f, 0.5309622f, 0.09927912f, 0.0f]), ("g_Color2", [1.0f, 0.02042086f, 0.0f, 0.0f]), ("g_ColorChange", [0.0f])], [("g_caustics_ST", [1.0f, 1.0f, 0.0f, 0.0f]), ("g_Mask_ST", [1.0f, 1.0f, 0.0f, 0.0f]), ("g_Step", [0.52f]), ("g_Step01", [0.0f]), ("g_FlameSpeed", [0.5f]), ("g_MaskSpeed", [0.5f]), ("g_Color1", [0.8396226f, 0.6610465f, 0.01980242f, 0.0f]), ("g_Color2", [1.0f, 1.0f, 1.0f, 0.0f]), ("g_Color1Intensity", [0.0f])], [("g_ColorTint", [0.0f, 0.0f, 0.0f, 1.0f]), ("g_Color01", [0.0f, 0.0f, 0.0f, 1.0f]), ("g_Brightness", [1.0f])], [("g_ColorTop", [1.0f, 1.0f, 1.0f, 1.0f]), ("g_ColorMid", [1.0f, 1.0f, 1.0f, 1.0f]), ("g_ColorBot", [1.0f, 1.0f, 1.0f, 1.0f]), ("g_Middle", [1.0f])], [("g_Saturation", [1.0f])], [("g_InnerColor", [0.0f, 0.0f, 0.0f, 1.0f]), ("g_OuterColor", [0.0f, 0.0f, 0.0f, 1.0f]), ("g_InnerIntensity", [2.0f])], [("g_SecondTex_ST", [1.0f, 1.0f, 0.0f, 0.0f]), ("g_Lerp", [0.0f])], [("g_Color0", [0.8301887f, 0.1839813f, 0.07440368f, 0.0f]), ("g_Color1", [0.8679245f, 0.5967166f, 0.08597365f, 0.0f]), ("g_Min", [0.4368961f]), ("g_Max", [0.4368961f]), ("g_AlphaMin", [0.0f]), ("g_AlphaMax", [0.0f]), ("g_HighlightVFX", [1.0f]), ("g_CentreVFX", [1.0f]), ("g_BrightnessColor", [1.0f, 1.0f, 1.0f, 0.0f]), ("g_HighlightPow", [0.0f]), ("g_HighlightIntensity", [0.0f])], [("g_Cutoff", [0.5f]), ("g_T1XY", [1.0f, 1.0f, 0.0f, 0.0f]), ("g_T2XY", [1.0f, 1.0f, 0.0f, 0.0f]), ("g_T1SpdXY", [0.5f, 0.2f, 0.0f, 0.0f]), ("g_T2SpdXY", [0.3f, 0.4f, 0.0f, 0.0f]), ("g_Min", [0.0f]), ("g_Max", [0.0f]), ("g_2ndColorBrightness", [1.0f]), ("g_2ndColor", [1.0f, 0.920817f, 0.0f, 0.0f]), ("g_OverAllBrightness", [1.0f]), ("g_AlphaErosion", [1.0f]), ("g_SphereClip", [1.0f]), ("g_Color0", [1.0f, 0.0f, 0.0f, 0.0f])], [("g_Tiling", [1.0f, 1.0f, 0.0f, 0.0f])], [("g_FresnelPow", [0.0f])], [("g_MainTex_ST", [1.0f, 1.0f, 0.0f, 0.0f]), ("g_Color0", [0.8301887f, 0.1839813f, 0.07440368f, 0.0f]), ("g_Color1", [0.8679245f, 0.5967166f, 0.08597365f, 0.0f]), ("g_Min", [0.4368961f]), ("g_Max", [0.4368961f]), ("g_AlphaMin", [0.0f]), ("g_HighlightVFX", [0.0f])], [("g_SmokeBlack", [0.1415094f, 0.1415094f, 0.1415094f, 0.0f]), ("g_SmokeGrey", [0.3113208f, 0.3113208f, 0.3113208f, 0.0f]), ("g_SmokeWhite", [0.4528302f, 0.4528302f, 0.4528302f, 0.0f]), ("g_StepBlackGrey", [0.42f]), ("g_StepGreyWhite", [0.97f]), ("g_ErosionMax", [0.0f]), ("g_Fire02Color", [1.0f, 0.2643778f, 0.0f, 0.0f]), ("g_Fire02Intensity", [5.0f]), ("g_Fire01Color", [1.0f, 0.2643778f, 0.0f, 0.0f]), ("g_Fire01Intensity", [5.0f]), ("g_TextureSample0_ST", [1.0f, 1.0f, 0.0f, 0.0f])], [("g_Texture_ST", [1.0f, 1.0f, 0.0f, 0.0f]), ("g_Dissolve_ST", [1.0f, 1.0f, 0.0f, 0.0f]), ("g_TextureRandomOffset", [0.0f]), ("g_TextureSharpness", [0.4f]), ("g_TextureAdjustment", [0.0f]), ("g_Texture_GradientRatio", [0.5f]), ("g_DissolveRandomOffset", [0.0f]), ("g_DissolveSharpness", [0.4f]), ("g_DissolveAdjustment", [0.5f]), ("g_Colour1", [0.0f, 0.06603397f, 0.6415094f, 1.0f]), ("g_Colour2", [1.0f, 0.0f, 0.0f, 1.0f]), ("g_ColourAdjustment", [0.0f])], [("g_Texture_ST", [1.0f, 1.0f, 0.0f, 0.0f]), ("g_Dissolve_ST", [1.0f, 1.0f, 0.0f, 0.0f]), ("g_TextureRandomOffset", [0.0f]), ("g_TextureSharpness", [0.4f]), ("g_TextureAdjustment", [0.0f]), ("g_Texture_GradientRatio", [0.5f]), ("g_DissolveRandomOffset", [0.0f]), ("g_DissolveSharpness", [0.4f]), ("g_DissolveAdjustment", [0.5f]), ("g_Colour1", [0.0f, 0.06603397f, 0.6415094f, 1.0f]), ("g_Colour2", [1.0f, 0.0f, 0.0f, 1.0f]), ("g_ColourAdjustment", [0.0f])], [("g_MainTex_ST", [1.0f, 1.0f, 0.0f, 0.0f]), ("g_TintColor", [0.5f, 0.5f, 0.5f, 0.5f]), ("g_Min", [0.0f]), ("g_Max", [1.0f])], [("g_MainTex_ST", [1.0f, 1.0f, 0.0f, 0.0f]), ("g_Color", [1.0f, 1.0f, 1.0f, 1.0f]), ("g_Emission", [1.5f]), ("g_Speed", [20.0f]), ("g_WingPower", [0.2f]), ("g_Wingmaxdown", [0.5f])]];

	// Water and effects whose vertices move in their own object's space: each renderer of one gets a copy that knows that space.
	readonly HashSet<Material> framedMoving = [];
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

		SetProperties( material, asset, data, properties, floats );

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
		if ( moves ) lock ( framedMoving ) framedMoving.Add( material );
		return material;
	}

	/// <summary>
	/// A material of one of the game's effect shaders, drawn by effect.shader as the game's shader draws it: its kind,
	/// the game's blend and culling, every value the shader has, and its pictures with their tiling, offset and size.
	/// </summary>
	Material CreateEffect( UnityAsset asset, UnityStruct data, UnityStruct properties, Dictionary<string, float> floats, string name, int kind, ShaderState state )
	{
		var material = Material.Create( name, EffectShader );
		material.SetFeature( "F_EFFECT", kind );
		// Unity's blend factors: 0 zero, 1 one, 5 the source's alpha, 10 one less it.
		float source = state.SourceBlend.Of( floats ), target = state.TargetBlend.Of( floats );
		// Translucent as the engine knows it by its feature, so that it draws with what is blended, after the sky.
		material.SetFeature( "F_TRANSLUCENT", target == 0 ? 0 : 1 );
		material.SetFeature( "F_EFFECT_BLEND", target == 0 ? 0 : target == 1 ? 1 : source == 1 ? 2 : 0 );
		material.SetFeature( "F_RENDER_BACKFACES", state.Cull.Of( floats ) == 0 ? 1 : 0 );
		material.Set( "g_flAlphaRef", -1f );
		material.Set( "g_flUnitScale", UnitsToInches );
		foreach ( var (value, setting) in EffectDefaults[kind] )
		{
			if ( setting.Length == 1 ) material.Set( value, setting[0] );
			else material.Set( value, new Vector4( setting[0], setting[1], setting[2], setting[3] ) );
		}
		SetProperties( material, asset, data, properties, floats );

		// A picture the material leaves empty is the one Unity puts there: white, black or grey.
		var pictures = EffectPictures[kind];
		for ( int i = 0; i < 4; i++ ) material.Set( $"g_tEffect{i}", Texture.White );
		var props = asset.Resolve( data.Pointer( "m_Shader" ) ).Read().Struct( "m_ParsedForm" )?.Struct( "m_PropInfo" )?.Array( "m_Props" ) ?? [];
		foreach ( UnityStruct prop in props )
		{
			int slot = Array.IndexOf( pictures, prop.String( "m_Name" ) );
			if ( slot < 0 ) continue;
			material.Set( $"g_tEffect{slot}", prop.Struct( "m_DefTexture" )?.String( "m_DefaultName" ) switch
			{
				"black" => UnityBlack,
				"grey" or "gray" => UnityGrey,
				_ => Texture.White,
			} );
		}
		foreach ( UnityStruct entry in properties.Array( "m_TexEnvs" ) )
		{
			string property = entry.String( "first" );
			var picture = entry.Struct( "second" );
			var scale = picture.Struct( "m_Scale" );
			var offset = picture.Struct( "m_Offset" );
			material.Set( $"g{property}_ST", new Vector4( scale.Float( "x" ), scale.Float( "y" ), offset.Float( "x" ), offset.Float( "y" ) ) );
			var image = picture.Pointer( "m_Texture" ).IsNull ? default : asset.Resolve( picture.Pointer( "m_Texture" ) );
			if ( !image.IsValid ) continue;
			if ( image.ClassId == ClassId.Texture2D )
			{
				var read = image.Read();
				float width = read.Int( "m_Width" ), height = read.Int( "m_Height" );
				material.Set( $"g{property}_TexelSize", new Vector4( 1 / width, 1 / height, width, height ) );
			}
			int slot = Array.IndexOf( pictures, property );
			if ( slot >= 0 && LoadTexture( image ) is { } texture ) material.Set( $"g_tEffect{slot}", texture );
		}

		// Those that move their vertices do it in their renderer's own space.
		if ( Array.IndexOf( MovingEffects, kind ) >= 0 ) lock ( framedMoving ) framedMoving.Add( material );
		return material;
	}

	// Unity's own black (clear) and grey pictures, for a slot a material leaves empty.
	static readonly Texture UnityBlack = Texture.Create( 1, 1 ).WithData( new byte[] { 0, 0, 0, 0 } ).Finish();
	static readonly Texture UnityGrey = Texture.Create( 1, 1 ).WithData( new byte[] { 128, 128, 128, 128 } ).Finish();

	/// <summary>
	/// Sets every value a material's shader has, as g and its name, from the material or else from the shader's default;
	/// colours made linear, as Unity hands them to its shaders.
	/// </summary>
	void SetProperties( Material material, UnityAsset asset, UnityStruct data, UnityStruct properties, Dictionary<string, float> floats )
	{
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
					// A vector by a name another of the game's shaders gives a single value goes by this one too.
					material.Set( "g" + property + "_Vector", new Vector4( vector.r, vector.g, vector.b, vector.a ) );
					break;
				case 2 or 3 or 5:
					material.Set( "g" + property, floats.GetValueOrDefault( property, fallback.r ) );
					break;
			}
		}
	}

	/// <summary>
	/// A water material whose vertices move in its object's own space, for the renderer placed in the model by this
	/// transform (Unity's, from the object to the model's space); any other material as it is.
	/// </summary>
	internal Material PlaceMaterial( Material material, System.Numerics.Matrix4x4 placement )
	{
		lock ( framedMoving )
		{
			if ( !framedMoving.Contains( material ) ) return material;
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
		lock ( framedMoving )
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
		var props = parsed?.Struct( "m_PropInfo" )?.Array( "m_Props" ) ?? [];
		bool Declares( string name ) => Array.Exists( props, p => ((UnityStruct)p).String( "m_Name" ) == name );
		bool pushed = pass?.String( "m_Name" ) == "ExtraPrePass" && Declares( "_OutlineColor" );
		// Where the first pass only outlines, the mesh is drawn as the next one says.
		var body = pass;
		if ( pushed && ((UnityStruct)parsed.Array( "m_SubShaders" )[0]).Array( "m_Passes" ) is { Length: > 1 } drawn )
		{
			body = ((UnityStruct)drawn[1]).Struct( "m_State" );
			blend = body?.Struct( "rtBlend0" );
		}
		var state = new ShaderState( parsed?.String( "m_Name" ) ?? "",
			Setting.Read( blend, "srcBlend", 1 ), Setting.Read( blend, "destBlend", 0 ), Setting.Read( body, "zWrite", 1 ), Setting.Read( body, "culling", 2 ) )
		{ MarksStencil = marks, Outlined = outlined, PushedOutline = pushed, Thickened = Declares( "_OutlineThickness" ),
			WritesNoColour = blend?.Struct( "colMask" )?.Float( "val" ) == 0 };
		lock ( shaderStates ) return shaderStates[shader] = state;
	}

	sealed class MaterialLoader( UnityAsset asset ) : ResourceLoader<UnityGameMount>
	{
		protected override object Load() => Host.LoadMaterial( asset, Path );
	}
}
