using Sandbox;
using SourceEngine2;
using System;
using System.Collections.Generic;
using System.Linq;

namespace CounterStrike2;

[Hide]
public sealed class ProjectedParticle : Component
{
	[RequireComponent] public ParticleEffect Effect { get; set; }
	[Property] public string MaterialPath { get; set; }
	[Property] public Vector2 DepthRange { get; set; }

	readonly List<Decal> decals = [];
	DecalDefinition definition;
	float attenuation;

	internal static Action<GameObject> Read( Dictionary<string, object> renderer )
	{
		if ( renderer.GetValueOrDefault( "m_hProjectedMaterial" ) is not string path
			|| renderer.GetValueOrDefault( "m_bEnableProjectedDepthControls" ) is not true
			|| renderer.GetValueOrDefault( "m_bProjectWater" ) is not false
			|| renderer.Keys.Any( key => key is not ("_class" or "m_hProjectedMaterial" or "m_bEnableProjectedDepthControls"
				or "m_bProjectWater" or "m_flMinProjectionDepth" or "m_flMaxProjectionDepth") )
			|| !ParticleLiteral.Scalar( renderer.GetValueOrDefault( "m_flMinProjectionDepth" ) ?? -128, out var min )
			|| !ParticleLiteral.Scalar( renderer.GetValueOrDefault( "m_flMaxProjectionDepth" ) ?? 128, out var max )
			|| !float.IsFinite( min ) || !float.IsFinite( max ) || max <= min ) return null;

		path = $"mount://cs2/{path}";
		var material = Material.Load( path );
		if ( material is null || material.IsError || material.GetFeature( "F_BLEND_MODE" ) != 0
			|| material.GetFeature( "F_TRIPLANAR_MAPPING" ) != 0 || material.GetFeature( "F_NORMAL_MAP" ) != 0
			|| material.GetTexture( "Color" ) is not { IsError: false } ) return null;

		return go =>
		{
			var draw = go.AddComponent<ProjectedParticle>();
			draw.MaterialPath = path;
			draw.DepthRange = new( min, max );
		};
	}

	protected override void OnPreRender()
	{
		var particles = Effect.Particles;
		while ( decals.Count > particles.Count )
		{
			decals[^1].GameObject.Destroy();
			decals.RemoveAt( decals.Count - 1 );
		}
		if ( particles.Count == 0 ) return;
		if ( definition is null )
		{
			var material = Material.Load( MaterialPath );
			if ( material?.GetTexture( "Color" ) is not { IsError: false } color ) return;
			definition = new DecalDefinition { ColorTexture = color, Width = 1, Height = 1 };
			attenuation = material.GetFeature( "F_CUTOFF_ANGLE" ) == 0 ? 0 : 1;
		}

		for ( int i = 0; i < particles.Count; i++ )
		{
			var particle = particles[i];
			if ( i == decals.Count )
			{
				var go = new GameObject( GameObject, false, "Projected particle" );
				var decal = go.AddComponent<Decal>();
				decal.Decals = [definition];
				decal.Rotation = 0;
				decal.Depth = DepthRange.y - DepthRange.x;
				decal.AttenuationAngle = attenuation;
				decals.Add( decal );
			}
			var draw = decals[i];
			var position = particle.Position + Vector3.Up * ((DepthRange.x + DepthRange.y) * 0.5f);
			var rotation = Rotation.LookAt( Vector3.Down, Vector3.Forward ) * Rotation.FromRoll( particle.Angles.roll );
			var transform = new Transform( position, rotation, 1 );
			var size = new Vector2( particle.Size.x, particle.Size.y );
			var tint = particle.Color.WithAlpha( particle.Color.a * particle.Alpha * ParticleSpeedField.Alpha2( particle ) );
			if ( draw.WorldTransform != transform ) draw.WorldTransform = transform;
			if ( draw.Size != size ) draw.Size = size;
			if ( draw.ColorTint.ConstantA != tint ) draw.ColorTint = tint;
			draw.GameObject.Enabled = true;
		}
	}

	protected override void OnDisabled()
	{
		foreach ( var decal in decals )
			if ( decal.IsValid() ) decal.GameObject.Destroy();
		decals.Clear();
		definition = null;
	}
}
