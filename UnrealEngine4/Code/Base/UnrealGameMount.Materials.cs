using Sandbox;
using Sandbox.Mounting;
using System;
using System.Linq;
using System.Collections.Generic;
using UnrealEngine4.Formats;

namespace UnrealEngine4.Base;

public abstract partial class UnrealGameMount
{
	const string SurfaceShader = "shaders/ue4/surface.shader";

	readonly Dictionary<string, Material> materials = new( StringComparer.OrdinalIgnoreCase );
	internal readonly Dictionary<string, UnrealMaterial> masters = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>
	/// The paint that keeps a material of two layers to its first, for a mesh that is not painted for it; none for
	/// a material of one layer.
	/// </summary>
	internal byte? FirstLayerPaint( string path )
	{
		if ( path is null ) return null;
		lock ( painted )
		{
			if ( painted.TryGetValue( path, out var known ) ) return known;
		}
		byte? first = null;
		try
		{
			if ( Content.Find( path ) is { } export && FindInputs( UnrealMaterial.Read( export, masters ) ) is { Color2: not null } inputs ) first = inputs.LayerFlipped ? (byte)255 : (byte)0;
		}
		catch ( Exception )
		{
		}
		lock ( painted ) painted[path] = first;
		return first;
	}

	readonly Dictionary<string, byte?> painted = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>
	/// The material at an object path. Made once, however many meshes use it, and named by its place
	/// in the mount: a scene saved with it finds it again by that.
	/// </summary>
	internal Material LoadMaterial( string path )
	{
		if ( path is null ) return null;
		lock ( materials )
		{
			if ( materials.TryGetValue( path, out var loaded ) ) return loaded;
		}

		Material material = null;
		if ( Content.Find( path ) is { } export ) material = CreateMaterial( UnrealMaterial.Read( export, masters ), ResourceUri( path, "vmat" ) );
		lock ( materials )
		{
			if ( materials.TryGetValue( path, out var loaded ) ) return loaded;
			return materials[path] = material;
		}
	}

	/// <summary>
	/// Which of a material's texture parameters feeds each input of a surface, and from which channel.
	/// </summary>
	protected internal enum LayerSource { Alpha, Red, Up }

	protected sealed class SurfaceInputs
	{
		public string Color, Normal, Emission;
		public (string Texture, int Channel) Roughness, Metalness, Occlusion, Opacity;

		/// <summary>Where the surface gives off its light: one channel of a packed map, over whatever colour its glow is.</summary>
		public (string Texture, int Channel) Glow;

		/// <summary>
		/// A second layer of surface lying over the first where the mesh's vertices are painted for it: its
		/// pictures, its tint and how many times its textures repeat.
		/// </summary>
		public string Color2, Normal2;
		public (string Texture, int Channel) Roughness2;
		public Color Tint2 = global::Color.White;
		public Vector2 Repeat2 = Vector2.One;

		/// <summary>A map of heights the second layer reaches last where it is lowest, or first where it is turned over.</summary>
		public (string Texture, int Channel) LayerMap;
		public bool LayerMapInverted;

		/// <summary>
		/// Whether the second layer lies where the vertices' paint is least, not most, and whether the vertices'
		/// colour shades the surface besides.
		/// </summary>
		public bool LayerFlipped, LayerShaded;
		/// <summary>Whether there is a second layer though it has no picture: one of a single colour, its tint.</summary>
		public bool LayerPlain;
		/// <summary>What says where the second layer lies: the vertices' alpha, their red, or how far the surface faces up.</summary>
		public LayerSource LayerBy;
		/// <summary>For a layer on what faces up: how much of it, moved by how much, and how sharp its edge.</summary>
		public Vector3 LayerSlope = new( 1, 0, 1 );
		/// <summary>How far across the world the second layer's pictures repeat, in Unreal's units; none if they follow the mesh.</summary>
		public float LayerWorldRepeat;

		/// <summary>How sharply a glow fades where its surface turns away from the eye; not at all at nought.</summary>
		public float Facing;

		/// <summary>What is added to the vertices' paint, and the range it is spread over.</summary>
		public float LayerBias;
		public float LayerRange = 1;

