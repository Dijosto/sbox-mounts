using Sandbox;
using System;
using System.Collections.Generic;
using System.Linq;

namespace SourceEngine2;

[Hide]
public sealed class ParticleSequence : Component
{
	[RequireComponent] public ParticleEffect Effect { get; set; }
	[Property] public int Min { get; set; }
	[Property] public int Max { get; set; }
	public record struct Choice( int Sequence, float CumulativeWeight );
	[Property] public Choice[] Choices { get; set; }

	// Sheet playback evaluates the ID each tick. A seed selects the same sequence throughout that particle's life.
	internal static ParticleFloat SeededId( int min, int max, Choice[] choices )
	{
		if ( choices is null )
			return min == max ? min : new ParticleFloat( min, MathF.BitDecrement( max + 1f ) );
		if ( choices.Length == 0 ) return 0;
		if ( choices.Length == 1 ) return choices[0].Sequence;

		var frames = new Curve.Frame[choices.Length];
		float start = 0;
		for ( int i = 0; i < choices.Length; i++ )
		{
			frames[i] = new Curve.Frame( start, choices[i].Sequence ) { Mode = Curve.HandleMode.Stepped };
			start = choices[i].CumulativeWeight / choices[^1].CumulativeWeight;
		}
		return new ParticleFloat { Type = ParticleFloat.ValueType.Curve, Evaluation = ParticleFloat.EvaluationType.Seed, CurveA = new Curve( frames ) };
	}

	internal static bool TryReadWeights( object input, out Choice[] choices )
	{
		choices = null;
		if ( input is null or object[] { Length: 0 } ) return true;
		if ( input is not object[] entries ) return false;

		var positive = new List<Choice>( entries.Length );
		float total = 0;
		foreach ( var item in entries )
		{
			if ( item is not Dictionary<string, object> entry || entry.Keys.Any( k => k is not ("m_nSequence" or "m_flRelativeWeight") )
				|| !entry.TryGetValue( "m_flRelativeWeight", out var weightValue ) ) return false;
			int sequence = Convert.ToInt32( entry.GetValueOrDefault( "m_nSequence" ) );
			float weight = Convert.ToSingle( weightValue );
			if ( sequence is < 0 or > 255 || !float.IsFinite( weight ) ) return false;
			if ( weight <= 0 ) continue;
			total += weight;
			if ( !float.IsFinite( total ) ) return false;
			positive.Add( new( sequence, total ) );
		}
		choices = positive.ToArray();
		return true;
	}

	protected override void OnEnabled() => Effect.OnParticleCreated += Initialize;
	protected override void OnDisabled() => Effect.OnParticleCreated -= Initialize;

	void Initialize( Particle particle )
	{
		if ( Choices is null )
		{
			particle.Sequence = Game.Random.Int( Min, Max );
			return;
		}

		particle.Sequence = 0;
		if ( Choices.Length == 0 ) return;
		float sample = Game.Random.Float( Choices[^1].CumulativeWeight );
		foreach ( var choice in Choices )
		{
			particle.Sequence = choice.Sequence;
			if ( sample < choice.CumulativeWeight ) break;
		}
	}
}
