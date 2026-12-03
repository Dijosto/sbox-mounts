using Cyberpunk2077.Red;
using System.Collections.Concurrent;

namespace Cyberpunk2077;

/// <summary>
/// Converts game materials (.mi instances, and .mt/.remt templates referenced directly) to materials using
/// <c>shaders/cyberpunk2077.shader</c>. Describing a material is thread-safe; building one must happen on the
/// main thread, like everything that creates materials. Materials are shared and freed through the mount's
/// <see cref="MaterialCache"/>.
/// </summary>
internal static class MaterialConverter
{
	public const string ShaderPath = "shaders/cyberpunk2077.shader";
	public const string MultilayerShaderPath = "shaders/cyberpunk2077_multilayer.shader";
	public const string InteriorShaderPath = "shaders/cyberpunk2077_interior.shader";

	/// <summary>
	/// How far overlays are pulled towards the camera, as a share of their distance: 2 mm at 10 m. Enough to win
	/// against the surface under them however the depth rounds, too little to show through anything in front.
	/// </summary>
	const float OverlayDepthPull = 0.0002f;

	/// <summary>
	/// The multilayer shader's parameters for one layer.
	/// </summary>
	sealed record LayerParameters( string Color, string Normal, string Roughness, string Metalness, string Uv, string Tint,
		string RoughnessLevels, string MetalnessLevels, string Params, string Microblend, string MicroblendUv, string MicroblendParams );

	static readonly string[] Samplers = ["g_tColor", "g_tNormal", "g_tRoughness", "g_tMetalness", "g_tEmissive", "g_tOpacity", "g_tMask", "g_tGradient"];
	static readonly string[] InteriorSamplers = ["g_tRooms", "g_tFurniture", "g_tCurtains", "g_tGlass", "g_tDistricts"];

	static readonly LayerParameters[] Layers = Enumerable.Range( 0, Multilayer.MaxLayers )
		.Select( i => new LayerParameters( $"g_tLayerColor{i}", $"g_tLayerNormal{i}", $"g_tLayerRoughness{i}", $"g_tLayerMetalness{i}",
			$"g_vLayerUv{i}", $"g_vLayerTint{i}", $"g_vLayerRoughness{i}", $"g_vLayerMetalness{i}", $"g_vLayerParams{i}",
			$"g_tLayerMicroblend{i}", $"g_vLayerMicroblendUv{i}", $"g_vLayerMicroblend{i}" ) )
		.ToArray();

	/// <summary>
	/// Descriptions of material resources by depot hash: many meshes reference the same ones.
	/// </summary>
	static readonly ConcurrentDictionary<ulong, MaterialDescription> Descriptions = new();

	/// <summary>
	/// One material per shader and feature set, which every other is a copy of. Creating a material sets up its
	/// shader from scratch, about a millisecond each time; copying one that's set up takes a twentieth of that.
	/// </summary>
	static readonly Dictionary<(string Shader, bool Translucent, bool AlphaTest, bool TwoSided, bool ClearCoat), Material> Templates = [];

	static int _translucentMaterials;

	static readonly object BuildLock = new();
	static Texture _flatNormal;
	static Texture _emptyMasks;
	static Material _fallback;

	/// <summary>
	/// Thread-safe. Parses a material resource and its whole base chain.
	/// </summary>
	public static MaterialDescription Describe( GameMount mount, RedResourceRef resource )
	{
		return Descriptions.GetOrAdd( resource.Hash, _ =>
		{
			if ( !mount.Archives.Contains( resource.Hash ) ) throw new FileNotFoundException( $"Material {resource} isn't in the archives." );

			return MaterialMapping.Describe( mount, MaterialParameters.Resolve( mount, resource ) );
		} );
	}

	/// <summary>
	/// Thread-safe. Describes a material instance embedded in another resource, such as a mesh's local materials.
	/// </summary>
	public static MaterialDescription Describe( GameMount mount, RedObject material )
	{
		return MaterialMapping.Describe( mount, MaterialParameters.Resolve( mount, material ) );
	}

