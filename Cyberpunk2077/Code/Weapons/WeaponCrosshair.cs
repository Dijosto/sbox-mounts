namespace Cyberpunk2077;

/// <summary>
/// The game's hip-fire crosshair: a pale cyan dot, short ticks above and below it and longer dashes either side, each
/// with a soft glow and a slight shadow down and to the right, opening up as shots bloom the spread. Measured from the
/// game at 1080p and scaled to the screen it's drawn on.
/// </summary>
internal static class WeaponCrosshair
{
	static readonly Color Cyan = new( 0.6f, 0.91f, 0.93f );
	static readonly Color Glow = Cyan.WithAlpha( 0.6f );
	static readonly Color Shadow = new( 0, 0.2f, 0.22f, 0.9f );

	/// <summary>
	/// From the centre to the inner ends of the ticks and dashes, settled; the dashes sit a little further out.
	/// </summary>
	const float TickGap = 113;
	const float DashGap = 118;

	/// <summary>
	/// How much further out they sit right after a shot.
	/// </summary>
	const float BloomGap = 40;

	const float Dot = 4;
	const float TickWidth = 3;
	const float TickLength = 8;
	const float DashLength = 32;
	const float DashThickness = 4;

	const float GlowBlur = 5;
	const float ShadowBlur = 1.5f;
	const float ShadowOffset = 2;

	/// <param name="bloom">How bloomed the spread is, 0 settled to 1 right after a shot.</param>
	/// <param name="opacity">Fades the crosshair out, as the sights come up.</param>
	public static void Draw( Painter painter, Vector2 center, float bloom, float opacity )
	{
		if ( opacity <= 0 ) return;

		var scale = painter.Bounds.Height / 1080;
		var tick = TickGap + BloomGap * bloom + TickLength / 2;
		var dash = DashGap + BloomGap * bloom + DashLength / 2;

		Span<Rect> bars =
		[
			Bar( center, 0, 0, Dot, Dot, scale ),
			Bar( center, 0, -tick, TickWidth, TickLength, scale ),
			Bar( center, 0, tick, TickWidth, TickLength, scale ),
			Bar( center, -dash, 0, DashLength, DashThickness, scale ),
			Bar( center, dash, 0, DashLength, DashThickness, scale ),
		];

		using var scope = painter.Scope();
		painter.Opacity *= opacity;
		painter.Stroke = Stroke.None;

		// Shadows and glows under every bar first, so neither covers a neighbour's core. The bars' ends are round.
		foreach ( var bar in bars )
			painter.RectShadow( bar, Round( bar ), Shadow, ShadowBlur * scale, 0, Vector2.One * ShadowOffset * scale, false );

		foreach ( var bar in bars )
			painter.RectShadow( bar, Round( bar ), Glow, GlowBlur * scale, 0, Vector2.Zero, false );

		painter.Fill = Cyan;
		foreach ( var bar in bars )
			painter.Rect( bar, Round( bar ) );
	}

	static float Round( Rect bar ) => MathF.Min( bar.Width, bar.Height ) / 2;

	/// <summary>
	/// A bar of a size in 1080p pixels, centred that far from the crosshair's centre and kept on whole pixels so it
	/// stays sharp.
	/// </summary>
	static Rect Bar( Vector2 center, float x, float y, float width, float height, float scale )
	{
		var size = new Vector2( width, height ) * scale;
		return new Rect( center + new Vector2( x, y ) * scale - size / 2, size ).SnapToGrid();
	}
}
