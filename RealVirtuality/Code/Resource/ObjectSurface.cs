using System.Globalization;
using Vec3 = System.Numerics.Vector3;

namespace RealVirtuality;

/// <summary>
/// Builds engine materials for model surfaces: either a bare texture, or an RVMAT whose pixel shader
/// decides which of the mount's shaders reproduces it.
/// </summary>
internal static class ObjectSurface
{
	const float AlphaTestReference = 0.4f;

	/// <summary>
	/// How far a stream piece's UVs advance per metre, so that ponds ripple at the same size.
	/// </summary>
	const float StreamUvPerMetre = 0.0058f;

	/// <summary>
	/// The cutoff the coverage shader applies to grass.
	/// </summary>
	const float GrassReference = 0.16f;

	/// <summary>
	/// The cutoff assumed for foliage the game draws with soft alpha.
	/// </summary>
	const float SoftCutoutReference = 0.25f;

	/// <summary>
	/// Mounted textures are pinned in memory, so nothing larger than this is uploaded.
	/// </summary>
	const int MaxTextureSize = 1024;

	// Created on first use from the main thread, never by the static constructor, which a decode worker can trigger.
	// Shared by every mounted RV game, so they are kept for the process rather than released with one mount.
	static Texture flatNormal, matteNormal;

	static Texture FlatNormal => flatNormal ??= Texture.Create( 1, 1 ).WithData( new byte[] { 128, 128, 220, 255 } ).Finish();

	// complex.shader stores roughness in the blue channel of the packed normal.
	static Texture MatteNormal => matteNormal ??= Texture.Create( 1, 1 ).WithData( new byte[] { 128, 128, 255, 255 } ).Finish();

	/// <summary>
	/// A material's texture stage, or an empty stage where the material has fewer.
	/// </summary>
	static OdolModel.Layer LayerAt( OdolModel.ModelMaterial source, int index ) =>
		(uint)index < (uint)source.Layers.Length ? source.Layers[index] : OdolModel.Layer.Empty;

	/// <summary>
	/// A texture with what its alpha channel means for the material that uses it.
	/// </summary>
	internal sealed record Image( Texture Texture, Vector3 MeanSrgb, bool AlphaTest = false, bool Translucent = false, bool Blend = false, bool InvertedRedInAlpha = false )
	{
		/// <summary>
		/// Fine cutout detail such as wire and foliage, resolved through alpha to coverage.
		/// </summary>
		public bool Coverage => Translucent && !Blend;
	}

	internal static float ToLinear( float s ) => s <= 0.04045f ? s / 12.92f : MathF.Pow( (s + 0.055f) / 1.055f, 2.4f );

	static Vector3 Rgb( Vec3 color ) => new( color.X, color.Y, color.Z );

	/// <summary>
	/// Real Virtuality authors RVMAT emissive values in physical candela/nit units (often 2–50000 for
	/// signs, fireflies, beacons, and lamps) that its engine divides by aperture. Compress peaks while
	/// preserving hue so they glow cleanly in Sandbox's linear HDR bloom without blowing out the screen.
	/// </summary>
	static Vector3 EmissiveRgb( Vec3 color )
	{
		float r = MathF.Max( color.X, 0f );
		float g = MathF.Max( color.Y, 0f );
		float b = MathF.Max( color.Z, 0f );
		float peak = MathF.Max( r, MathF.Max( g, b ) );
		if ( peak <= 0.4f )
			return new( r, g, b );

		float mapped = MathF.Min( 1.1f, 0.4f + MathF.Log2( 1f + (peak - 0.4f) ) * 0.16f );
		float scale = mapped / peak;
		return new( r * scale, g * scale, b * scale );
	}

	static Vector3 BoundedResponse( Vec3 rgb )
	{
		float peak = Math.Max( 1f, Math.Max( rgb.X, Math.Max( rgb.Y, rgb.Z ) ) );
		return Rgb( rgb ) / peak;
	}

	/// <summary>
	/// Binds a stage's UV transform as the two rows the shaders expect. W selects the second UV set.
	/// </summary>
	static void SetProjection( Material material, string u, string v, OdolModel.Layer layer )
	{
		material.Set( u, new Vector4( layer.U.X, layer.V.X, layer.Offset.X, layer.UsesSecondUV ? 1 : 0 ) );
		material.Set( v, new Vector3( layer.U.Y, layer.V.Y, layer.Offset.Y ) );
	}