	/// <summary>
	/// Main thread. The material samples the textures held in <paramref name="textures"/>: one that isn't there is
	/// drawn as if the material had none.
	/// </summary>
	/// <param name="gradient">The texture made of <see cref="MaterialDescription.GradientPixels"/>, when there are any.</param>
	public static Material Build( TextureCache textures, MaterialDescription description, Texture gradient = null )
	{
		if ( description.Multilayer is { } multilayer ) return BuildMultilayer( textures, description, multilayer );
		if ( description.Interior is { } interior ) return BuildInterior( textures, description, interior );

		var alphaTest = description.AlphaTest > 0 && !description.Translucent;
		var material = Create( ShaderPath, description.Translucent, alphaTest, description.TwoSided );

		var color = Find( textures, description.ColorMap );
		var emissive = Find( textures, description.EmissiveMap );
		material.Set( "g_tColor", color ?? Texture.White );
		material.Set( "g_tNormal", Find( textures, description.NormalMap ) ?? FlatNormal );
		material.Set( "g_tRoughness", Find( textures, description.RoughnessMap ) ?? Texture.White );
		material.Set( "g_tMetalness", Find( textures, description.MetalnessMap ) ?? Texture.White );
		material.Set( "g_tEmissive", emissive ?? (description.Emission == Vector3.Zero ? Texture.Black : Texture.White) );
		material.Set( "g_tOpacity", Find( textures, description.OpacityMap ) ?? Texture.White );
		material.Set( "g_tMask", Find( textures, description.MaskMap ) ?? Texture.White );
		material.Set( "g_tGradient", gradient ?? Find( textures, description.GradientMap ) ?? Texture.White );

		material.Set( "g_vColorUv", description.ColorUv );
		material.Set( "g_vNormalUv", description.NormalUv );
		material.Set( "g_vFlipbook", description.Flipbook );
		material.Set( "g_vUvScroll", description.UvScroll );
		material.Set( "g_vColorTint", description.Tint );
		material.Set( "g_flColorSrgb", description.ColorSrgb );
		material.Set( "g_flEmissiveSrgb", description.EmissiveSrgb );
		material.Set( "g_flGradientSrgb", description.GradientSrgb );
		material.Set( "g_flColorGrey", IsSingleChannel( color ) ? 1f : 0f );
		material.Set( "g_flEmissiveGrey", IsSingleChannel( emissive ) ? 1f : 0f );
		material.Set( "g_vRoughnessRange", description.RoughnessRange );
		material.Set( "g_vMetalnessRange", description.MetalnessRange );
		material.Set( "g_flNormalStrength", description.NormalStrength );
		material.Set( "g_vEmission", description.Emission );
		material.Set( "g_vWindowRooms", description.WindowRooms );
		material.Set( "g_flOpacity", description.Opacity );
		material.Set( "g_flGradientMode", (float)description.GradientMode );
		material.Set( "g_flBillboard", description.Billboard ? 1f : 0f );
		material.Set( "g_flDepthPull", description.Overlay ? OverlayDepthPull : 0f );
		if ( alphaTest ) material.Set( "g_flAlphaTestReference", description.AlphaTest );

		return material;
	}

	/// <summary>
	/// Single-channel maps sample as (r, 0, 0): greyscale pictures and glows (billboard proxies' emissive maps)
	/// would come out red.
	/// </summary>
	static bool IsSingleChannel( Texture texture ) => texture?.ImageFormat is ImageFormat.ATI1N or ImageFormat.I8 or ImageFormat.R32F;

	/// <summary>
	/// A window onto rooms. Without its pictures of rooms it looks into the dark; the other maps are done without.
	/// </summary>
	static Material BuildInterior( TextureCache textures, MaterialDescription description, InteriorDescription interior )
	{
		var material = Create( InteriorShaderPath, twoSided: description.TwoSided );

		var furniture = Find( textures, interior.Furniture );
		var curtains = Find( textures, interior.Curtains );
		var glass = Find( textures, interior.Glass );
		var districts = Find( textures, interior.Districts );
		material.Set( "g_tRooms", Find( textures, interior.Rooms ) ?? Texture.Black );
		material.Set( "g_tFurniture", furniture ?? Texture.Black );
		material.Set( "g_tCurtains", curtains ?? Texture.Black );
		material.Set( "g_tGlass", glass ?? Texture.Black );
		material.Set( "g_tDistricts", districts ?? Texture.White );

		material.Set( "g_vRoomSize", interior.RoomSize );
		material.Set( "g_vRoomLayout", interior.Layout );
		material.Set( "g_vRoomAtlas", new Vector4( interior.Pictures.x, interior.Pictures.y, interior.Perspective.x, interior.Perspective.y ) );
		material.Set( "g_vFurniture", new Vector2( interior.FurnitureNearness, furniture is null ? 0 : 1 ) );
		material.Set( "g_vCurtains", interior.Blinds );
		material.Set( "g_vRoomSrgb", new Vector4( interior.RoomsSrgb ? 1 : 0, interior.FurnitureSrgb ? 1 : 0, interior.CurtainsSrgb ? 1 : 0, interior.GlassSrgb ? 1 : 0 ) );
		material.Set( "g_flDistrictsSrgb", interior.DistrictsSrgb );
		material.Set( "g_vRoomHas", new Vector3( curtains is null ? 0 : 1, glass is null ? 0 : 1, districts is null ? 0 : 1 ) );
		material.Set( "g_vRoomEmission", interior.Emission );
		material.Set( "g_vRoomLights", interior.Lights );

		return material;
	}

