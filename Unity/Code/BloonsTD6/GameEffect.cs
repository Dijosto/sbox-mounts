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

	// What is held: one of each kind for each thing that shows it, moved along while it is shown again.
	static readonly System.Collections.Generic.Dictionary<(System.Guid, string), GameEffect> held = [];
	(System.Guid, string)? holding;
	Vector3 size;

	/// <summary>
	/// Holds an effect one thing shows over and over, as a beam's end or a beam itself: the one it already
	/// shows is moved there and kept on for the time again, rather than another started. A beam is drawn
	/// from one place to the other, so many times its own length; anything else stands at the far place.
	/// </summary>
	public static void Hold( System.Guid owner, string guid, Vector3 from, Vector3 to, float lifespan, float scale, bool drawn )
	{
		var key = (owner, (drawn ? "drawn " : "shown ") + guid);
		if ( !held.TryGetValue( key, out var timed ) || !timed.IsValid() )
		{
			if ( Make( guid, null ) is not { } effect ) return;
			timed = effect.AddComponent<GameEffect>();
			timed.size = effect.WorldScale * (!drawn && scale > 0 ? scale : 1);
			timed.holding = key;
			held[key] = timed;
		}
		var go = timed.GameObject;
		var facing = (to - from).IsNearZeroLength ? go.WorldRotation : Rotation.LookAt( to - from );
		if ( drawn )
		{
			// The picture lies about its middle.
			go.WorldPosition = (from + to) / 2;
			go.WorldScale = timed.size * new Vector3( scale, 1, 1 );
		}
		else go.WorldPosition = to;
		go.WorldRotation = facing;
		timed.lasts = lifespan > 0 ? lifespan : Unsaid;
		timed.shown = 0;
	}

	protected override void OnDestroy()
	{
		if ( holding is { } key && held.TryGetValue( key, out var now ) && now == this ) held.Remove( key );
	}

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
	/// Whether the effect the game's data names by a GUID is a picture the game turns to its camera.
	/// </summary>
	public static bool IsPicture( string guid ) => BloonsTD6Mount.Mounted is { } mount && BloonsTD6Mount.AssetOf( guid ) is { } path && mount.IsPicture( path );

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