		/// <summary>How much more or less than its picture each layer's colour is saturated: none at nought, grey at one under.</summary>
		public float Saturation, Saturation2;

		/// <summary>A mask over the whole surface, and the colour of the coat it lays over the rest.</summary>
		public (string Texture, int Channel) Blend;
		public Color BlendTint = new( 1, 1, 1 );

		/// <summary>How many times the surface's textures repeat across its uv.</summary>
		public Vector2 Repeat = Vector2.One;

		/// <summary>How many times the coat's mask repeats across the surface: once, laid over the whole of it, unless said.</summary>
		public Vector2 BlendRepeat = Vector2.One;

		/// <summary>Whether the surface gives off its own colour, unlit, where the material's own word on it is to be overruled.</summary>
		public bool? Unlit;

		/// <summary>The colour the surface is, where its game's own material says so in a way of its own.</summary>
		public Color? Tint;

		/// <summary>How far the textures run across the surface each second.</summary>
		public Vector2 Scroll;
		/// <summary>
		/// A colour the surface is multiplied by that changes across the world: a picture laid over the ground, the
		/// colour where it is dark and where it is light, and how far it runs before repeating, in Unreal's units.
		/// </summary>
		public (string Texture, int Channel) Vary;
		public Color VaryLow = global::Color.White, VaryHigh = global::Color.White;
		public float VaryLength = 1000;
		/// <summary>How far a see-through surface with no map of it hides what is behind, where its kind says.</summary>
		public float? Alpha;
		/// <summary>The light a surface with no picture of it gives off all over.</summary>
		public Color? Shine;
		/// <summary>How much of its normal map's relief the surface keeps.</summary>
		public float Relief = 1;
		/// <summary>How rough a surface with no map of its roughness is, where its kind says.</summary>
		public float? Smoothness;

		/// <summary>A colour the whole surface is washed toward, and how far: none of the way to all of it.</summary>
		public Color Wash = new( 1, 1, 1 );
		public float WashAmount;
	}