	/// <summary>
	/// The value in the trailing parentheses of a procedural texture, such as "#(ai,64,64,1)fresnelGlass(1.7)".
	/// </summary>
	static bool TryParseArgument( string expression, int start, out float value ) =>
		float.TryParse( expression[start..].TrimEnd( ')' ), CultureInfo.InvariantCulture, out value );

	/// <summary>
	/// A surface with no RVMAT: just its texture.
	/// </summary>
	public static Material Load( RvGameMount host, string path )
	{
		string name = $"{host.Ident}/surfaces/{path}.vmat";

		if ( host.Profile.FlowMapSuffix is { } suffix && path.EndsWith( suffix, StringComparison.OrdinalIgnoreCase ) )
			return Stream( host, path, name );

		var image = host.ImageFor( path );

		if ( image.Coverage )
		{
			var coverage = Material.Create( name, "shaders/rv_coverage.shader" );
			coverage.Set( "g_tSurface", image.Texture );
			return coverage;
		}

		var material = Material.Create( name, "shaders/complex.shader" );
		material.Set( "g_tNormal", image.Blend ? FlatNormal : MatteNormal );
		material.Set( "g_tAmbientOcclusion", Texture.White );
		material.Set( "g_tColor", image.Texture );

		if ( image.Blend )
		{
			material.SetFeature( "F_TRANSLUCENT", 1 );
			material.SetFeature( "F_RENDER_BACKFACES", 1 );
		}
		else if ( image.AlphaTest )
		{
			material.SetFeature( "F_ALPHA_TEST", 1 );
			material.SetFeature( "F_RENDER_BACKFACES", 1 );
			material.Set( "g_flAlphaTestReference", AlphaTestReference );
		}

		return material;
	}

	/// <summary>
	/// Fresh water. A stream's texture is a flow map, the direction the current carries the ripples;
	/// a pond has none and stays still.
	/// </summary>
	static Material Stream( RvGameMount host, string path, string name )
	{
		var material = Material.Create( name, "shaders/rv_stream.shader" );
		material.SetFeature( "F_TRANSLUCENT", 1 );

		if ( path.EndsWith( host.Profile.FlowMapSuffix, StringComparison.OrdinalIgnoreCase ) )
			material.Set( "g_tFlow", host.TextureFor( path ) );
		else
			material.Set( "g_flWorldScale", StreamUvPerMetre );

		if ( host.Profile.WaterNormal is { } normal && host.Find( normal ) is not null )
		{
			var ripple = host.ImageFor( normal );
			material.Set( "g_tRipple", ripple.Texture );
			material.Set( "g_flPackedNormal", ripple.InvertedRedInAlpha ? 1f : 0f );
		}

		// The colour and opacity of DayZ's water_stream material.
		material.Set( "g_vWaterColor", new Vector3( 0.0392f, 0.0549f, 0.0667f ) );
		material.Set( "g_flOpacity", 0.3725f );
		return material;
	}

	/// <summary>
	/// A surface described by an RVMAT.
	/// </summary>
	public static Material Create( RvGameMount host, string path, OdolModel.ModelMaterial source ) => source.Kind switch
	{
		OdolModel.MaterialKind.Basic or OdolModel.MaterialKind.Glass => Basic( host, path, source ),

		OdolModel.MaterialKind.Tree or OdolModel.MaterialKind.AdvancedTree
			or OdolModel.MaterialKind.AdvancedTreeTrunk or OdolModel.MaterialKind.ThroughTree => Tree( host, path, source ),

		OdolModel.MaterialKind.Grass => Grass( host, path, source ),
		OdolModel.MaterialKind.Water => host.Profile.FlowMapSuffix is null ? Load( host, path ) : Stream( host, path, $"{host.Ident}/{source.Name}/{path}.vmat" ),
		OdolModel.MaterialKind.Super or OdolModel.MaterialKind.Skin or OdolModel.MaterialKind.SpecularMap => Super( host, path, source ),
		_ => Layered( host, source )
	};

