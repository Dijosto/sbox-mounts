using Sandbox;

namespace UnrealEngine2.Postal2.Weapons;

public sealed class FluidPuddle : Component
{
	[Property] public GameObject SpritePrefab { get; set; }
	[Property] public float InitialRadius { get; set; }
	[Property] public float MaximumRadius { get; set; }
	[Sync( SyncFlags.FromHost )] internal float Radius { get; private set; }
	[Sync( SyncFlags.FromHost )] bool fading { get; set; }
	int feeders;
	TimeUntil expiry;
	ParticleEffect surface;
	ParticleEmitter emitter;

	internal bool Contains( Vector3 point ) => !fading && System.MathF.Abs( point.z - WorldPosition.z ) < 10 * Units.InchesPerUnit
		&& point.Distance( WorldPosition ) <= (Radius + 30) * Units.InchesPerUnit;

	internal void Attach()
	{
		feeders++;
		if ( Radius == 0 ) Radius = InitialRadius;
	}

	internal void Feed( float quantity ) => Radius = System.MathF.Min( MaximumRadius, Radius + quantity * ((MaximumRadius - Radius) / MaximumRadius + 0.2f) );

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
		if ( Application.IsDedicatedServer ) return;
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