	static Material BuildMultilayer( TextureCache textures, MaterialDescription description, MultilayerDescription multilayer )
	{
		var coat = description.Coat;
		var material = Create( MultilayerShaderPath, twoSided: description.TwoSided, clearCoat: coat is not null );
		if ( coat is not null )
		{
			material.Set( "g_vCoatReflection", coat.Reflection );
			material.Set( "g_vCoatFacing", coat.Facing );
			material.Set( "g_vCoatGrazing", new Vector4( coat.Grazing, coat.Shift ) );
		}

		material.Set( "g_flLayerCount", (float)multilayer.Layers.Count );
		material.Set( "g_flAntiTile", description.Terrain ? 1f : 0f );
		material.Set( "g_tMasks", (multilayer.Mask is { } mask ? textures?.Get( mask.Key ) : null) ?? EmptyMasks );
		var globalNormal = Find( textures, multilayer.GlobalNormal );
		material.Set( "g_tGlobalNormal", globalNormal ?? FlatNormal );

		// Baked terrain colour holds sRGB colour though it carries no isGamma flag (see MaterialMapping.Describe)
		var macroColor = Find( textures, multilayer.MacroColor );
		material.Set( "g_tMacroColor", macroColor ?? Texture.White );
		material.Set( "g_flMacroColor", macroColor is null ? 0f : 1f );
		material.Set( "g_vMacroUv", CellInset( macroColor ) );
		material.Set( "g_vGlobalNormalUv", CellInset( globalNormal ) );

		for ( var i = 0; i < Layers.Length; i++ )
		{
			var names = Layers[i];
			var layer = i < multilayer.Layers.Count ? multilayer.Layers[i] : null;
			material.Set( names.Color, Find( textures, layer?.Color ) ?? Texture.White );
			material.Set( names.Normal, Find( textures, layer?.Normal ) ?? FlatNormal );
			material.Set( names.Roughness, Find( textures, layer?.Roughness ) ?? Texture.White );
			material.Set( names.Metalness, Find( textures, layer?.Metalness ) ?? Texture.Black );
			var microblend = Find( textures, layer?.Microblend );
			material.Set( names.Microblend, microblend ?? FlatNormal );
			if ( layer is null ) continue;

			material.Set( names.Uv, layer.Uv );
			material.Set( names.Tint, new Vector4( layer.Tint, layer.ColorSrgb ? 1 : 0 ) );
			material.Set( names.RoughnessLevels, layer.RoughnessLevels );
			material.Set( names.MetalnessLevels, description.Terrain ? new Vector4( layer.MetalnessLevels.x, layer.MetalnessLevels.y, 0, 0 ) : layer.MetalnessLevels );
			material.Set( names.Params, new Vector3( layer.NormalStrength, layer.Opacity, coat?.Covers( layer ) == true ? 1 : 0 ) );

			// Without its microblend a layer's mask is drawn as it is: full contrast, no detail normal
			material.Set( names.MicroblendUv, layer.MicroblendUv );
			material.Set( names.MicroblendParams, microblend is null ? new Vector2( 1, 0 ) : new Vector2( layer.MicroblendContrast, layer.MicroblendNormalStrength ) );
		}

		return material;
	}

	/// <summary>
	/// Main thread. Stop a material that's no longer drawn from sampling its textures. The engine frees a material
	/// some time after the last reference to it goes, and until then it keeps every texture it samples in video
	/// memory, released or not.
	/// </summary>
	public static void Unbind( Material material, MaterialDescription description )
	{
		if ( description.Interior is not null )
		{
			foreach ( var sampler in InteriorSamplers )
				material.Set( sampler, Texture.White );

			return;
		}

		if ( description.Multilayer is null )
		{
			foreach ( var sampler in Samplers )
				material.Set( sampler, Texture.White );

			return;
		}

		material.Set( "g_tMasks", EmptyMasks );
		material.Set( "g_tGlobalNormal", Texture.White );
		material.Set( "g_tMacroColor", Texture.White );
		foreach ( var names in Layers )
		{
			material.Set( names.Color, Texture.White );
			material.Set( names.Normal, Texture.White );
			material.Set( names.Roughness, Texture.White );
			material.Set( names.Metalness, Texture.White );
			material.Set( names.Microblend, Texture.White );
		}
	}

