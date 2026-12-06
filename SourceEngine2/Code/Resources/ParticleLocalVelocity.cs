using Sandbox;

namespace SourceEngine2;

[Hide]
public sealed class ParticleLocalVelocity : Component
{
	[RequireComponent] public ParticleEffect Effect { get; set; }
	[Property] public Vector3 Minimum { get; set; }
	[Property] public Vector3 Maximum { get; set; }

	internal static void Add( GameObject go, Vector3 minimum, Vector3 maximum )
	{
		if ( minimum == Vector3.Zero && maximum == Vector3.Zero ) return;
		var velocity = go.AddComponent<ParticleLocalVelocity>();
		velocity.Minimum = minimum;
		velocity.Maximum = maximum;
	}

	protected override void OnEnabled() => Effect.OnParticleCreated += Initialize;
	protected override void OnDisabled() => Effect.OnParticleCreated -= Initialize;

	void Initialize( Particle particle )
	{
		var velocity = Minimum;
		if ( Minimum != Maximum )
			velocity += (Maximum - Minimum) * new Vector3( Game.Random.Float(), Game.Random.Float(), Game.Random.Float() );
		particle.Velocity += WorldRotation * velocity;
	}
}
