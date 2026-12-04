using Sandbox;
using System.Linq;

namespace UnrealEngine2.Postal2.Weapons;

public sealed class FluidPuddle : Component
{
	[Property] public GameObject SpritePrefab { get; set; }
	[Property] public GameObject RipplePrefab { get; set; }
	[Property] public float InitialRadius { get; set; }
	[Property] public float MaximumRadius { get; set; }
	[Sync( SyncFlags.FromHost )] internal float Radius { get; private set; }
	[Sync( SyncFlags.FromHost )] bool fading { get; set; }
	[Sync( SyncFlags.FromHost )] Vector3? rippleOffset { get; set; }
	TimeUntil stopRipples;
	GameObject ripples;
	ParticleEmitter[] rippleEmitters;
	int feeders;
	TimeUntil expiry;
	ParticleEffect surface;
	ParticleEmitter emitter;

	void UpdateRipples()
	{
		if ( rippleOffset is { } offset )
		{
			if ( !ripples.IsValid() )
			{
				ripples = RipplePrefab.Clone( global::Transform.Zero, GameObject );
				rippleEmitters = ripples.GetComponentsInChildren<ParticleEmitter>().ToArray();
				// The feeder replaces each layer's start offset with the point of contact.
				foreach ( var layer in rippleEmitters ) layer.LocalPosition = Vector3.Zero;
			}
			ripples.LocalPosition = offset;
		}
		else if ( ripples.IsValid() )
		{
			foreach ( var layer in rippleEmitters ) layer.Enabled = false;
			var tail = ripples.AddComponent<TemporaryEffect>();
			tail.DestroyAfterSeconds = 2;
			tail.WaitForChildEffects = false;
			ripples = null;
			rippleEmitters = null;
		}
	}

	internal bool Contains( Vector3 point ) => !fading && System.MathF.Abs( point.z - WorldPosition.z ) < 10 * Units.InchesPerUnit
		&& point.Distance( WorldPosition ) <= (Radius + 30) * Units.InchesPerUnit;

	internal void Attach()
	{
		feeders++;
		if ( Radius == 0 ) Radius = InitialRadius;
	}

	internal void Feed( Vector3 point, float quantity )
	{
		Radius = System.MathF.Min( MaximumRadius, Radius + quantity * ((MaximumRadius - Radius) / MaximumRadius + 0.2f) );
		if ( RipplePrefab is null ) return;
		rippleOffset = (point - WorldPosition).WithZ( 5 * Units.InchesPerUnit );
		stopRipples = 0.5f;
	}

	internal void Detach()
	{
		if ( --feeders == 0 ) expiry = Radius < 50 ? 0 : (Radius / 12).Clamp( 10, 30 );
	}

	protected override void OnUpdate()
	{
		if ( Networking.IsHost && feeders == 0 && expiry <= 0 )
		{
			if ( fading ) { GameObject.Destroy(); return; }
			fading = true;
			expiry = 1;
		}
		if ( Networking.IsHost && stopRipples <= 0 ) rippleOffset = null;
		if ( Application.IsDedicatedServer ) return;
		UpdateRipples();
		if ( !surface.IsValid() )
		{
			if ( fading ) return;
			var sprite = SpritePrefab.Clone( global::Transform.Zero, GameObject );
			surface = sprite.GetComponentInChildren<ParticleEffect>();
			emitter = sprite.GetComponentInChildren<ParticleEmitter>();
		}
		surface.InitialScale = new( Radius * Units.InchesPerUnit, (Radius + 1) * Units.InchesPerUnit );
		emitter.Enabled = !fading;
	}
}