	/// <summary>
	/// Terrain cells' baked maps hold the cell's power-of-two texels plus an equal border all round (260 for 256, at
	/// any mip): the UV scale and offset from across the cell onto the texels inside the border. Identity otherwise.
	/// </summary>
	static Vector4 CellInset( Texture texture )
	{
		if ( texture is null ) return new Vector4( 1, 1, 0, 0 );

		var (cellWidth, cellHeight) = (FloorPowerOfTwo( texture.Width ), FloorPowerOfTwo( texture.Height ));
		return new Vector4(
			cellWidth / (float)texture.Width, cellHeight / (float)texture.Height,
			(texture.Width - cellWidth) * 0.5f / texture.Width, (texture.Height - cellHeight) * 0.5f / texture.Height );
	}

	static int FloorPowerOfTwo( int size )
	{
		var power = 1;
		while ( power * 2 <= size ) power *= 2;
		return power;
	}

	/// <summary>
	/// A new material with a shader's features set: copied from its template, or for translucent ones, made afresh.
	/// </summary>
	static Material Create( string shader, bool translucent = false, bool alphaTest = false, bool twoSided = false, bool clearCoat = false )
	{
		var name = $"cyberpunk2077/{System.IO.Path.GetFileNameWithoutExtension( shader )}{(translucent ? "_translucent" : "")}{(alphaTest ? "_alphatest" : "")}{(twoSided ? "_twosided" : "")}{(clearCoat ? "_clearcoat" : "")}";

		// Copies of one template share what the renderer compares to skip rebinding a material's parameters, so of two
		// drawn one after the other the second can keep the first's. Translucent draws come one by one, in an order that
		// changes as the camera moves: a car's glass would take a sticker's tint and opacity and flash white. Translucent
		// materials are few enough to each be made from scratch, at about a millisecond apiece.
		if ( translucent ) return New( $"{name}_{System.Threading.Interlocked.Increment( ref _translucentMaterials )}.vmat" );

		Material template;
		lock ( BuildLock )
		{
			var key = (shader, translucent, alphaTest, twoSided, clearCoat);
			if ( !Templates.TryGetValue( key, out template ) )
				Templates[key] = template = New( $"{name}.vmat" );
		}

		return template.CreateCopy() ?? throw new InvalidOperationException( $"Couldn't copy a material with {shader}." );

		Material New( string materialName )
		{
			var material = Material.Create( materialName, shader ) ?? throw new InvalidOperationException( $"Couldn't create a material with {shader}." );
			if ( translucent ) material.SetFeature( "F_TRANSLUCENT", 1 );
			if ( alphaTest ) material.SetFeature( "F_ALPHA_TEST", 1 );
			if ( twoSided ) material.SetFeature( "F_RENDER_BACKFACES", 1 );
			if ( clearCoat ) material.SetFeature( "F_CLEAR_COAT", 1 );
			return material;
		}
	}

	/// <summary>
	/// Main thread. Plain grey, for chunks whose material is missing or failed to convert.
	/// </summary>
	public static Material Fallback
	{
		get
		{
			lock ( BuildLock )
			{
				return _fallback ??= Build( null, new MaterialDescription
				{
					Tint = new Vector3( 0.5f ),
					RoughnessRange = MaterialMapping.Constant( 0.7f ),
				} );
			}
		}
	}

	/// <summary>
	/// Forget parsed descriptions and material chains. Call when the mount shuts down.
	/// </summary>
	public static void ClearCache()
	{
		Descriptions.Clear();
		MaterialParameters.ClearCache();
		Multilayer.ClearCache();
	}

	static Texture Find( TextureCache textures, RedResourceRef texture ) => texture is null ? null : textures?.Get( texture.Hash );

	/// <summary>
	/// Main thread. The lookup texture for a gradient built from data (<see cref="MaterialDescription.GradientPixels"/>).
	/// </summary>
	public static Texture CreateGradient( byte[] pixels ) => Texture.Create( MaterialDescription.GradientWidth, 2, ImageFormat.RGBA8888_LINEAR )
		.WithData( pixels )
		.Finish();

	/// <summary>
	/// A normal map that decodes to +Z: XY at the middle of the range.
	/// </summary>
	static Texture FlatNormal
	{
		get
		{
			lock ( BuildLock )
			{
				return _flatNormal ??= Texture.Create( 1, 1, ImageFormat.RGBA8888_LINEAR )
					.WithData( new byte[] { 128, 128, 255, 255 } )
					.Finish();
			}
		}
	}

	/// <summary>
	/// A one-slice, zero mask array for multilayered materials that draw only their base layer.
	/// </summary>
	static Texture EmptyMasks
	{
		get
		{
			lock ( BuildLock )
			{
				return _emptyMasks ??= Texture.CreateArray( 1, 1, 1, ImageFormat.I8 )
					.WithData( new byte[1] )
					.Finish();
			}
		}
	}
}
