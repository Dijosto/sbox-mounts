using Sandbox;

namespace UnrealEngine2.Postal2.Weapons;

public sealed class ProjectileFlightSound : Component
{
	[Property] public SoundFile Sample { get; set; }
	[Property] public float Interval { get; set; }
	[Property] public float Pitch { get; set; } = 1;
	TimeUntil next;

	protected override void OnUpdate()
	{
		if ( Application.IsDedicatedServer || next > 0 || Sample is null ) return;
		next = Interval;
		var sound = Sound.PlayFile( Sample, 1, Pitch );
		if ( !sound.IsValid() ) return;
		sound.Position = WorldPosition;
		sound.Parent = GameObject;
		sound.LocalTransform = global::Transform.Zero;
		sound.FollowParent = true;
	}
}
