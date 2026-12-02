namespace Cyberpunk2077;

/// <summary>
/// The game's hip-fire crosshair: a cyan dot, short ticks above and below it and longer dashes either side, opening up
/// as shots bloom the spread. Measured on a 1080p screen and scaled to the one it's drawn on.
/// </summary>
internal static class WeaponCrosshair
{
	static readonly Color Cyan = new( 0.37f, 0.94f, 0.98f );

	/// <summary>
	/// From the centre to the inner ends of the ticks and dashes, settled and at full bloom.
	/// </summary>
	const float Gap = 110;
	const float BloomGap = 40;

	const float Dot = 3;
	const float Thickness = 3;
	const float TickLength = 10;
	const float DashLength = 36;
	const float Glow = 4;

	/// <param name="bloom">How bloomed the spread is, 0 settled to 1 right after a shot.</param>
	/// <param name="opacity">Fades the crosshair out, as the sights come up.</param>
	public static void Draw( Painter painter, Vector2 center, float bloom, float opacity )
	{
		if ( opacity <= 0 ) return;

		var scale = painter.Bounds.Height / 1080;
		var gap = (Gap + BloomGap * bloom) * scale;
		var tick = TickLength * scale;
		var dash = DashLength * scale;

		using var scope = painter.Scope();
		painter.Opacity *= opacity;
		painter.Stroke = Stroke.None;
		painter.Fill = Cyan;

		Bar( painter, center, Dot, Dot, scale );
		Bar( painter, center - new Vector2( 0, gap + tick / 2 ), Thickness, TickLength, scale );
		Bar( painter, center + new Vector2( 0, gap + tick / 2 ), Thickness, TickLength, scale );
		Bar( painter, center - new Vector2( gap + dash / 2, 0 ), DashLength, Thickness, scale );
		Bar( painter, center + new Vector2( gap + dash / 2, 0 ), DashLength, Thickness, scale );
	}

	/// <summary>
	/// A glowing bar of a size in 1080p pixels, centred on a point and kept on whole pixels so it stays sharp.
	/// </summary>
	static void Bar( Painter painter, Vector2 middle, float width, float height, float scale )
	{
		var size = new Vector2( width, height ) * scale;
		var rect = new Rect( middle - size / 2, size ).SnapToGrid();
		painter.RectShadow( rect, 0, Cyan.WithAlpha( 0.5f ), Glow * scale, 0, Vector2.Zero, false );
		painter.Rect( rect, 0 );
	}
}
