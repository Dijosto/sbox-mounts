using Sandbox;
using System;
using System.Collections.Generic;
using UnrealEngine4.Formats;

namespace UnrealEngine4.Base;

public abstract partial class UnrealGameMount
{
	/// <summary>
	/// The master of the Ultra Dynamic Sky, a sky dome many Unreal games are built with: a sphere far
	/// wider than a level, coloured from the zenith down to the horizon.
	/// </summary>

	const int SkySize = 64;

	/// <summary>
	/// Makes the engine's own sky from a sky dome's material, in place of the dome: nothing so far off is drawn.
	/// </summary>
	/// <summary>
	/// The material that may be a sky's: the one a placed mesh is given in place of its own first, or, for a mesh
	/// named as a sky is, its own first.
	/// </summary>
	string SkyMaterial( string mesh, object[] overrides )
	{
		if ( overrides.Length > 0 && overrides[0] is UnrealObject { IsNull: false } first ) return first.Path;
		if ( !mesh.Contains( "sky", StringComparison.OrdinalIgnoreCase ) || Content.Find( mesh ) is not { } export ) return null;
		foreach ( var slot in export.Properties().Array( "StaticMaterials" ) )
			if ( slot is UnrealProperties own ) return own.Object( "MaterialInterface" ).Path;
		return null;
	}

	/// <summary>
	/// Whether a material is a sky's: one lit by nothing, of the sky master or with a colour for the zenith and
	/// one for the horizon.
	/// </summary>
	static bool IsSkyDome( UnrealMaterial material )
	{
		if ( material.Master is not null && material.Master.StartsWith( "Ultra_Dynamic_Sky", StringComparison.OrdinalIgnoreCase ) ) return true;
		return material.IsUnlit && !material.IsTranslucent && SkyColor( material, "zenith color", false ) is not null && SkyColor( material, "horizon color", false ) is not null;
	}

	/// <summary>
	/// A sky's colour of some kind, by what its name holds: the sky's own before its clouds', the upper half's
	/// unless the lower is asked for, and never one that only brightens a band.
	/// </summary>
	static Color? SkyColor( UnrealMaterial material, string kind, bool below )
	{
		Color? found = null;
		int best = -1;
		foreach ( var (name, color) in material.Vectors )
		{
			if ( !name.Contains( kind, StringComparison.OrdinalIgnoreCase ) ) continue;
			if ( name.Contains( "boost", StringComparison.OrdinalIgnoreCase ) || name.Contains( "contact", StringComparison.OrdinalIgnoreCase ) ) continue;
			if ( name.Contains( "southern", StringComparison.OrdinalIgnoreCase ) != below ) continue;
			int rank = name.Contains( "cloud", StringComparison.OrdinalIgnoreCase ) ? 0 : 1;
			if ( rank <= best ) continue;
			best = rank;
			found = color;
		}
		return found;
	}

	void PlaceSky( GameObject parent, UnrealLevel.Placed placed, UnrealMaterial dome, string name )
	{
		var zenith = SkyColor( dome, "zenith color", false ) ?? new Color( 0.03f, 0.1f, 0.3f );
		var horizon = SkyColor( dome, "horizon color", false ) ?? new Color( 0.5f, 0.6f, 0.8f );
		var overall = Vector( dome, "Overall color", "Overall Color" ) ?? Color.White;
		float falloff = 3;
		foreach ( var (scalar, value) in dome.Scalars )
		{
			if ( !scalar.Contains( "horizon falloff", StringComparison.OrdinalIgnoreCase ) ) continue;
			if ( scalar.Contains( "cloud", StringComparison.OrdinalIgnoreCase ) || scalar.Contains( "boost", StringComparison.OrdinalIgnoreCase ) || scalar.Contains( "sharp", StringComparison.OrdinalIgnoreCase ) ) continue;
			falloff = value;
			break;
		}
		falloff = MathF.Max( falloff, 0.01f );

		// A sky with colours for what lies under the horizon too is those there; any other is its horizon's all the way down.
		var deep = SkyColor( dome, "zenith color", true ) ?? horizon;
		var under = SkyColor( dome, "horizon color", true ) ?? horizon;

		var sky = new GameObject( true, placed.Name ) { Parent = parent, IsStatic = true }.AddComponent<SkyBox2D>();
		sky.SkyIndirectLighting = false;

		// It is painted once the whole level stands: the level's fog lies over it, thinner the higher one looks.
		lock ( skies ) skies.Add( new PendingSky( sky, name, zenith, horizon, deep, under, overall, falloff ) );
	}

