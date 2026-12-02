namespace Source1;

/// <summary>Uses the PCF's initial simulation window for short-lived effects.</summary>
[Category( "Source 1" )]
public sealed class SourceParticleEffect : ParticleEffect
{
	[Property] public float InitialTimeLimit { get; set; }
	[Property] public float MinimumInitialStep { get; set; }
	[Property] public int MinimumFrames { get; set; }

	int _frames;
	float _age;

	protected override void OnEnabled()
	{
		base.OnEnabled();
		_frames = 0;
		_age = 0;
	}

	protected override float GetSimulationDelta( float delta )
	{
		// Source includes the first simulated frame even when MinimumFrames is zero.
		if ( delta <= 0 || InitialTimeLimit <= 0 || _frames > MinimumFrames ) return delta;
		_frames++;
		if ( _age + delta > InitialTimeLimit )
			delta = System.MathF.Max( MinimumInitialStep, InitialTimeLimit - _age );
		_age += delta;
		return delta;
	}
}
