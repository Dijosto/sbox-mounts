using Sandbox;
using System;
using UnrealEngine4.Formats;

namespace UnrealEngine4.Base;

public abstract partial class UnrealGameMount
{
	/// <summary>
	/// The master of the Ultra Dynamic Sky, a sky dome many Unreal games are built with: a sphere far
	/// wider than a level, coloured from the zenith down to the horizon.
	/// </summary>
	const string SkyDomeMaster = "Ultra_Dynamic_Sky_Mat";

	const int SkySize = 64;

	/// <summary>
	/// Makes the engine's own sky from a sky dome's material, in place of the dome: nothing so far off is drawn.
	/// </summary>
	void PlaceSky( GameObject parent, UnrealLevel.Placed placed, UnrealMaterial dome, string name )
	{
		var zenith = Vector( dome, "Zenith color", "Zenith Color" ) ?? new Color( 0.03f, 0.1f, 0.3f );
		var horizon = Vector( dome, "Horizon color", "Horizon Color" ) ?? new Color( 0.5f, 0.6f, 0.8f );
		var overall = Vector( dome, "Overall color", "Overall Color" ) ?? Color.White;
		float falloff = MathF.Max( Scalar( dome, "Horizon falloff", "Horizon Falloff" ) ?? 3, 0.01f );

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
					float low = MathF.Pow( 1 - Math.Clamp( height, 0, 1 ), falloff );
					int at = ((face * SkySize + y) * SkySize + x) * 4;
					data[at] = Encode( (zenith.r + (horizon.r - zenith.r) * low) * overall.r );
					data[at + 1] = Encode( (zenith.g + (horizon.g - zenith.g) * low) * overall.g );
					data[at + 2] = Encode( (zenith.b + (horizon.b - zenith.b) * low) * overall.b );
					data[at + 3] = 255;
				}
			}
		}

		var texture = Texture.CreateCube( SkySize, SkySize, ImageFormat.RGBA8888 ).WithName( name ).WithData( data ).Finish();

		// Named as a material: the scene finds it again by its name.
		var material = Material.Create( $"{name}.vmat", "shaders/sky.shader", false );
		if ( material is null ) return;
		material.Set( "g_tSkyTexture", texture );
		material.Set( "SkyTexture", texture );

		var sky = new GameObject( true, placed.Name ) { Parent = parent, IsStatic = true }.AddComponent<SkyBox2D>();
		sky.SkyMaterial = material;
		sky.SkyIndirectLighting = false;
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