	sealed record PendingSky( SkyBox2D Sky, string Name, Color Zenith, Color Horizon, Color Deep, Color Under, Color Overall, float Falloff );

	readonly List<PendingSky> skies = [];

	/// <summary>
	/// Paints the skies of a level that has been built: each its colours from the zenith to the horizon, under as
	/// much of the level's fog as lies along each line of sight from where the level is entered. Unreal's fog halves
	/// with height, so a look upward soon leaves it; the engine's own would lie as thick over the zenith as the horizon.
	/// </summary>
	internal void FinishSkies( GameObject root )
	{
		var haze = root.GetComponentInChildren<HeightFog>( true );
		var fog = haze?.Fog;
		float eye = root.GetComponentInChildren<SpawnPoint>( true ) is { } start ? start.WorldPosition.z : 0;
		lock ( skies )
		{
			for ( int i = skies.Count - 1; i >= 0; i-- )
			{
				var pending = skies[i];
				if ( !pending.Sky.IsValid() || !root.IsDescendant( pending.Sky.GameObject ) ) continue;
				skies.RemoveAt( i );
				PaintSky( pending, fog.IsValid() && fog.SkyAffect > 0 ? haze : null, eye );
			}
		}

		// The fog is in the sky's own picture now.
		if ( fog.IsValid() && root.GetComponentInChildren<SkyBox2D>( true ) is not null ) fog.SkyAffect = 0;
	}

	void PaintSky( PendingSky pending, HeightFog haze, float eye )
	{
		var (zenith, horizon, deep, under, overall, falloff) = (pending.Zenith, pending.Horizon, pending.Deep, pending.Under, pending.Overall, pending.Falloff);
		var mist = haze is null ? default : haze.Fog.Color;
		float most = haze is null ? 0 : haze.Fog.MaximumOpacity;

		// How thick the fog is where the level is entered, in halvings of light to the unit.
		float thick = haze is null ? 0 : haze.Density * MathF.Pow( 2, -Math.Clamp( (eye - haze.WorldPosition.z) * haze.Falloff, -4, 40 ) );

		// Six faces, +X, -X, +Y, -Y, +Z, -Z, each coloured by how high its texels look.
		var data = new byte[SkySize * SkySize * 4 * 6];
		for ( int face = 0; face < 6; face++ )
		{
			for ( int y = 0; y < SkySize; y++ )
			{
				for ( int x = 0; x < SkySize; x++ )
				{
					float u = (x + 0.5f) / SkySize * 2 - 1, v = (y + 0.5f) / SkySize * 2 - 1;
					// Which way is up differs from face to face: the cube is laid out for a world whose up is Y.
					float up = face switch { 0 => -u, 1 => u, 2 => v, 3 => -v, 4 => 1, _ => -1 };
					float height = up / MathF.Sqrt( 1 + u * u + v * v );

					// The horizon's colour holds near the horizon and gives way to the zenith's above it.
					float low = MathF.Pow( 1 - Math.Clamp( MathF.Abs( height ), 0, 1 ), falloff );
					var far = height >= 0 ? zenith : deep;
					var near = height >= 0 ? horizon : under;
					var color = new Vector3( (far.r + (near.r - far.r) * low) * overall.r, (far.g + (near.g - far.g) * low) * overall.g, (far.b + (near.b - far.b) * low) * overall.b );

					// Fog along a line of sight that climbs: all there is of it above the eye, less the steeper it climbs.
					if ( thick > 0 )
					{
						float halvings = height > 0.001f ? thick / (haze.Falloff * height * MathF.Log( 2 )) : float.MaxValue;
						float hidden = MathF.Min( 1 - MathF.Pow( 2, -MathF.Min( halvings, 60 ) ), most );
						color += (new Vector3( mist.r, mist.g, mist.b ) - color) * hidden;
					}

					int at = ((face * SkySize + y) * SkySize + x) * 4;
					data[at] = Encode( color.x );
					data[at + 1] = Encode( color.y );
					data[at + 2] = Encode( color.z );
					data[at + 3] = 255;
				}
			}
		}

		var texture = Texture.CreateCube( SkySize, SkySize, ImageFormat.RGBA8888 ).WithName( pending.Name ).WithData( data ).Finish();

		// Named as a material: the scene finds it again by its name.
		var material = Material.Create( $"{pending.Name}.vmat", "shaders/sky.shader", false );
		if ( material is null ) return;
		material.Set( "g_tSkyTexture", texture );
		material.Set( "SkyTexture", texture );
		pending.Sky.SkyMaterial = material;
	}

