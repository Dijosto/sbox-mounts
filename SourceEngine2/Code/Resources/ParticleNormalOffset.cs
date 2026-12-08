using Sandbox;

namespace SourceEngine2;

[Hide]
public sealed class ParticleNormalOffset : ParticlePositionOffset
{
	[Property] public ParticleVector3? Initial { get; set; }
	[Property] public Vector3 DefaultNormal { get; set; } = Vector3.Up;
	[Property] public bool Normalize { get; set; }

	protected override void Initialize( Particle particle )
	{
		var normal = particle.Get<Vector3>( "SourceEngine2.Normal" );
		if ( Initial is { } initial ) normal = initial.Evaluate( particle, 4893 );
		else if ( normal == Vector3.Zero ) normal = DefaultNormal;
		normal += OffsetRotation * Offset.Evaluate( particle, 3809 );
		particle.Set( "SourceEngine2.Normal", Normalize ? normal.Normal : normal );
	}
}
