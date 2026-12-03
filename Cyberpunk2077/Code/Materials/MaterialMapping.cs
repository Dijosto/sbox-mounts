using Cyberpunk2077.Red;
using System.Collections.Concurrent;

namespace Cyberpunk2077;

/// <summary>
/// Maps resolved game material parameters onto <see cref="MaterialDescription"/>. The game has hundreds of
/// material templates; this covers the parameter names shared by the common ones (metal_base, pbr_simple,
/// skin, mesh_decal*, glass*, speedtree*, hair, multilayered*), approximates the emissive effect shaders (lights,
/// signs, screens) and hides effects that can't be approximated. Anything else gets whatever color and normal
/// maps it names.
/// </summary>
internal static class MaterialMapping
{
	enum Kind { Standard, Hidden, Hair, Light, Sign, Screen, ScreenOff, Diodes, Fluid }

	static readonly string[] ColorKeys = ["BaseColor", "DiffuseTexture", "Albedo", "DiffuseMap", "Diffuse", "MainTexture", "ColorTexture", "BaseTexture"];
	static readonly string[] TintKeys = ["BaseColorScale", "DiffuseColor", "BaseColor", "Color", "ColorScale"];
	static readonly string[] NormalKeys = ["Normal", "NormalTexture", "NormalMap", "GlobalNormal", "BakedNormal"];
	static readonly string[] RoughnessKeys = ["Roughness", "RoughnessTexture", "RoughnessMap"];
	static readonly string[] MetalnessKeys = ["Metalness", "MetalnessTexture", "MetalnessMap"];
	static readonly string[] EmissiveKeys = ["Emissive", "EmissiveTexture", "EmissiveMap"];
	static readonly string[] ScreenKeys = ["ParalaxTexture", "AdTexture", "MainTexture"];

	const float DefaultRoughness = 0.6f;
	const float HairRoughness = 0.45f;
	const float GlassOpacity = 0.3f;
	const float FluidOpacity = 0.6f;
	const float CutoutReference = 0.5f;
	const float MaxEmissiveScale = 16f;
	const float HiddenOpacity = 0.01f;
	static readonly Vector3 UntexturedGrey = new( 0.5f );
	static readonly Vector3 ScreenGlass = new( 0.02f );

	/// <summary>
	/// Glass reflects and tints what's behind it; its own diffuse colour is close to black.
	/// </summary>
	const float GlassAlbedo = 0.06f;
	const float VehicleGlassRoughness = 0.2f;

	/// <summary>
	/// A room seen through a window by day: the game's parallax rooms are projected by its own shader, so a dim
	/// interior stands in for them.
	/// </summary>
	static readonly Vector3 WindowInterior = new( 0.035f, 0.033f, 0.03f );
	const float WindowInteriorRoughness = 0.8f;

	/// <summary>
	/// The game lights a picture of a room behind each window: warm, and on average far darker than its lamps, with
	/// curtains and furniture in the way. Drawn as a flat lit pane, a window's emission is scaled by this, which takes
	/// the game's usual EV 4 to a little over 1.
	/// </summary>
	static readonly Vector3 LitRoom = new Vector3( 1, 0.75f, 0.5f ) * 0.07f;

	/// <summary>
	/// A picture of a room is dim but for its lamps. Drawn through the pane at night, it glows with this share of the
	/// window's emission, which at the game's usual EV 4 leaves the lamps a few times brighter than a lit wall.
	/// </summary>
	const float RoomLamps = 0.25f;

	/// <summary>
	/// The size a square room's back wall has in its picture, for each AtlasDepth from 1 to 4: the deeper the room
	/// against how far off its picture was taken from, the smaller.
	/// </summary>
	static readonly float[] AtlasBackWalls = [0.5f, 0.333f, 0.25f, 0.195f];

	/// <summary>
	/// Terrain proxies have no roughness maps; open ground is matte.
	/// </summary>
	const float BakedTerrainRoughness = 0.9f;

	/// <summary>
	/// Terrain proxies' baked maps run north to south the other way from the texture coordinates terrain is given,
	/// which follow its layer masks (checked against the baked normals and the mesh's own slopes): V is mirrored.
	/// </summary>
	static readonly Vector4 BakedTerrainUv = new( 1, -1, 0, 1 );

	/// <summary>
	/// How much colour a terrain bake needs to be taken for the ground's colour rather than its shading: the spread of
	/// its average across the channels, over the brightest, in linear. Coloured bakes measure 0.4 and up, grey ones 0.1
	/// and under.
	/// </summary>
	const float MinBakeChroma = 0.2f;

	static readonly ConcurrentDictionary<ulong, bool> BakesHoldingColour = new();

	/// <summary>
	/// Road proxies have no maps of their own: the game colours them from a top-down map of the city (WorldColorMap)
	/// by a projection in its shader. Seen from afar that's asphalt.
	/// </summary>
	static readonly Vector3 CityMapAsphalt = new( 0.045f, 0.045f, 0.05f );
	const float CityMapRoughness = 0.9f;