	/// <summary>
	/// Picks a material's surface inputs by the names its master gives its parameters. A game whose
	/// masters name or pack theirs another way overrides this.
	/// </summary>
	private protected virtual SurfaceInputs FindInputs( UnrealMaterial material )
	{
		string[] colorNames = ["Diffuse Map", "Albedo", "Albedo Map", "Color map", "Color01", "Albedo - Map", "Diffuse", "Color", "BaseColor", "Base Color", "Base_Color", "ColorMap", "Texture"];
		string[] normalNames = ["Normal Map", "Normal", "Normal01", "Normal_Map", "Normals - Map", "NormalMap", "Normal_01"];
		string[] roughnessNames = ["Roughness Map", "Roughness", "Roughness - Map"];
		string[] metalnessNames = ["Metal Map", "Metallic", "Metalness Map", "Metallic - Map"];
		var inputs = new SurfaceInputs();

		// What an instance set itself comes before what the master leaves in place: a master names more
		// textures than any one of its instances uses.
		foreach ( bool own in new[] { true, false } )
		{
			inputs.Color ??= First( material, own, colorNames ) ?? Like( material, own, ["albedo", "diffuse", "basecolor", "base_color", "color"], ["mask", "emissive", "tint", "detail", "ramp", "gradient", "noise"] );
			inputs.Normal ??= First( material, own, normalNames ) ?? Like( material, own, ["normal", "_nm", "noraml"], ["detail", "wave", "distortion", "gradient", "mask"] );
			inputs.Emission ??= First( material, own, "Emissive Map", "Emissive", "Emissive_Map", "EmissiveMap" );

			// Packed maps are named for their channels in order: ORM is occlusion, roughness, metalness.
			if ( own && First( material, own, "ORM", "ORM01", "ARME Map", "RMSE_Map" ) is { } packed && !(packed == "ARME Map" && material.Switches.TryGetValue( "useARME_PBR", out bool packs ) && !packs) )
			{
				string letters = packed.Split( ' ', '_' )[0].TrimEnd( '0', '1' );
				for ( int channel = 0; channel < letters.Length; channel++ )
				{
					switch ( letters[channel] )
					{
						case 'O' or 'A': inputs.Occlusion = (packed, channel); break;
						case 'R': inputs.Roughness = (packed, channel); break;
						case 'M': inputs.Metalness = (packed, channel); break;
						case 'E': inputs.Glow = (packed, channel); break;
					}
				}
			}

			if ( inputs.Roughness.Texture is null && (First( material, own, roughnessNames ) ?? Like( material, own, ["rough"], ["detail", "mask"] )) is { } roughness ) inputs.Roughness = (roughness, 0);
			if ( inputs.Metalness.Texture is null && (First( material, own, metalnessNames ) ?? Like( material, own, ["metal"], ["detail", "mask", "cube"] )) is { } metalness ) inputs.Metalness = (metalness, 0);
			if ( inputs.Opacity.Texture is null && First( material, own, "OpacityMask", "Opacity Mask", "Opacity Map", "Alpha" ) is { } opacity ) inputs.Opacity = (opacity, 0);

			// Between the two, what the master's own graph wires into each input.
			if ( own ) FromGraph( material, inputs );
		}

		// A see-through material with one texture to its name is shaped by that texture: by its alpha if it has one, or else its red.
		if ( inputs.Color is null && inputs.Opacity.Texture is null && (material.IsTranslucent || material.BlendMode == "BLEND_Additive") )
		{
			string only = null;
			int shown = 0;
			foreach ( var (name, path) in material.Textures )
			{
				if ( path.Contains( "Noise", StringComparison.OrdinalIgnoreCase ) ) continue;
				only = name;
				shown++;
			}
			if ( shown == 1 )
			{
				// One without an alpha is a mask in each channel, and no picture.
				bool picture = HasAlpha( material.Textures[only] );
				if ( picture ) inputs.Color = only;
				inputs.Opacity = (only, picture ? 3 : 0);
			}
		}

		// A master with no parameters for them samples its textures directly.
		if ( inputs.Color is null )
		{
			inputs.Color = Sampled( material, "SAMPLERTYPE_Color", ["_C", "_D", "_BC", "_Albedo", "_Diffuse", "_Color", "_BaseColor"] );
			if ( inputs.Color is not null )
			{
				inputs.Normal ??= Sampled( material, "SAMPLERTYPE_Normal", ["_N", "_Normal"] );
				if ( inputs.Roughness.Texture is null && Sampled( material, "SAMPLERTYPE_LinearGrayscale", ["_R", "_Roughness"] ) is { } rough ) inputs.Roughness = (rough, 0);
			}
		}

		// A picture cuts its own shape only if it was saved with one: a master may be cut by something it works out,
		// a character's dissolving away for one, and its picture then has no alpha to read.
		if ( inputs.Opacity.Texture is null && inputs.Color is not null && (material.IsMasked || material.IsTranslucent) && HasAlpha( material.Textures.GetValueOrDefault( inputs.Color ) ?? inputs.Color ) ) inputs.Opacity = (inputs.Color, 3);

		// A cut-out with no word of its shape and one picture sampled is cut by that picture: by its alpha, or its red
		// where it has none and is named a mask.
		if ( inputs.Opacity.Texture is null && material.IsMasked )
		{
			string only = null;
			int sampled = 0;
			foreach ( var (texture, kind) in material.Samples )
			{
				if ( kind == "SAMPLERTYPE_Normal" || texture == only || texture.Contains( "Noise", StringComparison.OrdinalIgnoreCase ) ) continue;
				only = texture;
				sampled++;
			}
			if ( sampled == 1 && HasAlpha( only ) ) inputs.Opacity = (only, 3);
			else if ( sampled == 1 && only.Contains( "Mask", StringComparison.OrdinalIgnoreCase ) ) inputs.Opacity = (only, 0);
		}

		// One whose shape is the alpha of a picture it samples for colour, and which names no other, is that picture.
		if ( inputs.Color is null && inputs.Opacity is { Texture: { } shape, Channel: 3 } && material.Samples.Exists( sample => sample.Texture == shape && sample.Sampler == "SAMPLERTYPE_Color" ) )
		{
			inputs.Color = shape;

			// And one that pulses its light is lit by nothing but itself: a flame.
			if ( inputs.Unlit is null && inputs.Emission is null && material.Scalars.Keys.Any( name => name.StartsWith( "Emissive", StringComparison.OrdinalIgnoreCase ) ) ) inputs.Unlit = true;
		}

		// A see-through material with nothing in it at all is there to draw nothing.
		if ( material.BlendMode == "BLEND_Translucent" && material.Textures.Count == 0 && material.Samples.Count == 0 && material.Vectors.Count == 0 && material.Scalars.Count == 0 ) inputs.Alpha = 0;

		// One with no colour to its name but the light it gives off is dark but for that light.
		if ( inputs.Color is null && inputs.Emission is null && inputs.Tint is null && material.Textures.Count == 0 && material.Samples.Count == 0 && Colored( material ) is null
			&& Vector( material, "Emissive", "Emissive Color", "EmissiveColor" ) is { } lit )
		{
			float power = Scalar( material, "EmissivePower", "Emissive Power", "Emissive Strength", "Emissive Intensity" ) ?? 1;
			inputs.Tint = Color.Black;
			inputs.Shine = new Color( lit.r * power, lit.g * power, lit.b * power );
		}
		return inputs;
	}

