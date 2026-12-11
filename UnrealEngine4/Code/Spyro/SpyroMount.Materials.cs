using System;
using Sandbox;
using UnrealEngine4.Formats;

namespace UnrealEngine4.Spyro;

public sealed partial class SpyroMount
{
	private protected override SurfaceInputs FindInputs( UnrealMaterial material )
	{
		var inputs = base.FindInputs( material );

		// A hill: rock tiled over its sides, and the level's grass where a mask over the whole of it says, in the
		// colours its fields of grass are given.
		if ( material.Textures.ContainsKey( "Mask" ) && material.Vectors.ContainsKey( "Albedo" ) && material.Vectors.ContainsKey( "Gradient - Top" ) )
		{
			inputs.Blend = ("Mask", 0);
			inputs.BlendTint = Ground( material );
			inputs.Repeat = new Vector2( material.Scalar( "Tiling X", 1 ), material.Scalar( "Tiling Y", 1 ) );
		}

		// What grows from the ground: the ground's colour at its root, its own picture toward its tip. How soon the
		// one gives way to the other is a power of the height up it, so over the whole of it the picture has the
		// share that power leaves it: grass is mostly the ground's colour, a flower mostly its own.
		if ( material.Textures.ContainsKey( "Tips - Albedo Texture" ) && material.Vectors.ContainsKey( "Albedo" ) )
		{
			inputs.Color ??= "Tips - Albedo Texture";
			inputs.Wash = Ground( material );
			inputs.WashAmount = 1 - 1 / (MathF.Max( material.Scalar( "Roots - Ground Color Falloff", 1 ), 0 ) + 1);
		}

		// Falling water. One texture holds its three masks: where its colour varies, its streaks, and its lines of
		// foam. It is its colour with half its variation and a quarter its streaks, as those masks cover it, the foam
		// laid over where its mask says, all of it running down.
		if ( material.Vectors.TryGetValue( "Water - Foam Color", out var foam ) && material.Vectors.TryGetValue( "Water - Base Color", out var water ) )
		{
			var varied = material.Vector( "Water - Base Variation", default );
			var streaks = material.Vector( "Water - Stripes Color", water );
			var body = new Color( water.r + varied.r * 0.5f, water.g + varied.g * 0.5f, water.b + varied.b * 0.5f );
			inputs.Tint = new Color( body.r + (streaks.r - body.r) * 0.25f, body.g + (streaks.g - body.g) * 0.25f, body.b + (streaks.b - body.b) * 0.25f );
			foreach ( var (texture, sampler) in material.Samples )
			{
				if ( sampler != "SAMPLERTYPE_Masks" ) continue;
				inputs.Blend = (texture, 2);
				inputs.BlendTint = foam;
				break;
			}
			inputs.Scroll = new Vector2( 0, -WaterFall );
		}

		// A fountain's falling water: its colour under the sky it mirrors, its ripples running down it.
		bool fountain = material.Scalars.ContainsKey( "Water_Flatness" ) && material.Scalars.ContainsKey( "Water_Speed_Y" );
		if ( fountain || (material.BlendMode == "BLEND_Translucent" && material.Textures.Count == 0 && material.Vectors.Count == 0 && material.Samples.Exists( sample => sample.Sampler == "SAMPLERTYPE_Normal" && sample.Texture.Contains( "water", StringComparison.OrdinalIgnoreCase ) )) )
		{
			inputs.Color = null;
			inputs.Tint = material.Vector( "Color", FountainWater ).WithAlpha( 1 );
			inputs.Smoothness = StillWater;
			inputs.Alpha = Math.Clamp( material.Scalar( "Opacity", 1 ), 0, 1 ) * FountainCover;
			foreach ( var (texture, sampler) in material.Samples )
			{
				if ( sampler != "SAMPLERTYPE_Normal" ) continue;
				inputs.Normal = texture;
				break;
			}
			inputs.Repeat = new Vector2( material.Scalar( "U Tiling", 5 ), material.Scalar( "V TIling ", 3 ) );
			float pace = material.Scalar( "Time_Multiplier", 2 ) * FountainPace;
			inputs.Scroll = new Vector2( material.Scalar( "Water_Speed_X", 0.1f ), material.Scalar( "Water_Speed_Y", -1 ) ) * pace;
			inputs.Relief = Math.Clamp( 2 - 2 * material.Scalar( "Water_Flatness", 0.97f ), 0.1f, 1 );
		}

		// Snow that glitters: its grey made bright by how much it is boosted.
		if ( inputs.Color is null && material.Scalars.ContainsKey( "Flake Scale" ) && material.Vectors.TryGetValue( "Base Color", out var snowBase ) )
		{
			float boost = material.Scalar( "Boost", SnowBoost );
			inputs.Tint = new Color( MathF.Min( snowBase.r * boost, 1 ), MathF.Min( snowBase.g * boost, 1 ), MathF.Min( snowBase.b * boost, 1 ) );
		}

		// Rock under the same snow: the snow lies, sharp-edged, on what faces up.
		if ( inputs.Color is not null && inputs.Color2 is null && material.Scalars.ContainsKey( "Flake Scale" ) && material.Scalars.ContainsKey( "Sharpness" ) && material.Scalars.ContainsKey( "Bias" ) && material.Vectors.TryGetValue( "Base Color", out var lying ) )
		{
			float boost = material.Scalar( "Boost", SnowBoost );
			inputs.LayerPlain = true;
			inputs.Tint2 = new Color( MathF.Min( lying.r * boost, 1 ), MathF.Min( lying.g * boost, 1 ), MathF.Min( lying.b * boost, 1 ) );
			inputs.LayerBy = LayerSource.Up;
			inputs.LayerSlope = new Vector3( material.Scalar( "Sharpness", 1 ), material.Scalar( "Bias", 0 ), 1 );
		}

		// Leaves coloured from their roots to their tips, with no picture: mostly their tips' colour.
		foreach ( var (roots, tips) in new[] { ("LeavesRoot", "LeavesTip"), ("Color - Roots", "Color - Tips"), ("Albedo - Roots", "Albedo - Tips") } )
		{
			if ( inputs.Color is not null || !material.Vectors.TryGetValue( roots, out var low ) || !material.Vectors.TryGetValue( tips, out var high ) ) continue;
			inputs.Tint = new Color( low.r + (high.r - low.r) * LeafTips, low.g + (high.g - low.g) * LeafTips, low.b + (high.b - low.b) * LeafTips );
		}
		if ( inputs.Color is null && inputs.Tint is null && material.Vectors.TryGetValue( "LeafColor", out var leaf ) ) inputs.Tint = leaf.WithAlpha( 1 );

		// Still water in a cave: one colour, smooth, its ripples a normal map drifting across it.
		if ( material.Textures.Count == 0 && material.Vectors.TryGetValue( "Color", out var pool ) && material.Scalars.ContainsKey( "Panning Speed" ) && material.Scalars.ContainsKey( "Wave Speed" ) )
		{
			inputs.Color = null;
			inputs.Tint = pool.WithAlpha( 1 );
			inputs.Smoothness = StillWater;
			inputs.Relief = Math.Clamp( material.Scalar( "Normal Intensity", 1 ), 0, 1 );
			foreach ( var (texture, sampler) in material.Samples )
			{
				if ( sampler != "SAMPLERTYPE_Normal" ) continue;
				inputs.Normal = texture;
				break;
			}
			float repeat = material.Scalar( "Tiling", 1 );
			inputs.Repeat = new Vector2( repeat, repeat );
			float drift = material.Scalar( "Panning Speed", 0 );
			inputs.Scroll = new Vector2( drift, drift );
		}

		// Ground of two layers: a second surface over the first where the mesh's vertices are painted for it, its
		// edge following a map of heights where the material uses one. Each layer has its own tint, its own
		// saturation and its own count of repeats.
		bool own = material.Textures.ContainsKey( "Diffuse Map L2" ) && !material.Inherited.Contains( "Diffuse Map L2" );
		bool byAlpha = material.Scalars.ContainsKey( "Vert Alpha Range" )
			|| (material.Switches.TryGetValue( "useVertexAlphaMask", out bool masked ) && masked && material.Switches.TryGetValue( "useLayerBlend", out bool blends ) && blends);
		if ( own && byAlpha )
		{
			inputs.Color2 = "Diffuse Map L2";
			if ( !material.Inherited.Contains( "Normal Map L2" ) ) inputs.Normal2 = "Normal Map L2";
			if ( !material.Inherited.Contains( "Roughness Map L2" ) ) inputs.Roughness2 = ("Roughness Map L2", 0);
			inputs.Tint2 = material.Vector( "Tint Color L2", Color.White );
			inputs.Saturation2 = material.Scalar( "Diffuse Map Saturation L2", 0 );
			inputs.Repeat2 = new Vector2( material.Scalar( "UV RepeatX L2", 1 ), material.Scalar( "UV RepeatY L2", 1 ) );
			if ( material.Switches.TryGetValue( "Use Blend Map", out bool mapped ) && mapped && !material.Inherited.Contains( "Blend Map" ) ) inputs.LayerMap = ("Blend Map", 0);
			inputs.LayerMapInverted = material.Switches.TryGetValue( "Blend Map Invert", out bool inverted ) && inverted;
			inputs.LayerBias = material.Scalar( "Vert Alpha Bias", 0 );
			inputs.LayerRange = material.Scalar( "Vert Alpha Range", 1 );
		}

		// A glow: a lamp's halo or a shaft of light, of one colour, as faint as its opacity, fading toward its
		// edges where it is set to.
		if ( material.Master == "Glow" && material.Vectors.ContainsKey( "Color" ) )
		{
			inputs.Tint = material.Vector( "Color", Color.White ).WithAlpha( 1 );
			inputs.Opacity = default;
			if ( material.Switches.TryGetValue( "Fresnel", out bool rimmed ) && rimmed ) inputs.Facing = MathF.Max( material.Scalar( "Exponent", 1 ), 0.01f );
		}

		// The surfaces of the later levels: two layers, each with its colour multiplied, the second where the
		// vertices' paint runs out, its edge as sharp as the blend's contrast; the vertices' colour shades both.
		if ( material.Textures.ContainsKey( "Color01" ) && material.Vectors.ContainsKey( "Color01_Multiply" ) )
		{
			inputs.Tint = material.Vector( "Color01_Multiply", Color.White );
			if ( material.Textures.ContainsKey( "Color02" ) )
			{
				inputs.Color2 = "Color02";
				if ( material.Textures.ContainsKey( "Normal02" ) ) inputs.Normal2 = "Normal02";
				if ( material.Textures.ContainsKey( "ORM02" ) ) inputs.Roughness2 = ("ORM02", 1);
				inputs.Tint2 = material.Vector( "Color02_Multiply", Color.White );
				inputs.Repeat2 = new Vector2( material.Scalar( "UV RepeatX L2", 1 ), material.Scalar( "UV RepeatY L2", 1 ) );
				inputs.LayerRange = 1 / (1 + 2 * MathF.Max( material.Scalar( "Blend_Contrast", 0 ), 0 ));
				inputs.LayerFlipped = true;
				inputs.LayerShaded = true;
			}
		}

		// Misty Bog's stone: a second surface, tinted, where a placed copy's vertices were painted free of red.
		if ( material.Textures.ContainsKey( "VC_R_Albedo" ) && material.Textures.ContainsKey( "Albedo" ) && (!material.Switches.TryGetValue( "VC_R", out bool mossy ) || mossy) )
		{
			inputs.Color2 = "VC_R_Albedo";
			if ( material.Textures.ContainsKey( "VC_R_Normal" ) ) inputs.Normal2 = "VC_R_Normal";
			inputs.Tint2 = material.Vector( "VC_R_AlbedoTint", Color.White ).WithAlpha( 1 );
			float repeat = material.Scalar( "Tiling_VC_R", 1 );
			inputs.Repeat2 = new Vector2( repeat, repeat );
			inputs.LayerRange = 1 / (1 + 2 * MathF.Max( material.Scalar( "MaskContrast", 0 ), 0 ));
			inputs.LayerBy = LayerSource.Red;
			inputs.LayerFlipped = true;
		}

		// Magic Crafters' rock: snow, tinted, lying across the world on what faces up.
		if ( material.Textures.ContainsKey( "Snow_Diffuse" ) && material.Scalars.ContainsKey( "Snow_AMount" ) && (!material.Switches.TryGetValue( "SnowBlend", out bool snowy ) || snowy) && material.Scalar( "Snow_AMount", 0 ) > 0 )
		{
			inputs.Color2 = "Snow_Diffuse";
			if ( material.Textures.ContainsKey( "SNOW_Normal" ) ) inputs.Normal2 = "SNOW_Normal";
			if ( material.Textures.ContainsKey( "Snow_RMSE" ) ) inputs.Roughness2 = ("Snow_RMSE", 0);
			inputs.Tint2 = material.Vector( "Snow_Color", Color.White ).WithAlpha( 1 );
			inputs.LayerBy = LayerSource.Up;
			inputs.LayerSlope = new Vector3( material.Scalar( "Snow_AMount", 1 ), material.Scalar( "Snow_Blend", 0 ), MathF.Max( material.Scalar( "Snow_Sharpness", 1 ), 0.01f ) );
			inputs.LayerWorldRepeat = MathF.Max( material.Scalar( "SNOW_U", 200 ), 1 );
		}

		// A surface of two whole materials, the second where a copy's vertices were painted free of red: each with its
		// own pictures, tint and count of repeats.
		if ( material.Textures.ContainsKey( "Albedo Map" ) && material.Textures.ContainsKey( "Albedo Map_2" ) && material.Scalars.ContainsKey( "UTilling_2" ) )
		{
			inputs.Tint = material.Vector( "Color Multiply", Color.White ).WithAlpha( 1 );
			inputs.Repeat = new Vector2( material.Scalar( "UTilling", 1 ), material.Scalar( "VTilling", 1 ) );
			inputs.Color2 = "Albedo Map_2";
			if ( material.Textures.ContainsKey( "Normal Map_2" ) ) inputs.Normal2 = "Normal Map_2";
			if ( material.Textures.ContainsKey( "Roughness Map_2" ) ) inputs.Roughness2 = ("Roughness Map_2", 0);
			inputs.Tint2 = material.Vector( "Color Multiply_2", Color.White ).WithAlpha( 1 );
			inputs.Repeat2 = new Vector2( material.Scalar( "UTilling_2", 1 ), material.Scalar( "VTilling_2", 1 ) );
			inputs.LayerBy = LayerSource.Red;
			inputs.LayerFlipped = true;
		}

		// A wall of pebbles with grass over what faces up.
		if ( material.Textures.ContainsKey( "Grass" ) && material.Vectors.ContainsKey( "GrassAlbedo" ) && material.Scalars.ContainsKey( "Grass" ) )
		{
			inputs.Color2 = "Grass";
			if ( material.Textures.ContainsKey( "GrassNrm" ) ) inputs.Normal2 = "GrassNrm";
			inputs.Tint2 = material.Vector( "GrassAlbedo", Color.White ).WithAlpha( 1 );
			inputs.LayerBy = LayerSource.Up;
			inputs.LayerSlope = new Vector3( 1, 0, MathF.Max( material.Scalar( "Grass", 1 ), 0.01f ) );
		}

		// Icy Flight's stone under snow, lying as Magic Crafters' does.
		if ( material.Textures.ContainsKey( "SnowMap" ) && material.Scalar( "Snow_AMount", 0 ) > 0 )
		{
			inputs.Color2 = "SnowMap";
			if ( material.Textures.ContainsKey( "SnowNormalmap" ) ) inputs.Normal2 = "SnowNormalmap";
			if ( material.Textures.ContainsKey( "Snow_RMSE" ) ) inputs.Roughness2 = ("Snow_RMSE", 0);
			inputs.LayerBy = LayerSource.Up;
			inputs.LayerSlope = new Vector3( material.Scalar( "Snow_AMount", 1 ), material.Scalar( "Snow_Blend", 0 ), MathF.Max( material.Scalar( "Snow_Sharpness", 1 ), 0.01f ) );
		}

		// Plants and stone whose colour changes from place to place: between two colours, as a picture laid over the
		// world says, where the material turns that on.
		if ( material.Textures.ContainsKey( "Worldspace Colors" ) && material.Switches.TryGetValue( "Worldspace Diffuse", out bool patched ) && patched
			&& material.Vectors.TryGetValue( "WorldSpace Color01", out var dim ) && material.Vectors.TryGetValue( "WorldSpace Color02", out var bright ) )
		{
			inputs.Vary = ("Worldspace Colors", 0);
			inputs.VaryLow = dim;
			inputs.VaryHigh = bright;
			inputs.VaryLength = WorldPatch / MathF.Max( material.Scalar( "Worldspace UV", 1 ), 0.001f );
		}

		// Ground's pictures repeat as it is set to, and are as saturated as it is set to.
		if ( material.Scalars.ContainsKey( "UV RepeatX" ) && material.Scalars.ContainsKey( "Diffuse Map Saturation" ) )
		{
			inputs.Repeat = new Vector2( material.Scalar( "UV RepeatX", 1 ), material.Scalar( "UV RepeatY", 1 ) );
			inputs.Saturation = material.Scalar( "Diffuse Map Saturation", 0 );
		}

		// A field of lava: a picture of grey cloud, drifting, its dark the lava's own colour and its light the colour
		// of where it is hottest, giving off its own light.
		if ( material.Vectors.TryGetValue( "LavaColor", out var lava ) && material.Vectors.TryGetValue( "LavaFlowColor", out var flowing ) )
		{
			string cloud = null;
			foreach ( var (texture, sampler) in material.Samples )
				if ( sampler == "SAMPLERTYPE_Color" && (cloud is null || texture.Contains( "Lava_C", StringComparison.OrdinalIgnoreCase )) ) cloud = texture;
			inputs.Color = null;
			inputs.Tint = lava;
			if ( cloud is not null )
			{
				inputs.Blend = (cloud, 0);
				inputs.BlendTint = material.Vector( "ContactColor", flowing );
				float tiles = MathF.Max( material.Scalar( "None", 1 ), 1 );
				inputs.BlendRepeat = new Vector2( tiles, tiles );
			}
			inputs.Unlit = true;
			inputs.Scroll = new Vector2( 0, LavaDrift );
		}

		// Lava that flows: its two colours between them, moving as it is set to, giving off its own light.
		else if ( material.Vectors.TryGetValue( "LavaColor", out var molten ) && material.Vectors.TryGetValue( "LavaColor2", out var cooler ) )
		{
			inputs.Color = null;
			inputs.Tint = new Color( (molten.r + cooler.r) * 0.5f, (molten.g + cooler.g) * 0.5f, (molten.b + cooler.b) * 0.5f );
			inputs.Unlit = true;
			inputs.Scroll = new Vector2( material.Scalar( "Lava_Speed_X", 0 ), material.Scalar( "Lava_Speed_Y", 0 ) );
		}

		// A surface given two colours and no picture of its own is the first of them: what its master samples
		// besides is the shape it is cut to.
		else if ( material.Textures.Count == 0 && inputs.Tint is null && material.Vectors.TryGetValue( "Color01", out var first ) && material.Vectors.ContainsKey( "Color02" ) )
		{
			inputs.Color = null;
			inputs.Tint = first.WithAlpha( 1 );
		}

		return inputs;
	}

