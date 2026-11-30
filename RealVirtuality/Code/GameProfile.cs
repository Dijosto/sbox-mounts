namespace RealVirtuality;

/// <summary>
/// Per-game constants that differ between Real Virtuality titles.
/// </summary>
internal sealed class GameProfile
{
	/// <summary>
	/// Configs that define the soldier faces and heads.
	/// </summary>
	public string[] CharacterConfigs = [];

	/// <summary>
	/// The proxy on a soldier's body that the configured head model replaces.
	/// </summary>
	public string HeadProxy;

	/// <summary>
	/// The model whose memory points are the pivots of the shared human skeleton.
	/// </summary>
	public string CharacterPivots;

	/// <summary>
	/// The CfgFaces class used when a unit doesn't name one.
	/// </summary>
	public string DefaultFaceType = "Man";

	/// <summary>
	/// The level whose bone selections become ragdoll bodies. Falls back to Fire Geometry.
	/// </summary>
	public float CharacterCollisionLod = LodResolution.FireGeometry;

	/// <summary>
	/// Animal models outside this folder are found through their config class instead.
	/// </summary>
	public string AnimalFolder;

	/// <summary>
	/// The empty proxy a soldier's configured backpack is attached to.
	/// </summary>
	public string BackpackProxy;

	/// <summary>
	/// The model whose texture is the shared particle atlas.
	/// </summary>
	public string EffectAtlas;

	/// <summary>
	/// Street lamps here are swapped for their switched-off twin, which has unlit lens materials.
	/// </summary>
	public string StreetLampFolder;

	/// <summary>
	/// Runway fixtures here glow without a vehicle driving their lamp circuit.
	/// </summary>
	public string RunwayLightFolder;

	/// <summary>
	/// The game also gives the road map type to small props, so only very flat models are roads.
	/// </summary>
	public bool SmallPropsUseRoadType;

	/// <summary>
	/// Proxies under these folders are a fixed part of their model, like a building's interior and furniture,
	/// including the ones that hang from a bone.
	/// </summary>
	public string[] FixedProxyFolders = [];

	/// <summary>
	/// Proxies under these folders, or of these models, are a fixed part of their model unless they hang from a bone.
	/// Other proxies describe crew seats, optional stores, flags and damage states.
	/// </summary>
	public string[] FixedPartFolders = [];
	public HashSet<string> FixedPartModels = [];

	/// <summary>
	/// Vehicles under these folders keep their interiors in proxies.
	/// </summary>
	public string[] InteriorProxyFolders = [];

	/// <summary>
	/// Racks and barracks that display weapons, and the weapons they show, which are otherwise optional proxies.
	/// </summary>
	public HashSet<string> WeaponRacks = [];
	public HashSet<string> RackWeapons = [];

	/// <summary>
	/// Vehicle lens materials that only glow while their lamp is switched on, which nothing here does.
	/// </summary>
	public HashSet<string> SwitchedLenses = [];

	/// <summary>
	/// Proxies whose file name starts with one of these mark where something sits, like a vehicle's crew, and are never drawn.
	/// </summary>
	public string[] PlaceholderProxies = [];

	/// <summary>
	/// A config that retextures a selection with an empty name hides it. Otherwise the entry only holds its place in the list.
	/// </summary>
	public bool EmptyTextureHides = true;

	/// <summary>
	/// Placed models that are drawn but never collide.
	/// </summary>
	public HashSet<string> ScatterModels = [];

	/// <summary>
	/// Textures under these folders are cutouts with soft alpha, which fades away in the smaller mips
	/// and has to be raised to keep distant foliage whole.
	/// </summary>
	public string[] SoftCutoutFolders = [];

	/// <summary>
	/// The ground textures fade out over the island's own fullDetailDist to noDetailDist.
	/// </summary>
	public bool ConfiguredDetailRange;

	/// <summary>
	/// Ground cover is brightened or darkened so that its average matches the field under it.
	/// </summary>
	public bool GroundCoverMatchesField;

	/// <summary>
	/// Road lookup cells per terrain cell, along each side. A terrain pixel tests every road triangle in its
	/// lookup cell, so an island dense with road pieces and decals needs them small.
	/// </summary>
	public int RoadGridScale = 1;

	/// <summary>
	/// Bare ground has no specular highlight, and each road takes its shine from its own material.
	/// </summary>
	public bool MatteGround;

	/// <summary>
	/// Leaves and netting are lit from whichever side they are seen.
	/// </summary>
	public bool TwoSidedFoliage;

	/// <summary>
	/// Fresh water gets its own shader, and surfaces textured with a file ending in this flow.
	/// </summary>
	public string FlowMapSuffix;

	/// <summary>
	/// The hemispherical sky colour map.
	/// </summary>
	public string SkyDisc;

	public string WaterNormal;
	public string ShoreFoam;

	/// <summary>
	/// Game-specific sun halo (slunce_ca.paa) and lens flare ghost textures (flare1..6_ca.paa).
	/// </summary>
	public string SunHaloTexture;
	public string[] LensFlareTextures = [];

	/// <summary>
	/// The configs that hold the surfaces and clutter the islands share.
	/// </summary>
	public string[] TerrainSurfaceConfigs = [];

	/// <summary>
	/// The reflection panorama for islands that don't ship their own.
	/// </summary>
	public string FallbackEnvironment;

	/// <summary>
	/// Per-island overrides, by WRP file name.
	/// </summary>
	public Dictionary<string, WorldProfile> Worlds = new( StringComparer.OrdinalIgnoreCase );

	public WorldProfile World( string name ) => Worlds.GetValueOrDefault( name ) ?? WorldProfile.Default;
}

/// <summary>
/// Distance fog that replaces the one derived from the sky.
/// </summary>
internal sealed record FogProfile( float StartMetres, float AttenuationMetres, Color Color, float ColorScale, float SkyAffect );

/// <summary>
/// Per-island constants: where to spawn, how it is lit and how its terrain is tinted.
/// </summary>
internal sealed class WorldProfile
{
	public static readonly WorldProfile Default = new();

	/// <summary>
	/// Where the player starts. Otherwise a dry, gently sloped spot near the centre is picked.
	/// </summary>
	public (int East, int North)? SpawnMetres;

	public float? SunIntensity;
	public Color? SkyTint;
	public FogProfile Fog;

	public float WaveHeightMetres = 0.23f;

	/// <summary>
	/// How strongly the satellite image tints the ground textures.
	/// </summary>
	public float? SatelliteTint;

	/// <summary>
	/// The mid-distance detail texture is centred on its own mean rather than on mid grey.
	/// </summary>
	public bool NeutralMidDetail;

	public float? ParallaxScale;

	/// <summary>
	/// CfgWorlds terrainBlendMaxDarkenCoef and terrainBlendMaxBrightenCoef.
	/// </summary>
	public Vector2? GroundBlendLimits;

	public float GroundCoverHue;
	public float GroundCoverTintStrength = 1;
}
