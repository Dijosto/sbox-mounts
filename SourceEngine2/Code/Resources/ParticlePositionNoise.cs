using Sandbox;
using System;
using System.Collections.Generic;
using System.Linq;

namespace SourceEngine2;

[Hide]
public sealed class ParticlePositionNoise : Component
{
	[RequireComponent] public ParticleEffect Effect { get; set; }
	[Property] public Vector3 Minimum { get; set; }
	[Property] public Vector3 Maximum { get; set; }
	[Property] public float Scale { get; set; }
	[Property] public float AnimationSpeed { get; set; }
	[Property] public bool Additive { get; set; }

	float age, step;

	internal static Action<GameObject> Read( Dictionary<string, object> entry )
	{
		var min = Vector3.Zero;
		var max = Vector3.One;
		if ( entry.Keys.Any( k => k is not ("_class" or "m_nFieldOutput" or "m_bAdditive" or "m_vecOutputMin"
			or "m_vecOutputMax" or "m_fl4NoiseScale" or "m_flNoiseAnimationTimeScale") )
			|| Convert.ToInt32( entry.GetValueOrDefault( "m_nFieldOutput" ) ?? 6 ) != 0
			|| entry.TryGetValue( "m_vecOutputMin", out var lo ) && !ParticleLiteral.Vector( lo, out min )
			|| entry.TryGetValue( "m_vecOutputMax", out var hi ) && !ParticleLiteral.Vector( hi, out max )
			|| !ParticleLiteral.Scalar( entry.GetValueOrDefault( "m_fl4NoiseScale" ) ?? 0.1f, out var scale )
			|| !ParticleLiteral.Scalar( entry.GetValueOrDefault( "m_flNoiseAnimationTimeScale" ) ?? 0, out var speed ) ) return null;

		bool additive = entry.GetValueOrDefault( "m_bAdditive" ) is true;
		return go =>
		{
			var op = go.AddComponent<ParticlePositionNoise>();
			op.Minimum = min;
			op.Maximum = max;
			op.Scale = scale;
			op.AnimationSpeed = speed;
			op.Additive = additive;
		};
	}

	protected override void OnEnabled()
	{
		age = 0;
		Effect.OnPreStep += Prepare;
		Effect.OnStep += Apply;
	}

	protected override void OnDisabled()
	{
		Effect.OnPreStep -= Prepare;
		Effect.OnStep -= Apply;
	}

	void Prepare( float delta )
	{
		age += delta;
		step = delta;
	}

	void Apply( Particle p, float life )
	{
		var first = p.Position * Scale;
		first.x += AnimationSpeed * age;
		var second = first + ParticleValueNoise.SecondOffset;
		var third = second + ParticleValueNoise.ThirdOffset;
		var noise = new Vector3( ParticleValueNoise.Sample( first ), ParticleValueNoise.Sample( second ), ParticleValueNoise.Sample( third ) );
		var value = Minimum + noise * (Maximum - Minimum);
		p.Position = Additive ? p.Position + value * step : value;
	}
}