	// How fast a field of lava's cloud drifts, in lengths of its texture a second.
	const float LavaDrift = 0.01f;

	/// <summary>
	/// The colour of a level's grassy ground, as a material that lies on it or grows from it is given it: its
	/// colour, with the colours of the patterns spread over it.
	/// </summary>
	static Color Ground( UnrealMaterial material )
	{
		var grass = material.Vector( "Albedo", new Color( 1, 1, 1 ) );
		foreach ( string pattern in new[] { "Pattern 1", "Pattern 2" } )
		{
			if ( !material.Vectors.TryGetValue( $"{pattern} - Albedo", out var patch ) ) continue;

			// A pattern covers about half the ground it is spread over, at the strength it is given.
			float share = material.Scalar( $"{pattern} - Str", 0 ) * 0.5f;
			grass = new Color( grass.r + (patch.r - grass.r) * share, grass.g + (patch.g - grass.g) * share, grass.b + (patch.b - grass.b) * share );
		}
		return grass;
	}

	// How fast falling water's streaks run down it, in lengths of its texture a second.
	const float WaterFall = 0.6f;

	// A fountain's water where its material names no colour, how much of what is behind it shows through, and how
	// fast its ripples run for each unit of the speed it is given.
	static readonly Color FountainWater = new( 0, 0.05f, 0.3f );
	const float FountainCover = 0.6f;
	const float FountainPace = 0.25f;

	// How far across the world a picture of colours runs before repeating, for each unit of the scale it is given.
	const float WorldPatch = 100;

	// How much glittering snow's grey is brightened where its material leaves that to its master.
	const float SnowBoost = 3;

	// How far from its roots' colour to its tips' a leaf with no picture is drawn.
	const float LeafTips = 0.7f;

	// How rough still water is: near a mirror.
	const float StillWater = 0.08f;
}