	static float Channel( ReadOnlySpan<byte> texels, int at ) => UnrealStaticMesh.Half( (ushort)(texels[at] | texels[at + 1] << 8) );

	/// <summary>
	/// A linear value as a byte of sRGB.
	/// </summary>
	static byte Encode( float linear )
	{
		linear = Math.Clamp( linear, 0, 1 );
		float encoded = linear <= 0.0031308f ? linear * 12.92f : 1.055f * MathF.Pow( linear, 1 / 2.4f ) - 0.055f;
		return (byte)MathF.Round( encoded * 255 );
	}

	/// <summary>
	/// The light a sky light spreads over everything: its colour and brightness times what its cubemap
	/// holds on the whole, which the smallest mip of each face says.
	/// </summary>
	void PlaceSkyLight( GameObject parent, UnrealLevel.Placed placed )
	{
		if ( Content.Resolve( placed.Properties.Object( "Cubemap" ) ) is not { } export ) return;
		var cube = new UnrealTexture( export );
		if ( cube.Format != "PF_FloatRGBA" || cube.Mips.Length == 0 ) return;
		var mip = cube.Mips[^1];
		var texels = cube.Read( mip );
		int count = texels.Length / 8;
		if ( count == 0 ) return;
		var sum = new Vector3();
		for ( int i = 0; i < count; i++ )
		{
			int at = i * 8;
			sum += new Vector3( Channel( texels, at ), Channel( texels, at + 2 ), Channel( texels, at + 4 ) );
		}
		sum /= count;

		var tint = LightColor( placed.Properties ) * placed.Properties.Float( "Intensity", 1 );
		var ambient = new GameObject( true, placed.Name ) { Parent = parent, IsStatic = true }.AddComponent<AmbientLight>();
		ambient.Color = new Color( tint.r * sum.x, tint.g * sum.y, tint.b * sum.z );
	}

	/// <summary>
	/// What a sky light gives shiny surfaces to reflect wherever no capture reaches: the level as it looks from
	/// where it is entered, over the whole of it, under every capture the level has of its own.
	/// </summary>
	internal void PlaceSkyReflection( GameObject root )
	{
		if ( root.GetComponentInChildren<AmbientLight>() is null ) return;
		if ( root.GetComponentInChildren<SpawnPoint>() is not { } start ) return;
		var go = new GameObject( true, "Sky Reflection" ) { Parent = root, IsStatic = true };
		go.WorldPosition = start.WorldPosition + Vector3.Up * 150 * Scale;
		var probe = go.AddComponent<EnvmapProbe>();
		probe.Mode = EnvmapProbe.EnvmapProbeMode.Realtime;
		probe.UpdateStrategy = EnvmapProbe.CubemapDynamicUpdate.OnEnabled;
		probe.Bounds = new BBox( new Vector3( -SkyReach ), new Vector3( SkyReach ) );
		probe.ZFar = SkyReach;
		probe.Priority = 0;
	}