	/// <summary>
	/// Fills the inputs still open from the wires of the master's graph: the parameter at the end of a wire,
	/// as the material has it set, or the texture the master samples there itself.
	/// </summary>
	static void FromGraph( UnrealMaterial material, SurfaceInputs inputs )
	{
		string At( string input, out int channel )
		{
			channel = 0;
			if ( !material.Graph.TryGetValue( input, out var source ) ) return null;
			channel = Math.Max( source.Channel, 0 );
			return source.Parameter is not null && material.Textures.ContainsKey( source.Parameter ) ? source.Parameter : source.Texture;
		}

		inputs.Color ??= At( "BaseColor", out _ );
		inputs.Normal ??= At( "Normal", out _ );
		inputs.Emission ??= At( "EmissiveColor", out _ );
		if ( inputs.Roughness.Texture is null && At( "Roughness", out int rough ) is { } roughness ) inputs.Roughness = (roughness, rough);
		if ( inputs.Metalness.Texture is null && At( "Metallic", out int metal ) is { } metalness ) inputs.Metalness = (metalness, metal);
		if ( inputs.Occlusion.Texture is null && At( "AmbientOcclusion", out int shade ) is { } occlusion ) inputs.Occlusion = (occlusion, shade);
		string through = material.IsTranslucent ? "Opacity" : material.IsMasked ? "OpacityMask" : null;
		if ( through is not null && inputs.Opacity.Texture is null && At( through, out int alpha ) is { } opacity ) inputs.Opacity = (opacity, alpha);
	}

	/// <summary>
	/// The first texture the master samples through one kind of sampler whose name ends as textures of a kind do.
	/// </summary>
	static string Sampled( UnrealMaterial material, string sampler, string[] endings )
	{
		foreach ( var (texture, kind) in material.Samples )
		{
			if ( kind != sampler ) continue;
			string name = texture[(texture.LastIndexOf( '.' ) + 1)..];
			if ( Array.Exists( endings, e => name.EndsWith( e, StringComparison.OrdinalIgnoreCase ) ) ) return texture;
		}
		return null;
	}

	/// <summary>
	/// The first of some names that is a texture parameter of the material: one an instance set, or one the master left in place.
	/// </summary>
	static string First( UnrealMaterial material, bool own, params string[] names )
	{
		foreach ( var name in names )
			if ( material.Textures.ContainsKey( name ) && material.Inherited.Contains( name ) != own ) return name;
		return null;
	}

	/// <summary>
	/// The texture parameter whose name holds one of some words and none of some others: the first by name,
	/// so the same material always gets the same one.
	/// </summary>
	static string Like( UnrealMaterial material, bool own, string[] words, string[] unless )
	{
		string found = null;
		foreach ( var name in material.Textures.Keys )
		{
			if ( material.Inherited.Contains( name ) == own ) continue;
			if ( !Array.Exists( words, w => name.Contains( w, StringComparison.OrdinalIgnoreCase ) ) ) continue;
			if ( Array.Exists( unless, w => name.Contains( w, StringComparison.OrdinalIgnoreCase ) ) ) continue;

			// A noise texture under any name is there to be scrolled and mixed, not shown.
			if ( material.Textures[name].Contains( "Noise", StringComparison.OrdinalIgnoreCase ) ) continue;
			if ( found is null || string.CompareOrdinal( name, found ) < 0 ) found = name;
		}
		return found;
	}

