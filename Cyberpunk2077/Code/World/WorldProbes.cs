using Cyberpunk2077.Red;

namespace Cyberpunk2077;

/// <summary>
/// Places engine reflection probes where the game has worldReflectionProbeNodes. The game's own probe data is a
/// G-buffer cube it relights at runtime, so instead each probe is captured once by the engine, from the streamed city.
/// </summary>
/// <remarks>
/// The node's scale is the box's half extents in meters. edgeScale is the share of the box at full strength, the rest
/// fading out; captureOffset moves the capture point within the box, in the node's local space. Global probes
/// (globalProbe, a grid covering the whole map) have no box: they're the outdoor fallback wherever no local probe is.
/// </remarks>
internal static class WorldProbes
{
	/// <summary>
	/// The game's probes are 128 pixels a side too.
	/// </summary>
	const EnvmapProbe.CubemapResolution Resolution = EnvmapProbe.CubemapResolution.Small;

	/// <summary>
	/// How far a capture sees, in meters, without a far clip of its own.
	/// </summary>
	const float DefaultFarClip = 300;

	/// <summary>
	/// Feathering per faded share of the box, as the engine imports Source 2's cubemap_feathering.
	/// </summary>
	const float FeatherScale = 8;

	/// <summary>
	/// A global probe reaches this share of its streaming distance in every direction, overlapping its neighbours.
	/// </summary>
	const float GlobalReach = 0.5f;
	const float GlobalFeathering = 4;
	const float DefaultGlobalStreamingDistance = 1024;

	/// <summary>
	/// Create a probe, disabled: enabling it captures it.
	/// </summary>
	public static EnvmapProbe Create( GameObject parent, ProbePlacement placement )
	{
		var node = placement.Probe;
		var transform = placement.Transform;
		var capture = RedSpace.Direction( Vector( node.Object( "captureOffset" ), Vector3.Zero ) ) * RedSpace.MetersToInches;

		var go = new GameObject( parent, false, node.String( "debugName" ) ?? "Reflection Probe" )
		{
			WorldPosition = transform.Position + transform.Rotation * capture,
			WorldRotation = transform.Rotation,
		};

		var global = node.Bool( "globalProbe" );
		var extents = global
			? Vector3.One * node.Float( "streamingDistance", DefaultGlobalStreamingDistance ) * GlobalReach * RedSpace.MetersToInches
			: transform.Scale.Abs() * RedSpace.MetersToInches;
		var fade = 1 - Average( Vector( node.Object( "edgeScale" ), Vector3.One ) );

		var probe = go.AddComponent<EnvmapProbe>();
		probe.Mode = EnvmapProbe.EnvmapProbeMode.Realtime;
		probe.UpdateStrategy = EnvmapProbe.CubemapDynamicUpdate.OnEnabled;
		// Captured once, a probe sees only what lights shine on directly: the game's probes carry its GI, and without
		// it rooms lit by a few lamps come out nearly black, darkening everything they light. A few more captures in
		// the frames after the first let each see its own and its neighbours' light bounce around the room.
		probe.MultiBounce = true;
		probe.Resolution = Resolution;
		probe.Projection = SceneCubemap.ProjectionMode.Box;
		probe.Bounds = new BBox( -extents - capture, extents - capture );
		probe.Feathering = global ? GlobalFeathering : Math.Clamp( fade * FeatherScale, 0, 32 );

		// Local probes always win over the global grid where both cover a spot
		probe.Priority = global ? 0 : (int)Math.Clamp( node.Integer( "priority" ) + 1, 1, 100 );
		probe.ZNear = 4;
		probe.ZFar = node.Float( "farClipDistance", DefaultFarClip ) * RedSpace.MetersToInches;

		return probe;
	}

	static Vector3 Vector( RedObject value, Vector3 fallback ) => value is null
		? fallback
		: new Vector3( value.Float( "X", fallback.x ), value.Float( "Y", fallback.y ), value.Float( "Z", fallback.z ) );

	static float Average( Vector3 value ) => (value.x + value.y + value.z) / 3;
}
