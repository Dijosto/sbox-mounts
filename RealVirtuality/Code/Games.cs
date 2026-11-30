namespace RealVirtuality;

/// <summary>
/// Arma 2 and the titles built on it share one content tree under ca/.
/// </summary>
public abstract class Arma2FamilyMount : RvGameMount
{
	const long Arma2 = 33910;
	const long Arma2Free = 33900;
	protected const long OperationArrowhead = 33930;

	static readonly WorldProfile Autumn = new()
	{
		SatelliteTint = 0.40f
	};

	static readonly GameProfile SharedProfile = new()
	{
		CharacterConfigs =
		[
			"ca/characters/config.bin", "ca/characters/heads/config.bin", "ca/characters2/config.bin",
			"ca/characters_e/config.bin", "ca/characters_e/heads/config.bin"
		],
		HeadProxy = "ca/characters/heads/bysta",
		CharacterPivots = "ca/anims/characters/data/skeleton/skeletonpivots.p3d",
		AnimalFolder = "ca/animals",
		BackpackProxy = "ca/weapons_e/ammoboxes/us_bag",
		EffectAtlas = "ca/data/particleeffects/universal/universal.p3d",
		SkyDisc = "ca/data/data/sky_almostclear_lco.paa",
		WaterNormal = "ca/data/data/water2_nohq.paa",
		SunHaloTexture = "ca/data/data/slunce_ca.paa",
		LensFlareTextures =
		[
			"ca/data/data/flare1_ca.paa", "ca/data/data/flare2_ca.paa", "ca/data/data/flare3_ca.paa",
			"ca/data/data/flare4_ca.paa", "ca/data/data/flare5_ca.paa", "ca/data/data/flare6_ca.paa"
		],
		TwoSidedFoliage = true,
		FixedPartFolders =
		[
			"ca/buildings", "ca/structures", "ca/misc/", "ca/misc2/", "ca/misc3/", "ca/misc_e/",
			"ca/weapons/ammoboxes/", "ca/signs2/", "ca/plants2/clutter/", "ca/plants_e/clutter/",
			"ca/water2/", "ca/air_e/uh60m/data/m134mounting/"
		],
		FixedPartModels =
		[
			"ca/wheeled/hmmwv_wreck", "ca/wheeled/uaz_wreck", "ca/tracked/m1a2_tusk_wreck", "ca/tracked/t72_wreck",
			"ca/wheeled2/hmmwv/m997a2_ambulance/data/stretcher/stretcher",
			"ca/air_d_baf/merlinhc3_int_baf", "ca/weapons_e/ammoboxes/backpack_us_assault",
			"ca/air/mk82_rack", "ca/air/falanga_pod", "ca/air_e/falanga_pod", "ca/air/alq_131", "ca/air_e/alq_131"
		],
		InteriorProxyFolders = ["ca/wheeled_e/", "ca/wheeled_acr/"],
		WeaponRacks =
		[
			"ca/misc2/gunrack1.p3d", "ca/misc2/gunrack2.p3d", "ca/misc3/wf/wf_barracks_west.p3d", "ca/misc_e/wf/wf_barracks_west_ep1.p3d"
		],
		RackWeapons =
		[
			"ca/weapons/m4a1_aim", "ca/weapons/m16_proxy", "ca/weapons/m1014/m1014", "ca/weapons_e/scar/mk16_std_holo_laser_grip"
		],
		Worlds =
		{
			["utes"] = new()
			{
				SpawnMetres = (3500, 3600), // Airfield
				SatelliteTint = Autumn.SatelliteTint
			},
			["chernarus"] = Autumn
		}
	};

	internal override GameProfile Profile => SharedProfile;

	protected bool AddArma2( InitializeContext context ) =>
		AddRoot( context, Arma2, "AddOns", "Dta" ) || AddRoot( context, Arma2Free, "AddOns", "Dta" );

	protected bool AddOperationArrowhead( InitializeContext context )
	{
		AddRoot( context, OperationArrowhead, "Common" );
		return AddRoot( context, OperationArrowhead, "Expansion/AddOns", "Expansion/Dta" );
	}
}

public sealed class Arma2Mount : Arma2FamilyMount
{
	public override string Ident => "arma2";
	public override string Title => "Arma 2";
	public override long? SteamAppId => 33910;

	protected override bool Discover( InitializeContext context ) => AddArma2( context );
}

public sealed class OperationArrowheadMount : Arma2FamilyMount
{
	public override string Ident => "arma2oa";
	public override string Title => "Arma 2: Operation Arrowhead";
	public override long? SteamAppId => OperationArrowhead;

	protected override bool Discover( InitializeContext context )
	{
		// Combined Operations installs share the base-game addons.
		AddArma2( context );
		return AddOperationArrowhead( context );
	}
}

public sealed class Arma3Mount : RvGameMount
{
	const long AppId = 107410;

	/// <summary>
	/// Official addon roots in release order, after the core and base game.
	/// </summary>
	static readonly string[] Expansions =
	[
		"Curator", "Kart", "Heli", "Mark", "Expansion", "Jets", "Argo",
		"Orange", "Tacops", "Tank", "Enoch", "Contact", "AoW"
	];

