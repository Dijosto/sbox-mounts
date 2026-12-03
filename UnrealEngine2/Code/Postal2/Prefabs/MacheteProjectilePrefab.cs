using Sandbox;

namespace UnrealEngine2.Postal2.Weapons;

internal sealed class MacheteProjectilePrefab( string model, string wake, string sound, float interval, ThrownMachete.FlightSettings settings, ThrownMachete.HitSettings impact )
	: Base.WorldModelPrefab( $"models/{model}.vmdl", null )
{
	protected override void Configure( GameObject root, ModelRenderer renderer )
	{
		root.NetworkMode = NetworkMode.Object;
		var blade = root.AddComponent<ThrownMachete>();
		blade.Flight = settings;
		blade.Impact = impact;
		GameObject.GetPrefab( $"mount://{Host.Ident}/{wake}" ).Clone( Transform.Zero, root ).NetworkMode = NetworkMode.Snapshot;
		var flight = root.AddComponent<ProjectileFlightSound>();
		flight.Sample = SoundFile.Load( $"mount://{Host.Ident}/sounds/{sound}.vsnd" );
		flight.Interval = interval;
	}
}