	static Material Basic( RvGameMount host, string path, OdolModel.ModelMaterial source )
	{
		var image = host.ImageFor( path );
		var material = Material.Create( $"{host.Ident}/{source.Name}/{path}.vmat", "shaders/rv_basic.shader" );
		material.Set( "g_tBase", image.Texture );

		bool glass = source.Kind == OdolModel.MaterialKind.Glass;
		material.SetFeature( "F_GLASS", glass ? 1 : 0 );
		material.SetFeature( "F_TRANSLUCENT", glass || image.Blend ? 1 : 0 );
		material.SetFeature( "F_ALPHA_TEST", !glass && image.AlphaTest && !image.Blend ? 1 : 0 );
		material.Set( "g_flAlphaTestReference", AlphaTestReference );

		if ( glass )
			SetGlass( host, material, source );

		material.Set( "g_flSurfaceRoughness", source.Roughness );
		if ( source.SpecularTint is { } specular )
			material.Set( "g_vSpecularStrength", Rgb( specular ) );

		material.Set( "g_vDiffuse", BoundedResponse( source.Diffuse ) );
		material.Set( "g_vAmbient", BoundedResponse( source.Ambient ) );
		material.Set( "g_vForcedDiffuse", BoundedResponse( source.ForcedDiffuse ) );

		material.Set( "g_vEmissive", host.Profile.SwitchedLenses.Contains( source.Name.ToLowerInvariant() ) ? default : EmissiveRgb( source.Emissive ) );
		return material;
	}

	static void SetGlass( RvGameMount host, Material material, OdolModel.ModelMaterial source )
	{
		const string function = "fresnelglass(";

		string fresnel = LayerAt( source, 0 ).Path;
		float ior = 1.7f;
		int start = fresnel.IndexOf( function, StringComparison.OrdinalIgnoreCase );
		if ( start >= 0 && TryParseArgument( fresnel, start + function.Length, out float value ) && value >= 1 )
			ior = value;

		material.Set( "g_flGlassIor", ior );

		bool constant = fresnel.Contains( "color(", StringComparison.OrdinalIgnoreCase );
		material.Set( "g_flConstantFresnel", constant ? 1f : 0f );
		if ( constant )
			material.Set( "g_tGlassFresnel", host.TextureFor( fresnel ) );

		material.Set( "g_tGlassEnvironment", host.TextureFor( LayerAt( source, 1 ).Path ) );
		material.Set( "g_flGlassDiffuseAlpha", source.DiffuseAlpha );
	}

	static Material Grass( RvGameMount host, string path, OdolModel.ModelMaterial source )
	{
		// OA desert clutter boosts ambient up to 10x and forced sunlight up to 2.5x.
		// Bound each response for Sandbox lighting while preserving its RGB ratios.
		static Vector3 LightingResponse( Vec3 rgb )
		{
			float peak = Math.Max( 1f, Math.Max( rgb.X, Math.Max( rgb.Y, rgb.Z ) ) );
			return Rgb( rgb ) / peak;
		}

		var material = Material.Create( $"{host.Ident}/grass/{source.Name}/{path}.vmat", "shaders/rv_coverage.shader" );
		material.Set( "g_vEmissive", EmissiveRgb( source.Emissive ) );
		material.SetFeature( "F_GRASS", 1 );
		var image = host.ImageFor( path );
		material.Set( "g_tSurface", image.Texture );

		if ( host.Profile.GroundCoverMatchesField )
		{
			var mean = image.MeanSrgb;
			material.Set( "g_flGrassMeanLuma", 0.2126f * ToLinear( mean.x ) + 0.7152f * ToLinear( mean.y ) + 0.0722f * ToLinear( mean.z ) );
		}

		material.Set( "g_vGrassDiffuse", Rgb( source.Diffuse ) );
		material.Set( "g_vGrassAmbient", LightingResponse( source.Ambient ) );
		material.Set( "g_vGrassForcedDiffuse", LightingResponse( source.ForcedDiffuse ) );
		return material;
	}

