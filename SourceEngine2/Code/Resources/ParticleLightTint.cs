using Sandbox;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace SourceEngine2;

[Hide]
public sealed class ParticleLightTint : Component
{
	[RequireComponent] public ParticleEffect Effect { get; set; }
	[Property] public float Amount { get; set; }

	public enum BlendMode { Replace, Overlay, Darken, Lighten, Multiply }
	[Property] public BlendMode Mode { get; set; }

	internal static bool TryReadMode( object value, out BlendMode mode )
	{
		mode = value?.ToString() switch
		{
			null or "0" or "PARTICLEBLEND_DEFAULT" => BlendMode.Replace,
			"1" or "PARTICLEBLEND_OVERLAY" => BlendMode.Overlay,
			"2" or "PARTICLEBLEND_DARKEN" => BlendMode.Darken,
			"3" or "PARTICLEBLEND_LIGHTEN" => BlendMode.Lighten,
			"4" or "PARTICLEBLEND_MULTIPLY" => BlendMode.Multiply,
			_ => (BlendMode)(-1)
		};
		return (int)mode >= 0;
	}

	Vector3? sampledPosition;
	Task<Color> sample;
	readonly Dictionary<Particle, Task<Color>> pending = new();
	readonly List<Particle> resolved = new();

	protected override void OnEnabled()
	{
		Effect.OnParticleCreated += Initialize;
		Effect.OnParticleDestroyed += Forget;
		Effect.OnPreStep += Resolve;
	}

	protected override void OnDisabled()
	{
		Effect.OnParticleCreated -= Initialize;
		Effect.OnParticleDestroyed -= Forget;
		Effect.OnPreStep -= Resolve;
		pending.Clear();
		sampledPosition = null;
		sample = null;
	}

	void Initialize( Particle particle )
	{
		var position = WorldPosition;
		if ( sampledPosition is not { } previous || (position - previous).LengthSquared >= 32 * 32 )
		{
			sample = SampleAmbient( position );
			sampledPosition = position;
		}

		particle.Color = Effect.Gradient.Evaluate( particle, 8752, 0 );
		if ( sample.IsCompletedSuccessfully )
			Apply( particle, sample.Result );
		else
			pending.Add( particle, sample );
	}

	void Apply( Particle particle, Color light )
	{
		var brightness = Effect.Brightness.Evaluate( particle, 4626 );
		var color = particle.Color;
		float Channel( float baseValue, float tint )
		{
			float blended = Mode switch
			{
				BlendMode.Overlay => tint < 0.5f ? 2 * baseValue * tint : 1 - 2 * (1 - baseValue) * (1 - tint),
				BlendMode.Darken => MathF.Min( baseValue, tint ),
				BlendMode.Lighten => MathF.Max( baseValue, tint ),
				BlendMode.Multiply => baseValue * tint,
				_ => tint
			};
			return MathF.Min( 1, float.Lerp( baseValue, blended, Amount ) );
		}
		particle.Color = new Color( Channel( color.r, light.r ), Channel( color.g, light.g ), Channel( color.b, light.b ), color.a )
			* Effect.Tint * new Color( brightness, 1 );
	}

	void Forget( Particle particle ) => pending.Remove( particle );

	void Resolve( float dt )
	{
		foreach ( var (particle, light) in pending )
		{
			if ( !light.IsCompletedSuccessfully ) continue;
			Apply( particle, light.Result );
			resolved.Add( particle );
		}
		foreach ( var particle in resolved ) pending.Remove( particle );
		resolved.Clear();
	}

	async Task<Color> SampleAmbient( Vector3 position )
	{
		LightProbeVolume best = null;
		foreach ( var probe in Scene.GetAll<LightProbeVolume>() )
		{
			if ( !probe.Active || probe.Texture is null || probe.Texture.IsError || best is not null && best.Priority >= probe.Priority ) continue;
			if ( probe.Bounds.Contains( probe.WorldTransform.WithScale( 1 ).PointToLocal( position ) ) ) best = probe;
		}
		if ( best is null ) return Color.White;

		var atlas = best.Texture;
		var dimensions = new Vector3( atlas.Width, atlas.Height, atlas.Depth );
		var region = best.AtlasRegion;
		float stride = 1f / 6;
		if ( region.Size.x <= 0 || region.Size.y <= 0 || region.Size.z <= 0 )
		{
			stride *= best.AtlasZScale;
			var mins = new Vector3( 0, 0, best.AtlasZOffset * atlas.Depth );
			region = new BBox( mins, mins + dimensions.WithZ( stride * atlas.Depth ) );
		}
		var local = best.WorldTransform.WithScale( 1 ).PointToLocal( position );
		var fraction = (local - best.Bounds.Mins) / best.Bounds.Size;
		var cells = region.Mins + fraction * region.Size;
		var uv = cells.Clamp( region.Mins + 0.5f, region.Maxs - 0.5f ) / dimensions;

		using var output = new GpuBuffer<Vector4>( 1 );
		var shader = new ComputeShader( "shaders/source2/particle_ambient.shader" );
		shader.Attributes.Set( "Atlas", atlas );
		shader.Attributes.Set( "ProbePosition", new Vector4( uv, stride ) );
		shader.Attributes.Set( "Ambient", output );
		shader.Dispatch( 1, 1, 1 );
		var result = new TaskCompletionSource<Color>( TaskCreationOptions.RunContinuationsAsynchronously );
		output.GetDataAsync( values =>
		{
			var v = values[0];
			result.SetResult( new Color( v.x, v.y, v.z ) );
		} );
		return await result.Task;
	}
}