	public static MaterialDescription Describe( GameMount mount, MaterialParameters parameters )
	{
		var description = new MaterialDescription();
		var template = parameters.TemplateName;

		// Unshipped maps read as their template's defaults (see Shipped), but not what a material is there for: a
		// sign's or a screen's picture, or its layers. Those go by what the material names, and without it, it's hidden
		var named = parameters;
		parameters = parameters.Shipped( mount );

		if ( named.Ref( "MultilayerSetup" ) is { } setup && mount.Exists( setup ) && !(IsBakedTerrain( parameters ) && HoldsColour( mount, Real( parameters.Ref( "BaseColor" ) ) )) )
		{
			// A vehicle's GlobalNormal is its crumpling, faded in by damage in the game: its own normal is BakedNormal
			var globalNormal = Real( template.StartsWith( "vehicle_destr" ) ? parameters.Ref( "BakedNormal" ) : parameters.Ref( "GlobalNormal", "BakedNormal" ) );
			var macroColor = template.Contains( "terrain" ) ? Real( parameters.Ref( "BaseColor" ) ) : null;

			// The template's default mask doesn't decode (its tile table is cut short): without a mask of its own a
			// material is its base layer, as it is for any mask that can't be read
			var mask = named.IsSet( "MultilayerMask" ) && named.Ref( "MultilayerMask" ) is { } own && mount.Exists( own ) ? own : null;
			description.Multilayer = Multilayer.Describe( mount, setup, mask, globalNormal, macroColor );
			if ( description.Multilayer is not null )
			{
				description.TwoSided = IsTwoSided( template );
				description.Terrain = template.Contains( "terrain" ) || setup.Path?.Contains( "terrain", StringComparison.OrdinalIgnoreCase ) == true;
				if ( template.StartsWith( "vehicle_destr" ) ) description.Coat = Coat( parameters, description.Multilayer );
				return description;
			}
		}

		switch ( Classify( parameters ) )
		{
			case Kind.Hidden:
				description.Hidden = true;
				return description;
			case Kind.Hair:
				Hair( mount, parameters, description );
				break;
			case Kind.Light:
				Light( parameters, description );
				break;
			case Kind.Sign:
				Sign( mount, named, description );
				break;
			case Kind.Screen:
				Screen( mount, named, description );
				break;
			case Kind.ScreenOff:
				ScreenOff( description );
				break;
			case Kind.Diodes:
				Diodes( mount, named, description );
				break;
			case Kind.Fluid:
				Fluid( parameters, description );
				break;
			default:
				Standard( parameters, description );
				break;
		}

		// A window with pictures of rooms to show is drawn through its pane, rather than as the flat pane that
		// Windows made of it
		if ( template.StartsWith( "window_parallax_interior" ) && !description.Hidden )
			description.Interior = Rooms( mount, parameters );

		if ( description.Translucent ) description.AlphaTest = 0;
		if ( description.Translucent && description.Opacity <= HiddenOpacity ) description.Hidden = true;
		description.TwoSided |= IsTwoSided( template );
		description.Overlay = template.Contains( "decal" ) || description.Translucent || description.AlphaTest > 0;

		// Terrain proxies' baked colour maps carry no isGamma flag, but hold sRGB colour: read as linear, sand would
		// reflect about 60% of the light and the desert would bleach white
		description.ColorSrgb = description.ColorMap is null || TextureConverter.NeedsShaderSrgbDecode( mount, description.ColorMap ) || IsBakedTerrain( parameters );
		description.EmissiveSrgb = description.EmissiveMap is null || TextureConverter.NeedsShaderSrgbDecode( mount, description.EmissiveMap );
		description.GradientSrgb = description.GradientPixels is not null || (description.GradientMap is not null && TextureConverter.NeedsShaderSrgbDecode( mount, description.GradientMap ));

		return description;
	}