	static readonly GameProfile ArmaProfile = new()
	{
		CharacterConfigs = ["a3/characters_f/config.bin", "a3/characters_f/heads/config.bin", "a3/characters_f_bootcamp/common/config.bin"],
		HeadProxy = "a3/characters_f/proxies/head_male",
		CharacterPivots = "a3/anims_f/data/skeleton/skeletonpivots.p3d",
		DefaultFaceType = "Man_A3",
		// View Geometry has separate limb hulls. Fire Geometry also contains overlapping armour and twist-bone selections.
		CharacterCollisionLod = LodResolution.ViewGeometry,
		StreetLampFolder = "a3/structures_f/civ/lamps/",
		RunwayLightFolder = "a3/roads_f/runway/runwaylights/",
		SwitchedLenses =
		[
			"a3/data_f/lights/car_headlight_emit.rvmat",
			"a3/data_f/lights/car_rearsidelights_emit.rvmat",
			"a3/data_f/lights/car_brakelight_emit.rvmat",
			"a3/data_f/lights/car_returnlight_emit.rvmat"
		],
		SmallPropsUseRoadType = true,
		ScatterModels =
		[
			"a3/rocks_f/sharp/sharpstones_erosion.p3d",
			"a3/rocks_f/water/w_sharpstones_erosion.p3d",
			"a3/structures_f/civ/garbage/garbage_square3_f.p3d",
			"a3/structures_f/civ/garbage/garbage_square5_f.p3d"
		],
		SkyDisc = "a3/data_f/sky_clear_lco.paa",
		WaterNormal = "a3/data_f/water2_nohq.paa",
		ShoreFoam = "a3/data_f/edgefoam_dxt1.paa",
		SunHaloTexture = "a3/data_f/slunce_ca.paa",
		LensFlareTextures =
		[
			"a3/data_f/flare1_ca.paa", "a3/data_f/flare2_ca.paa", "a3/data_f/flare3_ca.paa",
			"a3/data_f/flare4_ca.paa", "a3/data_f/flare5_ca.paa", "a3/data_f/flare6_ca.paa"
		],
		TwoSidedFoliage = true,
		SoftCutoutFolders = ["a3/plants_f", "a3/vegetation_f_exp", "a3/vegetation_f_enoch"],
		ConfiguredDetailRange = true,
		TerrainSurfaceConfigs = ["a3/map_data/config.bin"],
		FallbackEnvironment = "a3/map_stratis/data/env_land_clearsky_ca.paa",
		Worlds =
		{
			// Lighting, sky tint, fog, ground blend limits, and mid-detail neutrality are read from
			// CfgWorlds at runtime; keep only optional per-island art/spawn tweaks here. No config gives
			// a parallax depth, so Altis keeps the one matched by eye.
			["stratis"] = new()
			{
				SpawnMetres = (2020, 5320) // Airfield military offices
			},
			["altis"] = new()
			{
				ParallaxScale = 0.0325f,
				GroundCoverTintStrength = 0.35f
			},
			["tanoa"] = new()
			{
				SatelliteTint = 0.65f,
				GroundCoverHue = 0.65f
			}
		}
	};

	public override string Ident => "arma3";
	public override string Title => "Arma 3";
	public override long? SteamAppId => AppId;

	internal override GameProfile Profile => ArmaProfile;

	protected override bool Discover( InitializeContext context )
	{
		if ( !AddRoot( context, AppId, "Addons", "Dta" ) )
			return false;

		foreach ( var expansion in Expansions )
			AddRoot( context, AppId, $"{expansion}/Addons" );

		return true;
	}
}

/// <summary>
/// Standalone DayZ keeps Real Virtuality's archives, models, textures and islands under dz/.
/// Its characters are animated by another system, so they are mounted as models only.
/// </summary>
public sealed class DayZMount : RvGameMount
{
	const long AppId = 221100;

	static readonly WorldProfile Autumn = new()
	{
		// The islands set no terrain blend limits, so these are the engine's.
		GroundBlendLimits = new Vector2( 0.85f, 0.15f ),
		// The grass takes the colour of the field it grows in.
		GroundCoverHue = 1
	};

	static readonly GameProfile DayZProfile = new()
	{
		AnimalFolder = "dz/animals",
		TerrainSurfaceConfigs = ["dz/surfaces/config.bin", "dz/surfaces_bliss/config.bin"],
		SoftCutoutFolders = ["dz/plants"],
		GroundCoverMatchesField = true,
		ConfiguredDetailRange = true,
		TwoSidedFoliage = true,
		MatteGround = true,
		SmallPropsUseRoadType = true,
		// Chernarus has a million road triangles. At the terrain's own 60 m cells a pixel tests up to 11,000 of them.
		RoadGridScale = 8,
		FlowMapSuffix = "_flowmap_ca.paa",
		PlaceholderProxies = ["crew_"],
		EmptyTextureHides = false,
		// Loot and buildable parts under dz/gear are left out.
		FixedProxyFolders = ["dz/structures", "dz/vehicles/", "dz/plants", "dz/rocks", "dz/water"],
		SkyDisc = "dz/data/data/sky_almostclear_lco.paa",
		WaterNormal = "dz/data/data/water2_nohq.paa",
		SunHaloTexture = "dz/data/data/slunce_ca.paa",
		LensFlareTextures =
		[
			"dz/data/data/flare1_ca.paa", "dz/data/data/flare2_ca.paa", "dz/data/data/flare3_ca.paa",
			"dz/data/data/flare4_ca.paa", "dz/data/data/flare5_ca.paa", "dz/data/data/flare6_ca.paa"
		],
		Worlds =
		{
			["chernarusplus"] = Autumn,
			["enoch"] = Autumn
		}
	};

	public override string Ident => "dayz";
	public override string Title => "DayZ";
	public override long? SteamAppId => AppId;

	internal override GameProfile Profile => DayZProfile;

	protected override bool Discover( InitializeContext context )
	{
		if ( !AddRoot( context, AppId, "Addons", "dta" ) )
			return false;

		AddRoot( context, AppId, "sakhal/Addons" );
		AddRoot( context, AppId, "nasdara/addons" );
		return true;
	}
}