	static float? Scalar( UnrealMaterial material, params string[] names )
	{
		foreach ( var name in names )
			if ( material.Scalars.TryGetValue( name, out var value ) ) return value;
		return null;
	}

	static Color? Vector( UnrealMaterial material, params string[] names )
	{
		foreach ( var name in names )
			if ( material.Vectors.TryGetValue( name, out var value ) ) return value;
		return null;
	}

	/// <summary>
	/// The colour of a material that takes its surface from colours alone: the first, by name, of its
	/// colour parameters that isn't one for light, sky or glow.
	/// </summary>
	static Color? Colored( UnrealMaterial material )
	{
		string[] words = ["color", "albedo", "diffuse"];
		string[] unless = ["emissive", "glow", "foam", "sun", "halo", "subsurface", "specular", "light", "horizon", "zenith", "sky", "fog", "rim", "shadow", "fresnel", "outline"];
		string found = null;
		foreach ( var name in material.Vectors.Keys )
		{
			if ( !Array.Exists( words, w => name.Contains( w, StringComparison.OrdinalIgnoreCase ) ) ) continue;
			if ( Array.Exists( unless, w => name.Contains( w, StringComparison.OrdinalIgnoreCase ) ) ) continue;
			if ( found is null || string.CompareOrdinal( name, found ) < 0 ) found = name;
		}

		// Colours named as parts of one thing, as a waterfall's body and its streaks are, are that thing's between them.
		if ( found is not null && found.IndexOf( " - ", StringComparison.Ordinal ) is > 0 and var dash )
		{
			string group = found[..(dash + 3)];
			var sum = Vector3.Zero;
			int count = 0;
			foreach ( var (name, color) in material.Vectors )
			{
				if ( !name.StartsWith( group, StringComparison.OrdinalIgnoreCase ) || !Array.Exists( words, w => name.Contains( w, StringComparison.OrdinalIgnoreCase ) ) ) continue;
				if ( Array.Exists( unless, w => name.Contains( w, StringComparison.OrdinalIgnoreCase ) ) ) continue;
				sum += new Vector3( color.r, color.g, color.b );
				count++;
			}
			if ( count > 1 ) return new Color( sum.x / count, sum.y / count, sum.z / count );
		}
		// Failing those, the colour of the thing itself, by what masters without a plain colour call theirs.
		if ( found is null )
		{
			foreach ( var name in material.Vectors.Keys )
			{
				if ( !name.EndsWith( "Base", StringComparison.OrdinalIgnoreCase ) && !name.EndsWith( "Tips", StringComparison.OrdinalIgnoreCase ) ) continue;
				if ( found is null || string.CompareOrdinal( name, found ) < 0 ) found = name;
			}
		}

		// Said as a colour that may be missing: a bare null would be read as the text of one.
		if ( found is null ) return null;
		return material.Vectors[found];
	}

	// How much of the light a leaf lets through is seen in its colour.
	const float Translucence = 0.5f;