	static Kind Classify( MaterialParameters parameters )
	{
		var template = parameters.TemplateName;
		var path = parameters.Template ?? "";

		if ( template.Contains( "hologram" ) || template.Contains( "invisible" ) || template.EndsWith( "_overlay" ) ) return Kind.Hidden;
		if ( parameters.Ref( "HairProfile" ) is not null && parameters.Ref( "Strand_Gradient" ) is not null ) return Kind.Hair;
		if ( template.StartsWith( "signages" ) || template.StartsWith( "neon" ) ) return Kind.Sign;
		if ( template.StartsWith( "parallaxscreen" ) || template.StartsWith( "television" ) ) return Kind.Screen;
		if ( template.StartsWith( "metal_base_ui" ) ) return Kind.ScreenOff;
		if ( template.StartsWith( "lights_" ) || template.StartsWith( "emissive" ) || template.StartsWith( "device_diode" ) ) return Kind.Light;
		if ( template.StartsWith( "diode_pavements" ) ) return Kind.Diodes;
		if ( template.StartsWith( "fillable_fluid" ) ) return Kind.Fluid;

		// Other effect shaders (dissolves, distortions, particles on meshes) have nothing a lit surface can show.
		// Blackwall "blendable" variants wrap ordinary materials, and decals stay decals.
		if ( path.StartsWith( @"base\fx\" ) && !template.StartsWith( "blackwall_blendable" ) && !template.Contains( "decal" ) ) return Kind.Hidden;

		return Kind.Standard;
	}

	static bool IsTwoSided( string template ) => template.Contains( "twosided" ) || template.Contains( "double_sided" );

	/// <summary>
	/// A vehicle paint's lacquer: CoatLayerMin to CoatLayerMax pick the layers it covers, CoatSpecularColor times
	/// CoatFresnelBias how strongly it reflects. Its tints also darken the paint where it faces the viewer (191 of 255 by
	/// default); here they're scaled to keep the paint's own colour there, leaving the shift towards its edges. Null
	/// when it reflects nothing or covers none of the layers drawn.
	/// </summary>
	static ClearCoat Coat( MaterialParameters parameters, MultilayerDescription multilayer )
	{
		var reflection = (Tint( parameters, "CoatSpecularColor" ) ?? Vector3.One) * Math.Clamp( parameters.Float( "CoatFresnelBias" ) ?? 1, 0, 1 );
		var facing = Tint( parameters, "CoatTintFwd" ) ?? Vector3.One;
		var grazing = Tint( parameters, "CoatTintSide" ) ?? facing;
		var brightest = Math.Max( facing.x, Math.Max( facing.y, facing.z ) );
		(facing, grazing) = brightest > 0.001f ? (facing / brightest, grazing / brightest) : (Vector3.One, Vector3.One);

		var coat = new ClearCoat( parameters.Float( "CoatLayerMin" ) ?? 0, parameters.Float( "CoatLayerMax" ) ?? 0, reflection, facing, grazing,
			Math.Max( parameters.Float( "CoatTintFresnelBias" ) ?? 0, 0 ) );
		return reflection.Length > 0.001f && multilayer.Layers.Any( coat.Covers ) ? coat : null;
	}

	/// <summary>
	/// A Color, Vector3 or Vector4 parameter as a linear RGB multiplier.
	/// </summary>
	static Vector3? Tint( MaterialParameters parameters, string key )
	{
		if ( parameters.Color( key ) is { } color ) return color;
		if ( parameters.Vector( key ) is { } vector ) return new Vector3( vector.x, vector.y, vector.z );
		return null;
	}

	static Vector3? Tint( MaterialParameters parameters, string[] keys )
	{
		foreach ( var key in keys )
			if ( Tint( parameters, key ) is { } tint ) return tint;

		return null;
	}

	static void Standard( MaterialParameters parameters, MaterialDescription description )
	{
		var template = parameters.TemplateName;
		var color = parameters.Ref( ColorKeys );
		var colorValue = PlaceholderValue( color, srgb: true );
		description.ColorMap = Real( color );

		var tint = Tint( parameters, TintKeys );
		var explicitTint = TintKeys.Any( parameters.IsSet );
		description.Tint = (tint ?? (description.ColorMap is null && colorValue is null ? UntexturedGrey : Vector3.One)) * (colorValue ?? 1);

		// Decal templates name a white gradient by default and switch it on with UseGradientMap: off, the gradient would
		// turn every sticker on a sheet the same flat colour
		if ( parameters.Ref( "GradientMap" ) is { } gradient && description.ColorMap is not null && parameters.Float( "UseGradientMap" ) is not 0f )
		{
			description.GradientMode = 1;
			description.GradientMap = gradient;
			description.OpacityMap = Real( parameters.Ref( "MaskTexture" ) );
		}

		description.NormalMap = Real( parameters.Ref( NormalKeys ) );
		description.NormalStrength = parameters.Float( "NormalStrength" ) ?? 1;

		(description.RoughnessMap, description.RoughnessRange) = Scalar( parameters, RoughnessKeys, "RoughnessBias", "RoughnessScale", DefaultRoughness );
		(description.MetalnessMap, description.MetalnessRange) = Scalar( parameters, MetalnessKeys, "MetalnessBias", "MetalnessScale", 0 );

		// Templates default to a white emissive map as often as a black one, and what they make of it is their
		// shader's business: lights_interactive glows by zone, gradient-mapped metal through a second gradient. Only a
		// map the material sets itself is taken for its glow
		if ( EmissiveKeys.Any( parameters.IsSet ) && parameters.Ref( EmissiveKeys ) is { } emissive && PlaceholderValue( emissive, srgb: true ) is not 0 )
		{
			var emissiveColor = Tint( parameters, "EmissiveColor" ) ?? Vector3.One;
			if ( emissiveColor != Vector3.Zero )
			{
				description.EmissiveMap = Real( emissive );
				description.Emission = emissiveColor * EmissiveScale( parameters.Float( "EmissiveEV" ) ?? 0 ) * (PlaceholderValue( emissive, srgb: true ) ?? 1);
			}
		}

		// Proxies bake a sign's glow as a greyscale mask over their colour map: lit, the sign shows its own colours
		if ( template.StartsWith( "metal_base_proxy" ) && description.EmissiveMap is { } glowMask && description.ColorMap is not null )
		{
			description.MaskMap = glowMask;
			description.EmissiveMap = description.ColorMap;
		}

		if ( parameters.IsSet( "AlphaThreshold" ) && parameters.Float( "AlphaThreshold" ) is > 0 and < 1 and var threshold )
			description.AlphaTest = threshold;

		if ( parameters.IsSet( "Opacity" ) && parameters.Float( "Opacity" ) is < 1 and var opacity )
		{
			description.Opacity = Math.Max( opacity, 0 );
			description.Translucent = true;
		}

		// Grates and meshes cut out by a tiled detail map (metal_base_det): the detail map is what shows.
		if ( Real( parameters.Ref( "DetailColor" ) ) is { } detail )
		{
			var u = parameters.Float( "DetailU" ) is > 0 and var du ? du : 1;
			var v = parameters.Float( "DetailV" ) is > 0 and var dv ? dv : 1;
			description.ColorMap = detail;
			description.ColorUv = new Vector4( u, v, 0, 0 );
			if ( Real( parameters.Ref( "DetailNormal" ) ) is { } detailNormal )
			{
				description.NormalMap = detailNormal;
				description.NormalUv = description.ColorUv;
			}

			if ( description.AlphaTest == 0 ) description.AlphaTest = CutoutReference;
		}

		var visible = description.ColorMap is not null || description.NormalMap is not null || explicitTint || description.Emission != Vector3.Zero;

		if ( template.Contains( "decal" ) )
		{
			description.Translucent = true;
			description.Opacity *= Math.Clamp( parameters.Float( "DiffuseAlpha" ) ?? 1, 0, 1 );
			Flipbook( description, parameters.Float( "AnimationFramesWidth" ), parameters.Float( "AnimationFramesHeight" ), parameters.Float( "AnimationSpeed" ) );

			if ( template.Contains( "emissive" ) )
			{
				description.EmissiveMap = description.ColorMap;
				description.Emission = (Tint( parameters, "DiffuseColor" ) ?? Vector3.One) * EmissiveScale( parameters.Float( "EmissiveEV" ) ?? 0 );
			}
		}
		else if ( template.Contains( "glass" ) )
		{
			description.Translucent = true;
			var vehicle = template.StartsWith( "vehicle_glass" );

			// Vehicle glass sets its Opacity to 1 and is still seen through: there it scales how much the glass shows
			description.Opacity = vehicle ? GlassOpacity * Math.Clamp( parameters.Float( "Opacity" ) ?? 1, 0, 1 )
				: parameters.IsSet( "Opacity" ) ? description.Opacity : GlassOpacity;
			description.RoughnessMap = null;

			// A mirror-smooth pane reflects one direction across all of it, so as a car turns the whole window flips
			// between the bright sky and the dark ground. Car glass is blurred enough that it fades between them.
			description.RoughnessRange = Constant( vehicle ? VehicleGlassRoughness : 0.05f );
			description.MetalnessMap = null;
			description.MetalnessRange = default;

			// Black is the "no tint" default of most glass instances.
			var glassTint = Tint( parameters, "TintColor" );
			description.Tint = (glassTint is { } t && t.Length > 0.01f ? t : Vector3.One) * GlassAlbedo;
			visible = true;
		}
		else if ( template.StartsWith( "window_parallax" ) )
		{
			// Rooms behind the facade's glass, building proxies' windows among them: hidden, they'd leave holes. At
			// night most light up.
			var night = (Tint( parameters, "TintColorAtNight" ) ?? Vector3.One) * EmissiveScale( parameters.Float( "EmissiveEV" ) ?? 4 );
			var rooms = new Vector4(
				(parameters.Float( "roomWidth" ) is > 0 and var width ? width : 6) * RedSpace.MetersToInches,
				(parameters.Float( "roomHeight" ) is > 0 and var height ? height : 4) * RedSpace.MetersToInches,
				Math.Clamp( parameters.Float( "AmountTurnOffAtNight" ) ?? 0.2f, 0, 1 ),
				Math.Clamp( parameters.Float( "LightsTempVariationAtNight" ) ?? 0, 0, 1 ) );
			Windows( description, night, rooms );
			visible = true;
		}
		else if ( template.StartsWith( "window_very_long_distance" ) )
		{
			// Skyline buildings' facades: their own colour and roughness, with windows of one size where the mask is
			// white, lit at night
			var size = (parameters.Float( "WindowsSize" ) is > 0 and var windowSize ? windowSize : 3) * RedSpace.MetersToInches;
			var strength = Math.Min( EmissiveScale( parameters.Float( "EmissiveEV" ) ?? 1 ) * (parameters.Float( "LightsIntensityMultiplier" ) ?? 10), MaxEmissiveScale );
			description.MaskMap = Real( parameters.Ref( "Mask" ) );
			description.EmissiveMap = null;
			description.Emission = strength * LitRoom;
			description.WindowRooms = new Vector4( size, size, Math.Clamp( parameters.Float( "TurnedOff" ) ?? 0.45f, 0, 1 ), 0 );
			visible = true;
		}
		else if ( description.ColorMap is null && parameters.Ref( "WorldColorMap" ) is not null )
		{
			description.Tint = CityMapAsphalt;
			description.RoughnessMap = null;
			description.RoughnessRange = Constant( CityMapRoughness );
			description.MetalnessMap = null;
			description.MetalnessRange = default;
			visible = true;
		}
		else if ( template.StartsWith( "speedtree" ) || template.Contains( "foliage" ) )
		{
			description.AlphaTest = CutoutReference;
			description.Billboard = template.Contains( "billboard" );
		}
		else if ( template.Contains( "terrain" ) )
		{
			description.RoughnessMap = null;
			description.RoughnessRange = Constant( BakedTerrainRoughness );
			description.MetalnessMap = null;
			description.MetalnessRange = default;

			if ( IsBakedTerrain( parameters ) )
			{
				description.ColorUv = BakedTerrainUv;

				// The bake's normals are the height field's own, and the mesh's normals are already generated from that
				// height field: laid over them as detail they'd tilt every slope twice, washing sunlit slopes out white
				description.NormalMap = null;
			}
		}

		// Unconfigured materials (template defaults, editor placeholder maps): the game hides these chunks or never
		// shows them; drawn, they'd be flat white or grey cards.
		if ( !visible ) description.Hidden = true;
	}

	/// <summary>
	/// Terrain proxies (terrain_*_prefab_lodN) carry the game's own bake of their tile's colour, made to be seen from
	/// afar. Re-blending the terrain's 16 tiling layers (8 at most here) over kilometres strays from it: grey sand, red
	/// cliffs.
	/// </summary>
	static bool IsBakedTerrain( MaterialParameters parameters ) =>
		parameters.TemplateName.Contains( "terrain" ) &&
		Real( parameters.Ref( "BaseColor" ) )?.Path?.Contains( "_prefab_lod", StringComparison.OrdinalIgnoreCase ) == true;

	/// <summary>
	/// Whether a terrain bake holds the ground's colour. Some hold only its shading in grey (drainage, erosion), which
	/// the game multiplies into the terrain's layers: drawn as the colour, the ground turns pale grey. Judged by the
	/// average of its block colours, so only block-compressed bakes are judged; anything else counts as colour.
	/// </summary>
	static bool HoldsColour( GameMount mount, RedResourceRef bake ) =>
		bake is null || BakesHoldingColour.GetOrAdd( bake.Hash, _ => BakeChroma( mount, bake ) >= MinBakeChroma );

	static float BakeChroma( GameMount mount, RedResourceRef bake )
	{
		DecodedTexture texture;
		try
		{
			texture = TextureConverter.Decode( mount, bake );
		}
		catch ( Exception e ) when ( e is InvalidDataException or NotSupportedException or FileNotFoundException )
		{
			return 1;
		}

		if ( texture.Format is not (ImageFormat.DXT1 or ImageFormat.DXT1_ONEBITALPHA) ) return 1;

		// Every mip averages to much the same colour, so all of the blocks will do, each two RGB565 end points
		var sum = Vector3.Zero;
		var data = texture.Data;
		for ( var offset = 0; offset + 8 <= data.Length; offset += 8 )
			sum += Linear565( data[offset] | data[offset + 1] << 8 ) + Linear565( data[offset + 2] | data[offset + 3] << 8 );

		var high = MathF.Max( sum.x, MathF.Max( sum.y, sum.z ) );
		var low = MathF.Min( sum.x, MathF.Min( sum.y, sum.z ) );
		return high > 0 ? (high - low) / high : 0;
	}

	static Vector3 Linear565( int packed ) => new(
		MathF.Pow( (packed >> 11 & 31) / 31f, 2.2f ),
		MathF.Pow( (packed >> 5 & 63) / 63f, 2.2f ),
		MathF.Pow( (packed & 31) / 31f, 2.2f ) );

	/// <summary>
	/// A map with scale/bias parameters, or a constant from a scalar parameter or a placeholder map.
	/// </summary>
	static (RedResourceRef Map, Vector2 Range) Scalar( MaterialParameters parameters, string[] keys, string bias, string scale, float fallback )
	{
		var biasValue = parameters.Float( bias ) ?? 0;
		var scaleValue = parameters.Float( scale ) ?? 1;
		var map = parameters.Ref( keys );

		if ( Real( map ) is { } real ) return (real, Range( biasValue, scaleValue ));
		if ( PlaceholderValue( map, srgb: false ) is { } value ) return (null, Constant( biasValue + scaleValue * value ));

		foreach ( var key in keys )
			if ( parameters.Float( key ) is { } constant ) return (null, Constant( constant ));

		return (null, Constant( fallback ));
	}

	/// <summary>
	/// Light fixtures (lights_interactive, emissive_control, device diodes): surfaces glowing in their tint.
	/// </summary>
	static void Light( MaterialParameters parameters, MaterialDescription description )
	{
		Standard( parameters, description );
		description.Hidden = false;

		if ( description.Emission != Vector3.Zero ) return;

		var color = Tint( parameters, "EmissiveColor" ) is { } emissiveColor && emissiveColor != Vector3.Zero
			? emissiveColor
			: Tint( parameters, TintKeys ) ?? Vector3.One;
		var ev = parameters.Float( "EmissiveEV" ) is > 0 and var e ? e : parameters.Float( "Zone0EmissiveEV" ) ?? 0;

		description.EmissiveMap = Real( parameters.Ref( EmissiveKeys ) );
		description.Emission = color * EmissiveScale( ev );
	}

	/// <summary>
	/// Neon signs and tubes: uniform glowing color. Image signs (neon_parallax) glow with their picture instead.
	/// </summary>
	static void Sign( GameMount mount, MaterialParameters parameters, MaterialDescription description )
	{
		if ( parameters.TemplateName.StartsWith( "neon_parallax" ) )
		{
			ImageSign( mount, parameters, description );
			return;
		}

		var color = Tint( parameters, "ColorOneStart" ) ?? Tint( parameters, "color" ) ?? Vector3.One;

		description.Tint = ScreenGlass;
		description.RoughnessRange = Constant( parameters.Float( "Roughness" ) ?? 0.2f );
		description.Emission = color * EmissiveScale( parameters.Float( "EmissiveEV" ) ?? 6 );
	}

	/// <summary>
	/// A sign's picture glowing on dark glass, cut out by its alpha, like the megabuildings' numbers. Without its
	/// picture (some aren't shipped) a sign would only be a glowing slab, so it's hidden like a blank screen.
	/// Gradient-mapped pictures glow in their own colours: the gradient only recolours albedo here.
	/// </summary>
	static void ImageSign( GameMount mount, MaterialParameters parameters, MaterialDescription description )
	{
		var image = Picture( mount, parameters.Ref( "BaseColor" ) );
		if ( image is null )
		{
			description.Hidden = true;
			return;
		}

		var scale = parameters.Vector( "BaseColorScale" ) is { } s ? new Vector3( s.x, s.y, s.z ) : Vector3.One;

		description.ColorMap = image;
		description.ColorUv = new Vector4(
			parameters.Float( "UvTilingX" ) ?? 1, parameters.Float( "UvTilingY" ) ?? 1,
			parameters.Float( "UvOffsetX" ) ?? 0, parameters.Float( "UvOffsetY" ) ?? 0 );
		description.AlphaTest = parameters.Float( "AlphaThreshold" ) ?? 0.5f;
		description.Tint = ScreenGlass;
		description.RoughnessRange = Constant( 0.2f );
		description.EmissiveMap = image;
		description.Emission = scale * EmissiveScale( parameters.Float( "EmissiveEV" ) ?? 6 );
	}

	/// <summary>
	/// Screens and ads: dark glass showing their image as emission, playing it if it's a sheet of frames.
	/// </summary>
	static void Screen( GameMount mount, MaterialParameters parameters, MaterialDescription description )
	{
		var image = Picture( mount, parameters.Ref( ScreenKeys ) );
		if ( image is null )
		{
			description.Hidden = true;
			return;
		}

		var tint = parameters.IsSet( "HSV_Mod" ) && parameters.Vector( "HSV_Mod" ) is { } hsv
			? HsvToRgb( hsv.x, Math.Clamp( hsv.y, 0, 1 ) )
			: Tint( parameters, "Color" ) ?? Vector3.One;
		var ev = parameters.Float( "EmissiveEV" ) ?? parameters.Float( "Emissive" ) ?? 3;

		description.Tint = ScreenGlass;
		description.RoughnessRange = Constant( 0.1f );
		description.ColorUv = new Vector4( 1, 1, parameters.Float( "TextureOffsetX" ) ?? 0, parameters.Float( "TextureOffsetY" ) ?? 0 );
		Flipbook( description, parameters.Float( "TilesWidth" ), parameters.Float( "TilesHeight" ), parameters.Float( "PlaySpeed" ) );
		description.EmissiveMap = image;
		description.Emission = tint * EmissiveScale( ev );

		if ( parameters.TemplateName.Contains( "transparent" ) )
		{
			// Stickers and overlays: the image's alpha cuts it out, nothing but its glow shows.
			description.Translucent = true;
			description.ColorMap = image;
			description.Tint = Vector3.Zero;
		}
	}

	/// <summary>
	/// LED boards set into pavements and road medians (diode_pavements): a picture glowing through a grid of diodes,
	/// scrolling across it. The picture can be one row of a sheet of signs.
	/// </summary>
	static void Diodes( GameMount mount, MaterialParameters parameters, MaterialDescription description )
	{
		var sign = Picture( mount, parameters.Ref( "SignTexture" ) );
		if ( sign is null )
		{
			description.Hidden = true;
			return;
		}

		var rows = parameters.Float( "NumberOfRows" ) is >= 1 and var n ? n : 1;
		var tilingAndScroll = parameters.Vector( "DiodesTilingAndScrollSpeed" ) ?? default;

		description.Tint = ScreenGlass;
		description.RoughnessRange = Constant( 0.3f );
		description.EmissiveMap = sign;
		description.ColorUv = new Vector4( 1, 1 / rows, 0, (parameters.Float( "DisplayRow" ) ?? 0) / rows );
		description.UvScroll = new Vector2( tilingAndScroll.z, tilingAndScroll.w );
		description.Emission = Vector3.One * EmissiveScale( parameters.Float( "EmissiveEV" ) ?? 3 );
	}

	/// <summary>
	/// Frames the first tile of a sheet of columns by rows, and plays the sheet at a frame rate if it holds more than
	/// one whole frame. Fractional counts (1.66 on some holo signs) only scale the image; below 1 counts as 1.
	/// </summary>
	static void Flipbook( MaterialDescription description, float? columns, float? rows, float? framesPerSecond )
	{
		var x = columns is >= 1 and var c ? c : 1;
		var y = rows is >= 1 and var r ? r : 1;
		description.ColorUv = new Vector4( description.ColorUv.x / x, description.ColorUv.y / y, description.ColorUv.z, description.ColorUv.w );
		description.NormalUv = new Vector4( description.NormalUv.x / x, description.NormalUv.y / y, description.NormalUv.z, description.NormalUv.w );

		if ( framesPerSecond is > 0 and var fps && MathF.Floor( x ) * MathF.Floor( y ) > 1 )
			description.Flipbook = new Vector3( x, y, fps );
	}

	/// <summary>
	/// In-game UI screens render dynamic UI that doesn't exist here: show them switched off.
	/// </summary>
	static void ScreenOff( MaterialDescription description )
	{
		description.Tint = ScreenGlass;
		description.RoughnessRange = Constant( 0.1f );
	}

	static void Fluid( MaterialParameters parameters, MaterialDescription description )
	{
		description.Translucent = true;
		description.Tint = Tint( parameters, "TintColor" ) ?? Vector3.One;
		description.Opacity = parameters.Float( "Opacity" ) is > 0 and var opacity ? opacity : FluidOpacity;
		description.RoughnessRange = Constant( 0.05f );
	}

	/// <summary>
	/// Hair cards: color comes from the hair profile's gradients, looked up by the strand gradient and ID maps.
	/// </summary>
	static void Hair( GameMount mount, MaterialParameters parameters, MaterialDescription description )
	{
		var root = mount.OpenCr2w( parameters.Ref( "HairProfile" ) )?.Root;

		description.ColorMap = parameters.Ref( "Strand_Gradient" );
		description.MaskMap = parameters.Ref( "Strand_ID" );
		description.OpacityMap = parameters.Ref( "Strand_Alpha" );
		description.RoughnessRange = Constant( HairRoughness );
		description.TwoSided = true;
		description.AlphaTest = parameters.Float( "AlphaCutoff" ) is > 0 and < 1 and var cutoff ? cutoff : CutoutReference;

		if ( root?.Type == "CHairProfile" )
		{
			description.GradientMode = 2;
			description.GradientPixels = HairGradient( root );
		}
		else
		{
			description.Tint = UntexturedGrey;
		}
	}

	/// <summary>
	/// Editor placeholder maps stand for a constant: 1, 0, 0.5 grey or a flat normal. Templates also default to test
	/// maps (level design checkers), which stand for nothing.
	/// </summary>
	static bool IsPlaceholder( RedResourceRef texture ) => texture?.Path is { } path && (
		path.StartsWith( @"engine\textures\", StringComparison.OrdinalIgnoreCase ) ||
		path.StartsWith( @"base\materials\placeholder\", StringComparison.OrdinalIgnoreCase ) ||
		path.StartsWith( @"base\surfaces\materials\default\", StringComparison.OrdinalIgnoreCase ) ||
		path.StartsWith( @"test\", StringComparison.OrdinalIgnoreCase ));

	/// <summary>
	/// The map unless it's a placeholder.
	/// </summary>
	static RedResourceRef Real( RedResourceRef texture ) => texture is null || IsPlaceholder( texture ) ? null : texture;

	/// <summary>
	/// The picture a sign or a screen shows, if it has a real one that's shipped. Some aren't, and the sign would be a
	/// blank glowing slab.
	/// </summary>
	static RedResourceRef Picture( GameMount mount, RedResourceRef texture ) => Real( texture ) is { } real && mount.Exists( real ) ? real : null;

	/// <summary>
	/// The constant a placeholder map stands for; null for real maps and placeholders without one.
	/// </summary>
	static float? PlaceholderValue( RedResourceRef texture, bool srgb )
	{
		if ( !IsPlaceholder( texture ) ) return null;

		var name = System.IO.Path.GetFileNameWithoutExtension( texture.Path.Replace( '\\', '/' ) ).ToLowerInvariant();
		if ( name.Contains( "white" ) ) return 1;
		if ( name.Contains( "black" ) ) return 0;
		if ( name.Contains( "grey" ) || name.Contains( "gray" ) ) return srgb ? RedColor.ToLinear( 128 ) : 0.5f;
		return null;
	}

	static Vector3 HsvToRgb( float hue, float saturation )
	{
		var h = (hue % 1 + 1) % 1 * 6;
		var x = 1 - MathF.Abs( h % 2 - 1 );
		var rgb = h switch
		{
			< 1 => new Vector3( 1, x, 0 ),
			< 2 => new Vector3( x, 1, 0 ),
			< 3 => new Vector3( 0, 1, x ),
			< 4 => new Vector3( 0, x, 1 ),
			< 5 => new Vector3( x, 0, 1 ),
			_ => new Vector3( 1, 0, x ),
		};

		return Vector3.Lerp( Vector3.One, rgb, saturation );
	}

	/// <summary>
	/// Row 0: root-to-tip gradient. Row 1: strand ID gradient. sRGB RGBA8.
	/// </summary>
	static byte[] HairGradient( RedObject profile )
	{
		const int width = MaterialDescription.GradientWidth;
		var pixels = new byte[width * 2 * 4];
		FillGradient( profile.Objects( "gradientEntriesRootToTip" ), pixels.AsSpan( 0, width * 4 ) );
		FillGradient( profile.Objects( "gradientEntriesID" ), pixels.AsSpan( width * 4, width * 4 ) );
		return pixels;
	}

	static void FillGradient( IEnumerable<RedObject> entries, Span<byte> row )
	{
		var stops = entries
			.Select( e => (Position: e.Float( "value" ), Color: e.Object( "color" )) )
			.OrderBy( s => s.Position )
			.ToArray();

		var count = row.Length / 4;
		for ( var i = 0; i < count; i++ )
		{
			var t = i / (float)(count - 1);
			var color = stops.Length == 0 ? new Vector4( 255 ) : Sample( stops, t );
			row[i * 4 + 0] = (byte)color.x;
			row[i * 4 + 1] = (byte)color.y;
			row[i * 4 + 2] = (byte)color.z;
			row[i * 4 + 3] = 255;
		}
	}

	static Vector4 Sample( (float Position, RedObject Color)[] stops, float t )
	{
		static Vector4 Bytes( RedObject color ) => color is null
			? new Vector4( 0, 0, 0, 255 )
			: new Vector4( color.Integer( "Red" ), color.Integer( "Green" ), color.Integer( "Blue" ), color.Integer( "Alpha" ) );

		if ( t <= stops[0].Position ) return Bytes( stops[0].Color );

		for ( var i = 1; i < stops.Length; i++ )
		{
			if ( t > stops[i].Position ) continue;

			var span = stops[i].Position - stops[i - 1].Position;
			var f = span > 0 ? (t - stops[i - 1].Position) / span : 1;
			return Vector4.Lerp( Bytes( stops[i - 1].Color ), Bytes( stops[i].Color ), f );
		}

		return Bytes( stops[^1].Color );
	}

	/// <summary>
	/// value = map * scale + bias, as a lerp range.
	/// </summary>
	public static Vector2 Range( float bias, float scale ) => new( Math.Clamp( bias, 0, 1 ), Math.Clamp( bias + scale, 0, 1 ) );

	public static Vector2 Constant( float value ) => new( Math.Clamp( value, 0, 1 ), Math.Clamp( value, 0, 1 ) );

	/// <summary>
	/// Windows onto rooms: a dim matte interior by day, and at night the light of the rooms behind it,
	/// <paramref name="rooms"/> deciding which are lit (see <see cref="MaterialDescription.WindowRooms"/>).
	/// </summary>
	static void Windows( MaterialDescription description, Vector3 night, Vector4 rooms )
	{
		description.ColorMap = null;
		description.NormalMap = null;
		description.Tint = WindowInterior;
		description.RoughnessMap = null;
		description.RoughnessRange = Constant( WindowInteriorRoughness );
		description.MetalnessMap = null;
		description.MetalnessRange = default;
		description.EmissiveMap = null;
		description.Emission = night * LitRoom;
		description.WindowRooms = rooms;
	}

	/// <summary>
	/// The rooms behind a window (window_parallax_interior and its proxy), see <see cref="InteriorDescription"/>.
	/// Null without pictures of rooms.
	/// </summary>
	static InteriorDescription Rooms( GameMount mount, MaterialParameters parameters )
	{
		if ( Real( parameters.Ref( "RoomAtlas" ) ) is not { } rooms ) return null;

		// The grid counts the atlas's rows, then its columns, then gives a picture's proportions. Materials that
		// leave it all zero get the template's: four square pictures in a row.
		var grid = parameters.Vector( "AtlasGridUvRatio" ) is { x: >= 1, y: >= 1 } set ? set : new Vector4( 1, 4, 1, 1 );
		var backWall = AtlasBackWalls[Math.Clamp( (int)(parameters.Float( "AtlasDepth" ) ?? 1), 1, AtlasBackWalls.Length ) - 1];

		// A picture is taken from as far off as its room is wide (or high, if that's more), so the back wall of a
		// wide room comes out larger in it than a square room's
		var depth = 1 / (1 - backWall) - 1;
		var widest = Math.Max( Math.Max( grid.z, grid.w ), 0.01f );

		var furniture = Real( parameters.Ref( "LayerAtlas" ) );
		var curtains = Real( parameters.Ref( "Curtain" ) );
		var glass = Real( parameters.Ref( "WindowTexture" ) );
		var districts = Real( parameters.Ref( "ColorOverlayTexture" ) );

		float Length( string key, float fallback ) => parameters.Float( key ) is > 0 and var length ? length : fallback;
		float Share( string key, float fallback ) => Math.Clamp( parameters.Float( key ) ?? fallback, 0, 1 );

		// The game gives a plane's depth as a share d, 0 at the pane and 1 endlessly far in: d / (1 - d) meters
		float Nearness( string key, float fallback )
		{
			var share = Math.Clamp( parameters.Float( key ) ?? fallback, 0.02f, 0.98f );
			return (1 - share) / share;
		}

		bool Srgb( RedResourceRef texture ) => texture is null || TextureConverter.NeedsShaderSrgbDecode( mount, texture );

		return new InteriorDescription
		{
			Rooms = rooms,
			Furniture = furniture,
			Curtains = curtains,
			Glass = glass,
			Districts = districts,
			RoomsSrgb = Srgb( rooms ),
			FurnitureSrgb = Srgb( furniture ),
			CurtainsSrgb = Srgb( curtains ),
			GlassSrgb = Srgb( glass ),
			DistrictsSrgb = Srgb( districts ),
			RoomSize = new Vector3( Length( "roomWidth", 6 ), Length( "roomHeight", 4 ), Length( "roomDepth", 4 ) ),
			Layout = new Vector4(
				parameters.Float( "positionXoffset" ) ?? 0, parameters.Float( "positionYoffset" ) ?? 0,
				Math.Max( parameters.Float( "scaleXrandomization" ) ?? 0, 0 ), Math.Max( parameters.Float( "positionXrandomization" ) ?? 0, 0 ) ),
			Pictures = new Vector2( MathF.Floor( grid.y ), MathF.Floor( grid.x ) ),
			Perspective = new Vector2( depth, widest / (widest + 1 / depth) ),
			FurnitureNearness = Nearness( "LayerDepth", 0.4f ),
			Blinds = new Vector4( Nearness( "CurtainDepth", 0.3f ), Share( "CurtainMaxCover", 0.4f ), Math.Max( parameters.Float( "CurtainCoverRandomize" ) ?? 0.5f, 0 ), Share( "CurtainAlpha", 0.9f ) ),
			Emission = (Tint( parameters, "TintColorAtNight" ) ?? Vector3.One) * EmissiveScale( parameters.Float( "EmissiveEV" ) ?? 4 ) * RoomLamps,
			Lights = new Vector2( Share( "AmountTurnOffAtNight", 0.2f ), Share( "LightsTempVariationAtNight", 0 ) ),
		};
	}

	/// <summary>
	/// Game emissives are in exposure values relative to the scene; s&amp;box has no matching exposure, so
	/// brighter EVs are clamped to stay readable instead of blowing out.
	/// </summary>
	static float EmissiveScale( float ev ) => Math.Min( MathF.Pow( 2, ev ), MaxEmissiveScale );
}
