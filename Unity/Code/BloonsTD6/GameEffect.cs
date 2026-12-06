using Sandbox;

namespace Unity.BloonsTD6;

/// <summary>
/// One of the game's effects, shown where something happened and taken away when it is over.
/// </summary>
internal sealed class GameEffect : Component
{
	// How long one is shown that doesn't say, nor end by itself.
	const float Unsaid = 2;

	// Many bloons are hit at once: only so many effects start in a frame.
	const int MostAtOnce = 8;
	static float frame;
	static int started;

	float lasts;
	TimeSince shown;

	/// <summary>
	/// Shows the effect the game's data names by a GUID, for a time, or for as long as it plays if none is given.
	/// </summary>
	public static void Show( string guid, Vector3 at, Rotation facing, float lifespan, float scale )
	{
		float now = Time.Now;
		if ( now != frame ) (frame, started) = (now, 0);
		if ( ++started > MostAtOnce || Make( guid, null ) is not { } effect ) return;

		effect.WorldPosition = at;
		effect.WorldRotation = facing;
		if ( scale > 0 ) effect.WorldScale *= scale;
		float own = BloonsTD6Mount.Mounted.EffectLength( BloonsTD6Mount.AssetOf( guid ) );
		var timed = effect.AddComponent<GameEffect>();
		timed.lasts = lifespan > 0 ? lifespan : own > 0 ? own : Unsaid;
		timed.shown = 0;
	}

	/// <summary>
	/// Makes the effect the game's data names by a GUID, to stay with what it is put under.
	/// </summary>
	public static GameObject Make( string guid, GameObject parent )
	{
		if ( Application.IsHeadless || BloonsTD6Mount.Mounted is not { } mount || BloonsTD6Mount.AssetOf( guid ) is not { } path ) return null;
		if ( (parent?.Scene ?? Game.ActiveScene) is not { } scene ) return null;
		using ( scene.Push() ) return mount.CreateEffect( path, parent );
	}

	protected override void OnUpdate()
	{
		if ( shown > lasts ) GameObject.Destroy();
	}
}