	/// <summary>
	/// A bare textured card on a vegetation model.
	/// </summary>
	/// <param name="silhouette">The far level's flat outline, which is always cut out rather than blended.</param>
	public static Material FoliageCard( RvGameMount host, string path, bool silhouette )
	{
		var image = host.ImageFor( path );
		if ( !silhouette && image.Coverage )
			return host.Surface( path );

		var material = Material.Create( $"{host.Ident}/cards/{silhouette}/{path}.vmat", "shaders/rv_basic.shader" );
		material.Set( "g_tBase", image.Texture );

		bool blended = !silhouette && image.Blend;
		material.SetFeature( "F_TRANSLUCENT", blended ? 1 : 0 );
		material.SetFeature( "F_ALPHA_TEST", silhouette || (!blended && image.AlphaTest) ? 1 : 0 );
		material.Set( "g_flAlphaTestReference", AlphaTestReference );
		return material;
	}

	static Material Tree( RvGameMount host, string path, OdolModel.ModelMaterial source )
	{
		// The crown shaders pass each density as the last argument of a procedural texture.
		static float Density( string expression )
		{
			int start = expression.LastIndexOf( '(' );
			return start >= 0 && TryParseArgument( expression, start + 1, out float density ) ? Math.Clamp( density, 0.0001f, 1 ) : 1;
		}

		var material = Material.Create( $"{host.Ident}/{source.Name}/{path}.vmat", "shaders/rv_tree.shader" );
		bool classic = source.Kind == OdolModel.MaterialKind.Tree;
		bool crown = source.Kind == OdolModel.MaterialKind.AdvancedTree;
		bool through = source.Kind == OdolModel.MaterialKind.ThroughTree;

		material.SetFeature( "F_TREE_LIGHTMAP", classic ? 1 : 0 );
		material.SetFeature( "F_THROUGH_TREE", through ? 1 : 0 );

		if ( through )
		{
			material.Set( "g_vCrownDensity", new Vector2( Density( LayerAt( source, 2 ).Path ), Density( LayerAt( source, 3 ).Path ) ) );
			material.Set( "g_vForcedDiffuse", Rgb( source.ForcedDiffuse ) );
			material.Set( "g_flTreeRoughness", source.Roughness );
		}

		if ( crown )
			material.Set( "g_vCrownTransmission", new Vector3( source.ForcedDiffuse.X, source.ForcedDiffuse.Y, 2 * source.EmissiveAlpha ) );

		if ( classic || through )
			material.Set( "g_vEmissive", EmissiveRgb( source.Emissive ) );

		var image = host.ImageFor( path );
		material.Set( "g_tBarkOrLeaf", image.Texture );
		material.SetFeature( "F_TRANSLUCENT", through && image.Blend ? 1 : 0 );

		var normal = LayerAt( source, 1 );
		if ( host.Find( normal.Path ) is not null )
		{
			var normalMap = host.ImageFor( normal.Path );
			material.SetFeature( "F_TREE_NORMAL", 1 );
			material.Set( "g_tTreeNormal", normalMap.Texture );
			material.Set( "g_flPackedNormal", normalMap.InvertedRedInAlpha ? 1f : 0f );
			SetProjection( material, "g_vNormalU", "g_vNormalV", normal );
		}

		var macro = LayerAt( source, 2 );
		if ( !through )
			material.Set( "g_tMacro", host.TextureFor( macro.Path ) );

		SetProjection( material, "g_vMacroU", "g_vMacroV", macro );
		material.Set( "g_vDiffuse", Rgb( source.Diffuse ) );

		// TreeAdv repurposes emissive RGB as a skylight tint. TreeAdvTrunk ignores it.
		var ambient = classic || through ? source.Ambient : crown ? source.Diffuse * source.Emissive : source.Diffuse;
		material.Set( "g_vAmbient", Rgb( ambient ) );
		material.SetFeature( "F_LEAVES", source.Kind != OdolModel.MaterialKind.AdvancedTreeTrunk && image.AlphaTest ? 1 : 0 );
		material.Set( "g_flTwoSided", host.Profile.TwoSidedFoliage ? 1f : 0f );
		material.SetFeature( "F_SOFT_LEAVES", host.Profile.SoftCutoutFolders.Any( folder => path.StartsWith( folder, StringComparison.OrdinalIgnoreCase ) ) ? 1 : 0 );
		return material;
	}