	Material CreateMaterial( UnrealMaterial source, string name )
	{
		var material = Material.Create( name, SurfaceShader );
		var inputs = FindInputs( source );
		material.SetFeature( "F_ALPHA_TEST", source.IsMasked ? 1 : 0 );
		bool additive = source.BlendMode == "BLEND_Additive";
		material.SetFeature( "F_TRANSLUCENT", source.IsTranslucent && !additive ? 1 : 0 );
		material.SetFeature( "F_ADDITIVE_BLEND", additive ? 1 : 0 );
		material.SetFeature( "F_RENDER_BACKFACES", source.TwoSided ? 1 : 0 );
		material.Set( "g_flAlphaReference", source.OpacityClip );
		material.Set( "g_flUnlit", (inputs.Unlit ?? source.IsUnlit) ? 1f : 0f );
		material.Set( "g_flAdditive", additive ? 1f : 0f );

		// A surface with no colour texture is the colour its material names; one that only adds light starts from black.
		var tint = inputs.Tint ?? Vector( source, "Tint Color", "Color Tint", "Tint", "Albedo Tint", "AlbedoMultiplier", "Albedo - Tint", "Diffuse_Tint" );

		// A colour named as its texture is, less the word for a texture, is what that texture is multiplied by.
		if ( tint is null && inputs.Color is { } pictured )
		{
			foreach ( string word in new[] { " - Texture", " Texture", " - Map", " Map" } )
			{
				if ( !pictured.EndsWith( word, StringComparison.OrdinalIgnoreCase ) ) continue;
				tint = Vector( source, pictured[..^word.Length] );
				break;
			}
		}

		// Or by the colour that adjusts it: "Color", "Color Adjustments".
		if ( inputs.Color is { } adjusted ) tint ??= Vector( source, $"{adjusted} Adjustments" );

		// A picture shaded from one colour at its heart to another at its edge takes the colour between them.
		if ( tint is null && Vector( source, "Color_In", "Color In", "Inner Color" ) is { } inner && Vector( source, "Color_Out", "Color Out", "Outer Color" ) is { } outer )
			tint = new Color( (inner.r + outer.r) * 0.5f, (inner.g + outer.g) * 0.5f, (inner.b + outer.b) * 0.5f );
		if ( inputs.Color is null ) tint ??= Vector( source, "Color", "BaseColor", "Base Color", "Diffuse Color", "Albedo Color" ) ?? Colored( source ) ?? (additive ? Color.Black : new Color( 0.5f, 0.5f, 0.5f ));
		var color = tint ?? Color.White;

		// Leaves and the like, coloured by colours alone, show the light that comes through them as well: half of it,
		// seen from every side.
		if ( inputs.Color is null && source.ShadingModel is "MSM_TwoSidedFoliage" or "MSM_Subsurface" && Vector( source, "SSS", "Subsurface - Color", "SubsurfaceColor", "Subsurface Color" ) is { } through )
			color = new Color( color.r + through.r * Translucence, color.g + through.g * Translucence, color.b + through.b * Translucence );
		material.Set( "g_vTint", new Vector3( color.r, color.g, color.b ) );
		material.Set( "g_flOpacityValue", source.IsTranslucent ? Math.Clamp( inputs.Alpha ?? Scalar( source, "Opacity" ) ?? 1, 0, 1 ) : 1 );
		material.Set( "g_flRoughnessValue", inputs.Smoothness ?? Scalar( source, "Roughness" ) ?? 0.5f );
		material.Set( "g_flMetalnessValue", Scalar( source, "Metallic", "Metalness", "Metal" ) ?? 0 );
		var shine = inputs.Shine ?? Color.Black;
		material.Set( "g_vShine", new Vector3( shine.r, shine.g, shine.b ) );
		var glow = Vector( source, "Emissive Color", "Emissive Tint", "EmissiveColor" ) ?? Color.White;
		material.Set( "g_vEmissionScale", new Vector3( glow.r, glow.g, glow.b ) * (Scalar( source, "Emissive Strength", "Emissive Intensity", "Emissive Power", "EmissiveStrength" ) ?? 1) );

		// A map a master reads in a branch of its graph is left unread where that branch was left out: the
		// surface is then as metallic or as rough as its numbers say, and as flat as its mesh.
		foreach ( var (flag, on) in source.Switches )
		{
			if ( on ) continue;
			switch ( flag.Replace( " ", "" ).Replace( "_", "" ).Replace( "/", "" ).ToLowerInvariant() )
			{
				case "metallic" or "ismetallic" or "metalnessonoff": inputs.Metalness = default; break;
				case "roughness" or "roughnessonoff": inputs.Roughness = default; break;
				case "normals" or "normalonoff": inputs.Normal = null; break;
			}
		}

		// How many times a master repeats its textures, where it has one number for it or one each way.
		if ( inputs.Repeat == Vector2.One )
		{
			if ( Scalar( source, "Tiling", "Base Tiling" ) is { } tiles && tiles > 0 ) inputs.Repeat = new Vector2( tiles, tiles );
			else if ( Scalar( source, "Tile U" ) is { } across && Scalar( source, "Tile V" ) is { } down && across > 0 && down > 0 ) inputs.Repeat = new Vector2( across, down );
		}

		Bind( material, source, "Color", inputs.Color, 0 );
		Bind( material, source, "Normal", inputs.Normal, 0 );
		// A master whose glow is a branch of its graph gives off none where that branch was left out.
		foreach ( var (flag, on) in source.Switches )
			if ( !on && flag.Replace( " ", "" ).Replace( "_", "" ).ToLowerInvariant() is "useemissive" or "emissive" or "useemission" or "enableemissive" or "hasemissive" ) (inputs.Emission, inputs.Glow) = (null, default);
		// Light given off is a colour: a texture of plain values under an emissive name is a mask for something else.
		if ( inputs.Emission is not null && source.Textures.TryGetValue( inputs.Emission, out var glowing ) && !IsSrgb( glowing ) ) inputs.Emission = null;

		// Nor is the texture the master cuts the surface's shape from: a blade of grass named as glowing is its outline.
		if ( inputs.Emission is not null && source.Textures.TryGetValue( inputs.Emission, out var lit ) )
		{
			foreach ( string cut in new[] { "OpacityMask", "Opacity" } )
				if ( source.Graph.TryGetValue( cut, out var mask ) && string.Equals( mask.Texture, lit, StringComparison.OrdinalIgnoreCase ) ) inputs.Emission = null;
		}
		Bind( material, source, "Emission", inputs.Emission, 0 );
		Bind( material, source, "Glow", inputs.Glow.Texture, inputs.Glow.Channel );

		material.Set( "g_flLayered", inputs.Color2 is null && !inputs.LayerPlain ? 0f : 1f );
		material.Set( "g_vTint2", new Vector3( inputs.Tint2.r, inputs.Tint2.g, inputs.Tint2.b ) );
		material.Set( "g_vUvScale2", inputs.Repeat2 );
		material.Set( "g_vLayerShape", new Vector3( inputs.LayerBias, inputs.LayerRange, inputs.LayerMapInverted ? 1 : 0 ) );
		material.Set( "g_vLayerPaint", new Vector4( inputs.LayerFlipped ? 1 : 0, inputs.LayerShaded ? 1 : 0, (int)inputs.LayerBy, inputs.LayerWorldRepeat * Scale ) );
		material.Set( "g_vLayerSlope", inputs.LayerSlope );
		material.Set( "g_flFacingFade", inputs.Facing );
		material.Set( "g_flSaturation", inputs.Saturation );
		material.Set( "g_flSaturation2", inputs.Saturation2 );
		Bind( material, source, "Color2", inputs.Color2, 0 );
		Bind( material, source, "Normal2", inputs.Normal2, 0 );
		Bind( material, source, "Roughness2", inputs.Roughness2.Texture, inputs.Roughness2.Channel );
		Bind( material, source, "LayerMap", inputs.LayerMap.Texture, inputs.LayerMap.Channel );
		Bind( material, source, "Roughness", inputs.Roughness.Texture, inputs.Roughness.Channel );
		Bind( material, source, "Metalness", inputs.Metalness.Texture, inputs.Metalness.Channel );
		Bind( material, source, "Occlusion", inputs.Occlusion.Texture, inputs.Occlusion.Channel );
		Bind( material, source, "Opacity", inputs.Opacity.Texture, inputs.Opacity.Channel );
		Bind( material, source, "Blend", inputs.Blend.Texture, inputs.Blend.Channel );
		Bind( material, source, "Vary", inputs.Vary.Texture, inputs.Vary.Channel );
		material.Set( "g_vVaryLow", new Vector3( inputs.VaryLow.r, inputs.VaryLow.g, inputs.VaryLow.b ) );
		material.Set( "g_vVaryHigh", new Vector3( inputs.VaryHigh.r, inputs.VaryHigh.g, inputs.VaryHigh.b ) );
		material.Set( "g_flVaryLength", MathF.Max( inputs.VaryLength * Scale, 0.01f ) );
		material.Set( "g_vBlendTint", new Vector3( inputs.BlendTint.r, inputs.BlendTint.g, inputs.BlendTint.b ) );
		material.Set( "g_flBlendRoughness", Scalar( source, "Roughness" ) ?? 1 );
		material.Set( "g_vUvScale", inputs.Repeat );
		material.Set( "g_vUvScroll", inputs.Scroll );
		material.Set( "g_flNormalStrength", inputs.Relief );
		material.Set( "g_vBlendScale", inputs.BlendRepeat );
		material.Set( "g_vWash", new Vector3( inputs.Wash.r, inputs.Wash.g, inputs.Wash.b ) );
		material.Set( "g_flWashAmount", inputs.WashAmount );
		return material;
	}

