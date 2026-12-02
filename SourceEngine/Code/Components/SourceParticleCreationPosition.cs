namespace Source1;

/// <summary>Positions new particles along the authored path according to when they were emitted.</summary>
[Category( "Source 1" )]
public sealed class SourceParticleCreationPosition : SourceParticleInitializer
{
	[Property] public ParticleEmitter Emitter { get; set; }
	[Property] public float StartTime { get; set; }
	[Property] public Vector2 InputRange { get; set; }
	[Property] public Vector3 Start { get; set; }
	[Property] public Vector3 End { get; set; }
	[Property] public bool LocalSpace { get; set; }
	[Property] public Vector2 ActiveTime { get; set; } = new( -1, -1 );

	internal override void Initialize( Particle particle )
	{
		if ( !Emitter.IsValid() ) return;
		var time = StartTime + (Emitter.IsBursting ? 0 : Emitter.Delta * Emitter.EvaluatedDuration);
		if ( ActiveTime.x != -1 && ActiveTime.y != -1 && (time < ActiveTime.x || time >= ActiveTime.y) ) return;
		var t = SourceParticleMath.RemapClamped( time, InputRange.x, InputRange.y, 0, 1 );
		var offset = Vector3.Lerp( Start, End, t );
		particle.StartPosition = particle.Position = WorldPosition + (LocalSpace ? WorldRotation * offset : offset);
		particle.Velocity = Vector3.Zero;
	}
}
