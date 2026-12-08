using Sandbox;

namespace SourceEngine2;

[Hide]
public sealed class ParticleEmitterPlacement : Component
{
	[RequireComponent] public ParticleEffect Effect { get; set; }
	[Property] public GameObject Origin { get; set; }
	[Property] public int ControlPoint { get; set; }

	ParticleControlPoints inputs;

	protected override void OnEnabled()
	{
		inputs = Components.GetInAncestorsOrSelf<ParticleControlPoints>();
		Effect.OnPreStep += Place;
	}

	protected override void OnDisabled() => Effect.OnPreStep -= Place;

	void Place( float delta )
	{
		var point = inputs?.Find( ControlPoint );
		Origin.WorldPosition = point?.Value ?? Vector3.Zero;
		Origin.WorldRotation = point?.Orientation ?? Rotation.Identity;
	}
}