	/// <summary>
	/// The neutral texture for each Super stage an RVMAT leaves out.
	/// </summary>
	static readonly string[] SuperDefaults = ["", "#color(0.5,0.5,1,1)", "#color(0.5,0.5,0.5,1)", "#color(0,0,0,0)", "#color(1,1,1,1)", "#color(1,0,0,1)"];

	static Material Super( RvGameMount host, string path, OdolModel.ModelMaterial source )
	{
		var color = host.ImageFor( path );
		var material = Material.Create( $"{host.Ident}/{source.Name}/{path}.vmat", "shaders/rv_super.shader" );
		bool skin = source.Kind == OdolModel.MaterialKind.Skin;

		material.Set( "g_flUseSpecularRed", source.Kind == OdolModel.MaterialKind.SpecularMap ? 1f : 0f );
		material.SetFeature( "F_SKIN", skin ? 1 : 0 );
		if ( skin )
			material.Set( "g_vSkinWeights", Rgb( source.ForcedDiffuse ) );
		else
			material.Set( "g_vEmissive", EmissiveRgb( source.Emissive ) );

		material.SetFeature( "F_TRANSLUCENT", color.Blend ? 1 : 0 );
		material.SetFeature( "F_COVERAGE", color.Coverage ? 1 : 0 );
		if ( color.AlphaTest && !color.Blend && !color.Coverage )
		{
			material.SetFeature( "F_ALPHA_TEST", 1 );
			material.Set( "g_flAlphaTestReference", AlphaTestReference );
		}

		material.Set( "g_tBase", color.Texture );
		material.Set( "g_vDiffuse", Rgb( source.Diffuse ) );
		material.Set( "g_flDiffuseAlpha", Math.Clamp( source.DiffuseAlpha, 0, 1 ) );
		material.Set( "g_flRoughness", source.Roughness );

		for ( int i = 1; i <= 5; i++ )
		{
			// Skin stores macro colour in stage 2 and subdermal colour in stage 3.
			bool subdermal = skin && i == 2;
			var stage = LayerAt( source, skin ? i switch { 2 => 3, 3 => 2, _ => i } : i );
			var texture = host.HasTexture( stage.Path )
				? host.ImageFor( stage.Path )
				: host.ImageFor( subdermal ? "#color(0,0,0,0)" : SuperDefaults[i] );

			material.Set( subdermal ? "g_tSubdermal" : $"g_tStage{i}", texture.Texture );
			SetProjection( material, $"g_vU{i}", $"g_vV{i}", stage );
			if ( i == 1 )
				material.Set( "g_flPackedNormal", texture.InvertedRedInAlpha ? 1f : 0f );
		}

		return material;
	}

	/// <summary>
	/// The Multi shader: four masked colour layers with their detail and normal maps, under a shared macro and occlusion map.
	/// </summary>
	static Material Layered( RvGameMount host, OdolModel.ModelMaterial source )
	{
		const int layerCount = 4;
		const int detailStage = 5, macroStage = 9, occlusionStage = 10, normalStage = 11;

		var material = Material.Create( $"{host.Ident}/{source.Name}.vmat", "shaders/rv_multi.shader" );
		material.Set( "g_vEmissive", EmissiveRgb( source.Emissive ) );
		material.Set( "g_flSurfaceRoughness", source.Roughness );

		// Stage 4 is the mask that blends the four colour layers.
		for ( int i = 0; i <= layerCount; i++ )
		{
			var layer = LayerAt( source, i );
			var image = host.ImageFor( layer.Path );
			material.Set( $"g_tLayer{i}", image.Texture );
			if ( i < layerCount )
			{
				var mean = image.MeanSrgb;
				material.Set( $"g_vMean{i}", new Vector3( ToLinear( mean.x ), ToLinear( mean.y ), ToLinear( mean.z ) ) );
			}

			SetProjection( material, $"g_vU{i}", $"g_vV{i}", layer );
		}

		for ( int i = 0; i < layerCount; i++ )
		{
			// A missing detail map uses the shader's neutral detail and zero specular mask.
			var stage = LayerAt( source, detailStage + i );
			if ( host.HasTexture( stage.Path ) )
				material.Set( $"g_tDetail{i}", host.TextureFor( stage.Path ) );

			SetProjection( material, $"g_vDetailU{i}", $"g_vDetailV{i}", stage );
		}

		var packedNormals = new Vector4();
		for ( int i = 0; i < layerCount && normalStage + i < source.Layers.Length; i++ )
		{
			var normal = LayerAt( source, normalStage + i );
			if ( !host.HasTexture( normal.Path ) )
				continue;

			var image = host.ImageFor( normal.Path );
			material.Set( $"g_tNormal{i}", image.Texture );
			SetProjection( material, $"g_vNormalU{i}", $"g_vNormalV{i}", normal );
			packedNormals[i] = image.InvertedRedInAlpha ? 1f : 0f;
		}

		material.Set( "g_vPackedNormals", packedNormals );

		BindStage( "Macro", LayerAt( source, macroStage ) );
		BindStage( "Occlusion", LayerAt( source, occlusionStage ) );
		return material;

		void BindStage( string name, OdolModel.Layer stage )
		{
			if ( host.HasTexture( stage.Path ) )
				material.Set( $"g_t{name}", host.TextureFor( stage.Path ) );

			SetProjection( material, $"g_v{name}U", $"g_v{name}V", stage );
		}
	}

