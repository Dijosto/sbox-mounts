using Sandbox;

namespace UnrealEngine4;

/// <summary>
/// Takes a level's reflections again once the level stands. Each capture is first taken as it is made, while
/// the level is still being put together around it: before its lights, its fog and half its walls are there.
/// </summary>
[Title( "Unreal Reflections" ), Category( "Unreal" ), Icon( "flip" )]
public sealed class Reflections : Component
{
	TimeSince started;
	int taken;

	protected override void OnStart() => started = 0;

	protected override void OnUpdate()
	{
		// Once as the level starts, and once more when what it loads late has had time to come in.
		float due = taken switch { 0 => 0.5f, 1 => 5, _ => -1 };
		if ( due < 0 )
		{
			Enabled = false;
			return;
		}
		if ( started < due ) return;
		taken++;
		foreach ( var probe in GameObject.GetComponentsInChildren<EnvmapProbe>() ) probe.Dirty = true;
	}
}
