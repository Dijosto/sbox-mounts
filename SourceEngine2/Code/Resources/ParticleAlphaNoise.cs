using Sandbox;
using System;
using System.Collections.Generic;

namespace SourceEngine2;

[Hide]
public sealed class ParticleAlphaNoise : ParticleSimpleFade
{
	[Property] public float Scale { get; set; }
	[Property] public float Offset { get; set; }
	[Property] public Vector3 OffsetRate { get; set; }
	[Property] public int Octaves { get; set; }
	[Property] public Vector2 Range { get; set; }

	float age;

	internal static Func<GameObject, ParticleSimpleFade> Read( Dictionary<string, object> input )
	{
		Vector3 rate = default;
		if ( input.GetValueOrDefault( "m_nType" ) is not "PF_TYPE_PARTICLE_NOISE"
			|| input.GetValueOrDefault( "m_nMapType" ) is not (null or "PF_MAP_TYPE_DIRECT")
			|| input.GetValueOrDefault( "m_nNoiseType" ) is not (null or "PF_NOISE_TYPE_PERLIN")
			|| input.GetValueOrDefault( "m_nNoiseModifier" ) is not (null or "PF_NOISE_MODIFIER_NONE")
			|| input.GetValueOrDefault( "m_nNoiseTurbulence" ) is not (null or "PF_NOISE_TURB_NONE")
			|| Convert.ToInt32( input.GetValueOrDefault( "m_nNoiseInputVectorAttribute" ) ) != 0
			|| input.TryGetValue( "m_vecNoiseOffsetRate", out var vector ) && !ParticleLiteral.Vector( vector, out rate ) ) return null;

		return go =>
		{
			var noise = go.AddComponent<ParticleAlphaNoise>();
			noise.Scale = Convert.ToSingle( input.GetValueOrDefault( "m_flNoiseScale" ) ?? 0.1f );
			noise.Offset = Convert.ToSingle( input.GetValueOrDefault( "m_flNoiseOffset" ) );
			noise.OffsetRate = rate;
			noise.Octaves = Math.Clamp( Convert.ToInt32( input.GetValueOrDefault( "m_nNoiseOctaves" ) ?? 1 ), 1, 4 );
			noise.Range = new( Convert.ToSingle( input.GetValueOrDefault( "m_flNoiseOutputMin" ) ),
				Convert.ToSingle( input.GetValueOrDefault( "m_flNoiseOutputMax" ) ?? 1 ) );
			return noise;
		};
	}

	protected override void OnEnabled()
	{
		age = 0;
		Effect.OnPreStep += Advance;
		base.OnEnabled();
	}

	protected override void OnDisabled()
	{
		Effect.OnPreStep -= Advance;
		base.OnDisabled();
	}

	void Advance( float delta ) => age += delta;

	protected override void Fade( Particle particle, float life )
	{
		var coord = (particle.Position + Vector3.One) * (Scale * 0.1f) + OffsetRate * (age * 0.1f) + Vector3.One * Offset;
		float sum = 0;
		for ( int i = 0; i < Octaves; i++ )
		{
			sum += ParticleValueNoise.Sample( coord ) * 2 - 1;
			coord *= 2;
		}

		float divisor = Octaves switch { 2 => 1.5f, 3 => 1.75f, 4 => 1.875f, _ => 1 };
		float fraction = Math.Clamp( 0.5f + 0.5f * sum / divisor, 0, 1 );
		particle.Alpha = InitialAlpha( particle ) * float.Lerp( Range.x, Range.y, fraction );
		base.Fade( particle, life );
	}
}