	/// <summary>
	/// Decides between blending and alpha testing. Cutout edges can have a few intermediate alpha values too,
	/// so sample the finest BC3 level, before minification turns fine opaque wire into fractional coverage.
	/// </summary>
	static bool HasGradedAlpha( ReadOnlySpan<byte> blocks )
	{
		int stride = Math.Max( 1, blocks.Length / (16 * 2048) ) * 16;
		int samples = 0, graded = 0;
		int firstOpacity = -1;
		bool uniform = true;

		for ( int i = 0; i < blocks.Length; i += stride )
		{
			int a = blocks[i], b = blocks[i + 1];
			ulong selectors = BitConverter.ToUInt64( blocks.Slice( i, 8 ) ) >> 16;
			for ( int pixel = 0; pixel < 16; pixel++, selectors >>= 3 )
			{
				int k = (int)(selectors & 7);
				int opacity = k switch
				{
					0 => a,
					1 => b,
					_ when a > b => ((8 - k) * a + (k - 1) * b) / 7,
					6 => 0,
					7 => 255,
					_ => ((6 - k) * a + (k - 1) * b) / 5
				};

				if ( firstOpacity < 0 )
					firstOpacity = opacity;
				else if ( opacity != firstOpacity )
					uniform = false;

				if ( opacity is > 8 and < 247 )
					graded++;
			}

			samples += 16;
		}

		// Some instrument glass uses a single low opacity across the entire pane.
		return graded > samples / 10 || (uniform && firstOpacity is > 0 and < 255);
	}

	/// <summary>
	/// A texture read, classified and converted, with only the upload left to do.
	/// </summary>
	internal sealed record Decoded( byte[] Pixels, int Width, int Height, int Mips, ImageFormat Format, Vector3 MeanSrgb,
		bool AlphaTest, bool Translucent, bool Blend, bool InvertedRedInAlpha );

	/// <param name="decoded">The texture as a worker already decoded it, if one did.</param>
	public static Image ReadTexture( RvGameMount host, string path, Decoded decoded = null )
	{
		if ( path.StartsWith( '#' ) && ReadProceduralColor( path ) is { } procedural )
			return procedural;

		decoded ??= Decode( host, path );
		if ( decoded is null )
			return new( Texture.White, Vector3.One );

		var texture = Texture.Create( decoded.Width, decoded.Height, decoded.Format )
			.WithData( decoded.Pixels ).WithMips( decoded.Mips ).WithStaticUsage().Finish();

		return new( texture, decoded.MeanSrgb, decoded.AlphaTest, decoded.Translucent, decoded.Blend, decoded.InvertedRedInAlpha );
	}

