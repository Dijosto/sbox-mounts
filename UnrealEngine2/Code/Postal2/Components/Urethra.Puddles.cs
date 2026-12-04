using Sandbox;

namespace UnrealEngine2.Postal2.Weapons;

public sealed partial class Urethra
{
	[Property] public GameObject PuddlePrefab { get; set; }
	[Property] public float PuddleRate { get; set; }
	[Property] public float PuddleDelay { get; set; }
	[Property] public float ContactRadius { get; set; }
	FluidPuddle puddle;
	Vector3? contact;
	TimeUntil formation;

	void UpdatePuddle( SceneTraceResult hit, Vector3 velocity, bool burning )
	{
		if ( burning || !hit.Hit || hit.Normal.z < 0.99999f || hit.Body?.BodyType != PhysicsBodyType.Static )
		{
			ReleasePuddle();
			return;
		}
		var point = hit.HitPosition;
		if ( puddle.IsValid() && puddle.Contains( point ) )
		{
			puddle.Feed( point, PuddleRate * Time.Delta );
			return;
		}
		if ( puddle.IsValid() ) ReleasePuddle();
		const float still = 0.1f * Units.InchesPerUnit;
		if ( System.MathF.Abs( velocity.x ) > still || System.MathF.Abs( velocity.y ) > still || System.MathF.Abs( velocity.z ) > still )
		{
			contact = null;
			return;
		}
		if ( contact is not { } origin || origin.Distance( point ) >= ContactRadius )
		{
			contact = point;
			formation = PuddleDelay;
			return;
		}
		if ( formation > 0 ) return;
		contact = null;
		foreach ( var existing in Scene.GetAllComponents<FluidPuddle>() )
		{
			if ( !existing.Contains( point ) ) continue;
			puddle = existing;
			puddle.Attach();
			return;
		}
		puddle = PuddlePrefab.Clone( point ).GetComponent<FluidPuddle>();
		puddle.Attach();
		puddle.GameObject.NetworkSpawn();
	}

	void ReleasePuddle()
	{
		if ( puddle.IsValid() ) puddle.Detach();
		puddle = null;
		contact = null;
	}
}
