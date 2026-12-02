namespace Cyberpunk2077;

/// <summary>
/// An editor viewport overlay showing how far streaming has got around the camera. Drawn as a gizmo, so it only ever
/// shows in the editor, and only while gizmos are on.
/// </summary>
public sealed partial class NightCityStreamer
{
	/// <summary>
	/// Show streaming progress and statistics in the editor viewport.
	/// </summary>
	[Property, Group( "Debug" )]
	public bool ShowOverlay { get; set; } = true;

	const float OverlayWidth = 320;
	const float OverlayMargin = 16;
	const float OverlayPadding = 14;
	const float RowHeight = 19;
	const float SizeBarWidth = 140;

	static readonly Color PanelColor = new( 0.07f, 0.075f, 0.09f, 0.9f );
	static readonly Color PanelBorderColor = new( 1, 1, 1, 0.08f );
	static readonly Color TitleColor = new( 1, 1, 1, 0.95f );
	static readonly Color LabelColor = new( 1, 1, 1, 0.55f );
	static readonly Color ValueColor = new( 1, 1, 1, 0.9f );
	static readonly Color TrackColor = new( 1, 1, 1, 0.1f );
	static readonly Color StreamingColor = new( 0.27f, 0.6f, 1f );
	static readonly Color DoneColor = new( 0.3f, 0.8f, 0.45f );
	static readonly Color PausedColor = new( 1f, 0.7f, 0.25f );

	/// <summary>
	/// Sectors of one grid size: built, and wanted (built, loading or queued).
	/// </summary>
	sealed class SizeProgress
	{
		public int Built;
		public int Wanted;
	}

	protected override void DrawGizmos()
	{
		if ( !ShowOverlay || !Scene.IsEditor ) return;

		var built = 0;
		var reading = 0;
		var waiting = 0;
		var probes = 0;
		var sizes = new SortedDictionary<float, SizeProgress>();

		foreach ( var sector in _sectors.Values )
		{
			var size = SizeOf( sizes, sector.Sector.Size );
			size.Wanted++;
			probes += sector.Probes.Count;

			if ( sector.Built ) { built++; size.Built++; }
			else if ( !sector.IsRead ) reading++;
			else waiting++;
		}

		var queued = Math.Max( 0, _queue.Count - _nextQueued );
		for ( var i = _nextQueued; i < _queue.Count; i++ )
			SizeOf( sizes, _queue[i].Sector.Size ).Wanted++;

		var wanted = _sectors.Count + queued;
		var progress = wanted == 0 ? 1 : built / (float)wanted;

		var (status, statusColor) = _mount is not { IsMounted: true } ? ("Mount not loaded", PausedColor)
			: Game.IsPlaying ? ("Paused while playing", PausedColor)
			: reading + waiting + queued > 0 ? ("Streaming", StreamingColor)
			: ("Up to date", DoneColor);

		// Rows: progress caption and bar, four sector states, the size breakdown and its heading, six details
		var rows = 2 + 4 + 1 + sizes.Count + 6;
		var height = OverlayPadding * 2 + 26 + rows * RowHeight + 3 * 8;
		var viewport = Gizmo.Camera.Size;
		var panel = new Rect( viewport.x - OverlayWidth - OverlayMargin, OverlayMargin, OverlayWidth, height );

		Gizmo.Draw.ScreenRect( panel, PanelColor, new Vector4( 8 ), PanelBorderColor, new Vector4( 1 ) );

		var left = panel.Left + OverlayPadding;
		var right = panel.Right - OverlayPadding;
		var y = panel.Top + OverlayPadding;

		// Title and status
		Text( "World Streaming", new Vector2( left, y ), TitleColor, 15 );
		var pill = new Rect( right - 132, y - 1, 132, 20 );
		Gizmo.Draw.ScreenRect( pill, statusColor.WithAlpha( 0.18f ), new Vector4( 10 ) );
		Text( status, new Vector2( pill.Center.x, y + 2 ), statusColor, 12, TextFlag.CenterTop );
		y += 26;

		// Overall progress
		Text( $"{built:N0} of {wanted:N0} sectors built", new Vector2( left, y ), ValueColor, 13 );
		Text( $"{progress * 100:F0}%", new Vector2( right, y ), ValueColor, 13, TextFlag.RightTop );
		y += RowHeight + 2;
		Bar( new Rect( left, y, right - left, 8 ), progress, statusColor );
		y += RowHeight - 2 + 8;

		Row( "Reading", reading, ref y, left, right );
		Row( "Waiting to build", waiting, ref y, left, right );
		Row( "Queued", queued, ref y, left, right );
		Row( "Unloading", _leaving.Count, ref y, left, right );
		y += 8;

		// Per grid size: the 64 m detail levels stream in last, the coarse levels hold the skyline and terrain
		Text( "BY GRID SIZE", new Vector2( left, y ), LabelColor, 11 );
		y += RowHeight;
		foreach ( var (size, counts) in sizes )
		{
			Text( size >= 1000 ? $"{size / 1000:0.#} km" : $"{size:0} m", new Vector2( left, y ), LabelColor, 13 );
			Bar( new Rect( left + 64, y + 5, SizeBarWidth, 6 ), counts.Wanted == 0 ? 1 : counts.Built / (float)counts.Wanted, counts.Built == counts.Wanted ? DoneColor : StreamingColor );
			Text( $"{counts.Built:N0} / {counts.Wanted:N0}", new Vector2( right, y ), ValueColor, 13, TextFlag.RightTop );
			y += RowHeight;
		}
		y += 8;

		var camera = RedSpace.ToGame( _camera );
		Row( "Objects drawn", $"{_visibleCount:N0} of {_objectCount:N0}", ref y, left, right );
		Row( "Models in use", _models?.Count ?? 0, ref y, left, right );
		Row( "Textures in use", _mount?.Textures.Count ?? 0, ref y, left, right );
		Row( "Reflection probes", $"{probes:N0}, captured in Play", ref y, left, right );
		Row( "Main thread", $"{_lastFrameMs:F1} / {FrameBudget:0} ms", ref y, left, right );
		Row( "Camera", $"{camera.x:N0}, {camera.y:N0}, {camera.z:N0} m", ref y, left, right );
	}

	static SizeProgress SizeOf( SortedDictionary<float, SizeProgress> sizes, float size )
	{
		if ( !sizes.TryGetValue( size, out var progress ) )
			sizes[size] = progress = new SizeProgress();

		return progress;
	}

	static void Row( string label, int value, ref float y, float left, float right ) => Row( label, $"{value:N0}", ref y, left, right );

	static void Row( string label, string value, ref float y, float left, float right )
	{
		Text( label, new Vector2( left, y ), LabelColor, 13 );
		Text( value, new Vector2( right, y ), ValueColor, 13, TextFlag.RightTop );
		y += RowHeight;
	}

	static void Bar( Rect rect, float fraction, Color color )
	{
		var radius = new Vector4( rect.Height * 0.5f );
		Gizmo.Draw.ScreenRect( rect, TrackColor, radius );

		var fill = rect.Width * Math.Clamp( fraction, 0, 1 );
		if ( fill >= 1 )
			Gizmo.Draw.ScreenRect( new Rect( rect.Left, rect.Top, fill, rect.Height ), color, radius );
	}

	static void Text( string text, Vector2 position, Color color, float size, TextFlag flags = TextFlag.LeftTop )
	{
		Gizmo.Draw.Color = color;
		Gizmo.Draw.ScreenText( text, position, "Roboto", size, flags );
	}
}