	/// <summary>
	/// Everything about loading a texture that doesn't need the engine, so it can run on a worker.
	/// Null when the texture isn't in an archive.
	/// </summary>
	public static Decoded Decode( RvGameMount host, string path )
	{
		var asset = host.Find( path );
		if ( asset is null )
			return null;

		var paa = new PaaTexture( asset.Read() );
		int top = Math.Max( paa.Width, paa.Height );

		// Runtime-created mount textures are pinned. Select an authored mip before upload.
		int uploadTop = top;
		while ( uploadTop > MaxTextureSize && paa.HasLevel( uploadTop / 2 ) )
			uploadTop /= 2;

		int divisor = top / uploadTop;
		var pixels = paa.ReadMipChain( uploadTop, out int mips, out int finestOffset );

		// Classify the original artwork even when only its smaller mips are uploaded.
		bool blend = false, legacyAlpha = false;
		if ( paa.IsRgba || (paa.BlockBytes == 16 && paa.Translucent) )
		{
			ReadOnlySpan<byte> level = uploadTop == top ? pixels.AsSpan( finestOffset ) : paa.ReadLevel( top );
			if ( !paa.IsRgba )
			{
				blend = HasGradedAlpha( level );
			}
			else
			{
				for ( int i = 3; i < level.Length; i += 4 )
				{
					if ( level[i] == 255 )
						continue;

					legacyAlpha = true;
					if ( level[i] != 0 && !paa.AlphaTest )
					{
						blend = true;
						break;
					}
				}
			}
		}

		// Legacy diffuse atlases such as the Hilux windows declare opacity in FLAG
		// without a _ca suffix. Only the base texture determines a material's blend mode.
		bool alpha = legacyAlpha || paa.AlphaTest || paa.Translucent
			|| path.EndsWith( "_ca.paa", StringComparison.OrdinalIgnoreCase )
			|| path.EndsWith( "_can.paa", StringComparison.OrdinalIgnoreCase );

		// Soft-edged foliage is still a cutout, however graded its alpha.
		if ( paa.BlockBytes == 16 && host.Profile.SoftCutoutFolders.Any( folder => path.StartsWith( folder, StringComparison.OrdinalIgnoreCase ) ) )
		{
			// Grass is drawn with its own, lower cutoff, and the game's is lower still.
			if ( path.Contains( "/clutter/", StringComparison.OrdinalIgnoreCase ) )
				paa.RestoreCoverage( pixels, uploadTop, GrassReference, GrassReference * 0.78f );
			else
				paa.RestoreCoverage( pixels, uploadTop, AlphaTestReference, SoftCutoutReference );
			blend = false;
		}

		var format = paa.IsRgba ? ImageFormat.RGBA8888 : paa.BlockBytes == 16 ? ImageFormat.DXT5 : alpha ? ImageFormat.DXT1_ONEBITALPHA : ImageFormat.DXT1;
		if ( format == ImageFormat.DXT5 && PaaTexture.OpaqueBc1( pixels ) is { } opaque )
		{
			format = ImageFormat.DXT1;
			pixels = opaque;
		}

		return new( pixels, Math.Max( 1, paa.Width / divisor ), Math.Max( 1, paa.Height / divisor ), mips, format,
			Rgb( paa.MeanSrgb ), alpha, paa.Translucent, blend && alpha, paa.InvertedRedInAlpha );
	}

	/// <summary>
	/// A "#(argb,8,8,3)color(r,g,b,a,type)" texture as a single texel. Null for other procedural textures.
	/// </summary>
	static Image ReadProceduralColor( string path )
	{
		const string function = "color(";

		int start = path.IndexOf( function, StringComparison.OrdinalIgnoreCase );
		if ( start < 0 )
			return null;

		var parts = path[(start + function.Length)..].TrimEnd( ')' ).Split( ',' );
		var rgba = new byte[4];
		for ( int i = 0; i < rgba.Length && i < parts.Length; i++ )
		{
			if ( float.TryParse( parts[i], NumberStyles.Float, CultureInfo.InvariantCulture, out var value ) )
				rgba[i] = (byte)Math.Clamp( MathF.Round( value * 255 ), 0, 255 );
		}

		// Only the "ca" texture type carries opacity in its alpha.
		bool opacity = parts.Length >= 5 && parts[4].Trim().Equals( "ca", StringComparison.OrdinalIgnoreCase ) && rgba[3] < 255;
		bool visible = opacity && rgba[3] > 0;

		return new( Texture.Create( 1, 1 ).WithData( rgba ).Finish(), new Vector3( rgba[0], rgba[1], rgba[2] ) / 255f,
			AlphaTest: opacity, Translucent: visible, Blend: visible );
	}
}
