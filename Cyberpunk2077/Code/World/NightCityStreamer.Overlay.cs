namespace Cyberpunk2077;

/// <summary>
/// An editor viewport overlay showing how far streaming has got around the camera. Drawn as a gizmo, so it only ever
/// shows in the editor, and only while gizmos are on.
/// </summary>
public sealed partial class NightCityStreamer
{
	/// <summary>
	/// Show streaming progress in the editor viewport.
	/// </summary>
	[Property, Group( "Debug" )]
	public bool ShowOverlay { get; set; } = true;

	protected override void DrawGizmos()
	{
		if ( !ShowOverlay || !Scene.IsEditor ) return;

		var built = 0;
		var reading = 0;
		foreach ( var sector in _sectors.Values )
		{
			if ( sector.Built ) built++;
			else if ( !sector.IsRead ) reading++;
		}

		var queued = Math.Max( 0, _queue.Count - _nextQueued );
		var camera = _gameCamera;
		var lines = new[]
		{
			"World Streaming",
			$"{built:N0} sectors built, {_sectors.Count - built:N0} loading, {queued:N0} queued",
			$"{reading:N0} reading, {_leaving.Count:N0} unloading",
			$"{_models?.Count ?? 0:N0} models, {_mount?.Textures.Count ?? 0:N0} textures in use",
			$"Main thread {_lastFrameMs:F1} / {FrameBudget:0} ms",
			$"Camera {camera.x:N0}, {camera.y:N0}, {camera.z:N0} m",
		};

		var viewport = Gizmo.Camera.Size;
		var panel = new Rect( viewport.x - 336, 16, 320, 20 + lines.Length * 19 );
		Gizmo.Draw.ScreenRect( panel, new Color( 0.07f, 0.075f, 0.09f, 0.9f ), new Vector4( 8 ) );

		for ( var i = 0; i < lines.Length; i++ )
		{
			Gizmo.Draw.Color = i == 0 ? Color.White : new Color( 1, 1, 1, 0.75f );
			Gizmo.Draw.ScreenText( lines[i], new Vector2( panel.Left + 12, panel.Top + 10 + i * 19 ), "Roboto", 13, TextFlag.LeftTop );
		}
	}
}
