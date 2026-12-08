using Sandbox;

namespace SourceEngine2;

[Hide]
public sealed class ParticleLocalVelocity : Component
{
	[RequireComponent] public ParticleEffect Effect { get; set; }
	[Property] public int ControlPoint { get; set; }
	[Property] public Vector3 Minimum { get; set; }
	[Property] public Vector3 Maximum { get; set; }

	internal static void Add( GameObject go, Vector3 minimum, Vector3 maximum, int controlPoint = 0 )
	{
		if ( minimum == Vector3.Zero && maximum == Vector3.Zero ) return;
		var velocity = go.AddComponent<ParticleLocalVelocity>();
		velocity.ControlPoint = controlPoint;
		velocity.Minimum = minimum;
		velocity.Maximum = maximum;
	}

	ParticleControlPoints inputs;

	protected override void OnEnabled()
	{
		inputs = Components.GetInAncestorsOrSelf<ParticleControlPoints>();
		Effect.OnParticleCreated += Initialize;
	}
	protected override void OnDisabled() => Effect.OnParticleCreated -= Initialize;

	void Initialize( Particle particle )
	{
		var velocity = Minimum;
		if ( Minimum != Maximum )
			velocity += (Maximum - Minimum) * new Vector3( Game.Random.Float(), Game.Random.Float(), Game.Random.Float() );
		var axes = inputs?.Find( ControlPoint )?.Orientation ?? (ControlPoint == 0 ? WorldRotation : Rotation.Identity);
		particle.Velocity += axes * velocity;
	}
}