	// How far a sky light's reflection reaches: past the ends of any level.
	const float SkyReach = 200000;

	// Unreal's captures see this far when none is set for them, and reach this far.
	const float ReflectionReach = 3000;

	/// <summary>
	/// A reflection capture: what shiny surfaces within its reach reflect. Unreal's own are saved with a level's
	/// built lighting; here each is taken of the level as it stands, once, when the level starts.
	/// </summary>
	void PlaceReflection( GameObject parent, UnrealLevel.Placed placed )
	{
		var go = Stand( parent, placed );
		var scale = go.WorldScale;
		go.WorldScale = 1;
		go.WorldRotation = Rotation.Identity;
		var probe = go.AddComponent<EnvmapProbe>();
		probe.Mode = EnvmapProbe.EnvmapProbeMode.Realtime;
		probe.UpdateStrategy = EnvmapProbe.CubemapDynamicUpdate.OnEnabled;

		// A sphere's reach is its radius; a box's is the box it is scaled to.
		var reach = placed.Class.StartsWith( "Box" )
			? new Vector3( MathF.Abs( scale.x ), MathF.Abs( scale.y ), MathF.Abs( scale.z ) ) * Scale
			: new Vector3( placed.Properties.Float( "InfluenceRadius", ReflectionReach ) * Scale * MathF.Abs( scale.z ) );
		probe.Bounds = new BBox( -reach, reach );
		probe.ZFar = MathF.Max( reach.Length * 4, 4096 );
		probe.Priority = 1;
		float bright = placed.Properties.Float( "Brightness", 1 );
		probe.TintColor = new Color( bright, bright, bright );
	}

	/// <summary>
	/// A level's fog: the haze that takes what is far off toward its colour. Unreal's is thickest at the height
	/// it is set at and thins upward, so it is kept as thick as it is at the height it is seen from.
	/// </summary>
	void PlaceFog( GameObject parent, UnrealLevel.Placed placed )
	{
		if ( !placed.Properties.Bool( "bVisible", true ) ) return;
		float density = placed.Properties.Float( "FogDensity", 0.02f );
		if ( density <= 0 ) return;
		var go = Stand( parent, placed );
		var everywhere = go.AddComponent<PostProcessVolume>();
		everywhere.SceneVolume = new Sandbox.Volumes.SceneVolume { Type = Sandbox.Volumes.SceneVolume.VolumeTypes.Infinite };

		var fog = go.AddComponent<Fog>();
		fog.Mode = Sandbox.Rendering.FogMode.Exponential;
		fog.StartDistance = placed.Properties.Float( "StartDistance" ) * Scale;

		// Unreal counts both its density and its falloff by the thousand units; the fog is set each frame for
		// the height it is seen from.
		var height = go.AddComponent<HeightFog>();
		height.Fog = fog;
		height.Density = density / 1000 / Scale;
		height.Falloff = placed.Properties.Float( "FogHeightFalloff", 0.2f ) / 1000 / Scale;
		fog.AttenuationDistance = 1 / (height.Density * MathF.Log( 2 ));
		fog.MaximumOpacity = placed.Properties.Float( "FogMaxOpacity", 1 );
		fog.ColorSource = FogColorSource.Constant;
		fog.Color = placed.Properties.Get( "FogInscatteringColor" ) is Color tint ? tint.WithAlpha( 1 ) : new Color( 0.447f, 0.638f, 1 );
		fog.SunLightingEnabled = false;

		// Past its cutoff nothing is fogged, and the sky is past it.
		if ( placed.Properties.Float( "FogCutoffDistance" ) is > 0 and var cutoff )
		{
			fog.MaxDistance = cutoff * Scale;
			fog.SkyAffect = 0;
		}
	}
}
