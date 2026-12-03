using Cyberpunk2077.Red;

namespace Cyberpunk2077;

/// <summary>
/// What a game material maps to in <c>shaders/cyberpunk2077.shader</c>. Pure data, so it can be worked out
/// on any thread; <see cref="MaterialConverter.Build"/> turns it into an engine material on the main thread.
/// </summary>
/// <remarks>
/// Descriptions compare by value, and the mount's <see cref="MaterialCache"/> builds one material per distinct
/// description: thousands of meshes carry their own copies of the same few materials. Don't change one once it's
/// been handed over.
/// </remarks>
internal sealed record MaterialDescription
{
	public RedResourceRef ColorMap;
	public RedResourceRef NormalMap;
	public RedResourceRef RoughnessMap;
	public RedResourceRef MetalnessMap;
	public RedResourceRef EmissiveMap;
	public RedResourceRef OpacityMap;
	public RedResourceRef MaskMap;

	/// <summary>
	/// Gradient lookup texture for <see cref="GradientMode"/>, unless <see cref="GradientPixels"/> is set.
	/// </summary>
	public RedResourceRef GradientMap;

	/// <summary>
	/// A gradient built from data (hair profiles): <see cref="GradientWidth"/> × 2 sRGB RGBA8 pixels.
	/// </summary>
	public byte[] GradientPixels;

	public const int GradientWidth = 64;

	public bool ColorSrgb = true;
	public bool EmissiveSrgb = true;
	public bool GradientSrgb = true;

	/// <summary>
	/// UV scale (xy) and offset (zw) for the color, roughness, metalness and emissive maps.
	/// </summary>
	public Vector4 ColorUv = new( 1, 1, 0, 0 );

	public Vector4 NormalUv = new( 1, 1, 0, 0 );

	/// <summary>
	/// A sheet of frames played across the color and normal maps: columns, rows and frames per second, with
	/// <see cref="ColorUv"/> and <see cref="NormalUv"/> framing the first. Zero speed for none.
	/// </summary>
	public Vector3 Flipbook = new( 1, 1, 0 );

	/// <summary>
	/// Scrolling of the color and normal maps, in UVs per second.
	/// </summary>
	public Vector2 UvScroll;

	public Vector3 Tint = Vector3.One;

	/// <summary>
	/// Roughness and metalness are lerp( x, y, map.r ).
	/// </summary>
	public Vector2 RoughnessRange = new( 0, 1 );

	public Vector2 MetalnessRange = new( 0, 0 );
	public float NormalStrength = 1;
	public Vector3 Emission;

	/// <summary>
	/// Lit windows: a room's width and height in inches, the share of rooms left dark, and how far their light's colour
	/// temperature varies. <see cref="Emission"/> then only shows at night, room by room. Zero for anything else.
	/// </summary>
	public Vector4 WindowRooms;
	public float Opacity = 1;

	/// <summary>
	/// Alpha test reference, or 0 for no alpha test.
	/// </summary>
	public float AlphaTest;

	public bool Translucent;
	public bool TwoSided;

	/// <summary>
	/// A SpeedTree billboard: a star of one-sided cards, one per view of the tree, faded in only while facing the camera.
	/// </summary>
	public bool Billboard;

	/// <summary>
	/// Terrain. Its tiled layers get their repetition broken up with random rotations and offsets, which only suits
	/// surfaces without a direction to their texture (bricks, planks and road markings would come out crooked). And
	/// it's never metallic: the terrain templates' metalness levels give mud full metalness and sand over half, values
	/// the terrain shader evidently ignores, since nothing in the game's terrain looks like metal.
	/// </summary>
	public bool Terrain;

	/// <summary>
	/// 0: color map. 1: color map red looked up in the gradient. 2: hair, see the shader.
	/// </summary>
	public int GradientMode;

	/// <summary>
	/// Nothing worth drawing: effect-only shaders (holograms, overlays) and unconfigured placeholder materials.
	/// Meshes skip chunks using it.
	/// </summary>
	public bool Hidden;

	/// <summary>
	/// Drawn over another surface in the same place (decals, stickers, cutouts, glass): pulled towards the camera
	/// to win the depth test against it.
	/// </summary>
	public bool Overlay;

	/// <summary>
	/// Set for multilayered materials, which use their own shader and ignore the single-layer fields.
	/// </summary>
	public MultilayerDescription Multilayer;

	/// <summary>
	/// Set for vehicle paint: the clear coat over some of its layers.
	/// </summary>
	public ClearCoat Coat;

	/// <summary>
	/// Set for windows onto rooms, which use their own shader and ignore the single-layer fields.
	/// </summary>
	public InteriorDescription Interior;

	/// <summary>
	/// Every texture the built material samples.
	/// </summary>
	public IEnumerable<RedResourceRef> Textures()
	{
		RedResourceRef[] maps = [ColorMap, NormalMap, RoughnessMap, MetalnessMap, EmissiveMap, OpacityMap, MaskMap, GradientPixels is null ? GradientMap : null];
		foreach ( var map in maps )
			if ( map is not null ) yield return map;

		if ( Interior is not null )
		{
			foreach ( var map in Interior.Textures() ) yield return map;
		}

		if ( Multilayer is null ) yield break;

		if ( Multilayer.GlobalNormal is not null ) yield return Multilayer.GlobalNormal;
		if ( Multilayer.MacroColor is not null ) yield return Multilayer.MacroColor;
		foreach ( var layer in Multilayer.Layers )
		{
			RedResourceRef[] layerMaps = [layer.Color, layer.Normal, layer.Roughness, layer.Metalness, layer.Microblend];
			foreach ( var map in layerMaps )
				if ( map is not null ) yield return map;
		}
	}
}

/// <summary>
/// A vehicle's lacquer, as its material (vehicle_destr_blendshape) sets it: over the setup's layers
/// <paramref name="FirstLayer"/> to <paramref name="LastLayer"/>, a smooth glossy coat reflecting in
/// <paramref name="Reflection"/>. Seen through the coat, the paint shifts from <paramref name="Facing"/> where it faces
/// the viewer to <paramref name="Grazing"/> towards its edges, faster the higher <paramref name="Shift"/>.
/// </summary>
internal sealed record ClearCoat( float FirstLayer, float LastLayer, Vector3 Reflection, Vector3 Facing, Vector3 Grazing, float Shift )
{
	public bool Covers( LayerDefinition layer ) => layer.Index >= FirstLayer && layer.Index <= LastLayer;
}