	/// <summary>
	/// Gives one input of the surface shader its texture, saying which channel to read and whether
	/// the texture holds sRGB.
	/// </summary>
	void Bind( Material material, UnrealMaterial source, string input, string parameter, int channel )
	{
		// An input is named by a parameter of the material, or by the path of a texture its master samples.
		// An input left unused says so: a value never set is not zero to the shader.
		material.Set( $"g_v{input}Use", new Vector2( 0, 0 ) );
		if ( parameter is null ) return;
		if ( !source.Textures.TryGetValue( parameter, out var path ) ) path = parameter.StartsWith( '/' ) ? parameter : null;
		if ( path is null || LoadTexture( path ) is not { } texture ) return;
		material.Set( $"g_t{input}Texture", texture );
		// The use: 1 marks a texture bound, 2 one holding sRGB.
		material.Set( $"g_v{input}Use", new Vector2( IsSrgb( path ) ? 2 : 1, channel ) );
	}

	/// <summary>
	/// A decal: a picture thrown onto whatever lies within its box, along the box's length. Its picture is its
	/// material's colour texture, with the material's normals and tint; a material that draws its decal with no
	/// picture, from its graph alone, has nothing to throw.
	/// </summary>
	void PlaceDecal( GameObject parent, UnrealLevel.Placed placed )
	{
		if ( !placed.Properties.Bool( "bVisible", true ) ) return;
		if ( placed.Properties.Object( "DecalMaterial" ).Path is not { } path || Content.Find( path ) is not { } export ) return;
		var source = UnrealMaterial.Read( export, masters );
		var inputs = FindInputs( source );

		// A decal's master often samples its one picture without naming it.
		string picture = inputs.Color;
		if ( picture is null )
			foreach ( var (texture, sampler) in source.Samples )
				if ( picture is null && sampler == "SAMPLERTYPE_Color" ) picture = texture;
		if ( picture is null ) return;
		if ( !source.Textures.TryGetValue( picture, out var colour ) ) colour = picture.StartsWith( '/' ) ? picture : null;
		if ( colour is null || LoadTexture( colour ) is not { } drawn ) return;

		var definition = new DecalDefinition
		{
			ColorTexture = drawn,
			Width = 1,
			Height = 1,
			Tint = Vector( source, "Tint Color", "Color Tint", "Tint", "Albedo Tint", "Color" ) is { } tint ? tint.WithAlpha( 1 ) : Color.White,
			BlendMode = source.BlendMode switch
			{
				"BLEND_Modulate" => Sandbox.Rendering.DecalBlendMode.Multiply,
				"BLEND_Additive" => Sandbox.Rendering.DecalBlendMode.Additive,
				_ => Sandbox.Rendering.DecalBlendMode.Alpha
			},
			// Kept in the scene it is placed in: it is no file of its own.
			EmbeddedResource = new Sandbox.Resources.EmbeddedResource { ResourceCompiler = "embed" }
		};
		if ( inputs.Normal is not null && source.Textures.TryGetValue( inputs.Normal, out var bumps ) && LoadTexture( bumps ) is { } normal ) definition.NormalTexture = normal;

		// The box is given by half its size: its length is the way the decal is thrown.
		var go = Stand( parent, placed );
		var size = placed.Properties.Vector( "DecalSize", new Vector3( 128, 256, 256 ) ) * 2 * Scale;
		var decal = go.AddComponent<Decal>();
		decal.Decals = [definition];
		decal.Depth = size.x;
		decal.Size = new Vector2( size.y, size.z );
		decal.Rotation = 0;
	}

	sealed class MaterialLoader( string source ) : ResourceLoader<UnrealGameMount>
	{
		protected override object Load() => Host.LoadMaterial( source );
	}
}
