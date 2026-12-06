using Sandbox;
using Sandbox.Animation;
using System.Linq;

namespace UnrealEngine2.Postal2.Npcs;

public sealed class PawnFluidStream : Component, Component.IAnimationEvent
{
	internal record struct Settings( string Effect, string Splash, float Speed, float Lift, float Variance, int Samples, float Interval, Weapons.PuddleSetup Puddle = null );

	[Property] public Weapons.PuddleFeeder Pools { get; set; }
	[Property] public bool GroundMarking { get; set; }
	[Property] public SkinnedModelRenderer Renderer { get; set; }
	[Property] public GameObject Prefab { get; set; }
	[Property] public GameObject SplashPrefab { get; set; }
	[Property] public int Samples { get; set; }
	[Property] public Vector3 Acceleration { get; set; }
	[Property] public float Interval { get; set; }
	[Property] public float Speed { get; set; }
	[Property] public float Lift { get; set; }
	[Property] public float Variance { get; set; }

	MountedPawn splashed;
	GameObject stream;
	ParticleEffect[] layers;
	Weapons.FluidArc arc;
	readonly Weapons.FluidSplash splash = new();

	void Component.IAnimationEvent.OnAnimationEvent( AnimationEvent data )
	{
		if ( data is not Base.AnimationNotify notify ) return;
		if ( notify.Name == (GroundMarking ? "Notify_PissStop" : "Notify_StopPuking") ) Stop();
		else if ( notify.Name == (GroundMarking ? "Notify_PissStart" : "Notify_StartPuking") && arc is null && Mouth( out var mouth ) )
		{
			if ( !Application.IsDedicatedServer )
			{
				stream = Prefab.Clone( mouth.Position );
				layers = stream.GetComponentsInChildren<ParticleEffect>().ToArray();
			}
			arc = new( Samples, mouth.Position );
		}
	}

	bool Mouth( out Transform mouth )
	{
		mouth = default;
		return Renderer.IsValid() && Renderer.TryGetBoneTransform( Renderer.Model.Bones.GetBone( GroundMarking ? "Bip01 pelvis" : "lower_lip" ), out mouth );
	}

	protected override void OnUpdate()
	{
		if ( arc is null ) return;
		if ( Mouth( out var mouth ) ) UpdateStream( mouth );
		else Stop();
	}

	void UpdateStream( Transform mouth )
	{
		var velocity = (GroundMarking ? -mouth.Rotation.Forward : mouth.Rotation.Right) * Speed + Vector3.Up * Lift;
		var trace = Scene.Trace.IgnoreGameObjectHierarchy( GameObject.Parent ).WithoutTags( "trigger" );
		var hit = arc.Trace( trace, mouth.Position, velocity, Acceleration, Interval, Time.Delta );
		if ( Networking.IsHost )
		{
			var pawn = hit.GameObject?.GetComponentInParent<MountedPawn>();
			if ( pawn.IsValid() && pawn != splashed )
			{
				if ( GroundMarking ) pawn.Splashed( GameObject.Parent );
				else pawn.HitByVomit( GameObject.Parent );
			}
			splashed = pawn;
			if ( GroundMarking )
			{
				if ( hit.GameObject?.GetComponentInParent<FoodPickup>() is { } food ) food.Tainted = true;
				Pools.Pour( hit, Vector3.Zero, pawn.IsValid() && pawn.Burning.IsValid() );
			}
		}
		if ( !stream.IsValid() ) return;
		stream.WorldPosition = mouth.Position;
		Weapons.FluidPour.SetVelocity( layers, velocity, Variance );
		splash.Update( SplashPrefab, hit, 40 * Units.InchesPerUnit );
	}

	internal void Stop()
	{
		Pools?.ReleasePuddle();
		splash.Stop();
		arc = null;
		splashed = null;
		if ( !stream.IsValid() ) return;
		foreach ( var emitter in stream.GetComponentsInChildren<ParticleEmitter>() ) emitter.Enabled = false;
		stream.GetOrAddComponent<TemporaryEffect>();
		stream = null;
		layers = null;
	}

	protected override void OnDisabled() => Stop();
}
