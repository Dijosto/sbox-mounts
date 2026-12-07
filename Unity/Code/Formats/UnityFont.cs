using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace Unity.Formats;

/// <summary>
/// A TextMesh Pro font: a texture holding, for each glyph, how far each of its pixels is from the glyph's
/// edge, and where each glyph sits on its line. Text is drawn from it at any size, with the outline and
/// the shadow under it that a material asks for.
/// </summary>
internal sealed class UnityFont
{
	public readonly record struct Glyph( float BearingX, float BearingY, float Advance, int X, int Y, int Width, int Height, float Scale );

	/// <summary>
	/// How a material draws a font: the colours of its face, its outline and what lies under it, how wide
	/// the outline is and how far the face is swollen, and where what lies under it is, all in the shader's
	/// own measures.
	/// </summary>
	public sealed record Look( Color Face, Color Outline, float OutlineWidth, float Dilate, bool Underlaid, Color Underlay, float UnderlayX, float UnderlayY,
		float UnderlayDilate, float UnderlaySoftness, float RatioA, float RatioC, float GradientScale );

	/// <summary>
	/// Drawn text: its pixels, four bytes each and top row first, and how far it was let run past each
	/// side of the box it was drawn for.
	/// </summary>
	public sealed record Drawn( byte[] Rgba, int Width, int Height, int Margin );

	public float PointSize, Ascent, Descent, LineHeight;
	public int Padding, Width, Height;
	public byte[] Atlas;
	public Dictionary<int, Glyph> Glyphs = [];

	public static UnityFont Read( UnityAsset asset )
	{
		var data = asset.Read();
		var face = data.Struct( "m_FaceInfo" );
		var font = new UnityFont
		{
			PointSize = Math.Max( face.Float( "m_PointSize" ), 1 ),
			Ascent = face.Float( "m_AscentLine" ),
			Descent = face.Float( "m_DescentLine" ),
			LineHeight = face.Float( "m_LineHeight" ),
			Padding = data.Int( "m_AtlasPadding" )
		};
		var textures = data.Array( "m_AtlasTextures" );
		if ( textures.Length == 0 || asset.Resolve( ((UnityStruct)textures[0]).AsPointer() ) is not { ClassId: ClassId.Texture2D } texture ) return null;
		var pixels = UnityTexture.Pixels( texture );
		(font.Width, font.Height) = (pixels.Width, pixels.Height);
		font.Atlas = new byte[pixels.Width * pixels.Height];
		for ( int i = 0; i < font.Atlas.Length; i++ ) font.Atlas[i] = pixels.Rgba[i * 4 + 3];

		var glyphs = new Dictionary<int, Glyph>();
		foreach ( UnityStruct glyph in data.Array( "m_GlyphTable" ) )
		{
			if ( glyph.Int( "m_AtlasIndex" ) != 0 ) continue;
			var metrics = glyph.Struct( "m_Metrics" );
			var rect = glyph.Struct( "m_GlyphRect" );
			glyphs[glyph.Int( "m_Index" )] = new( metrics.Float( "m_HorizontalBearingX" ), metrics.Float( "m_HorizontalBearingY" ), metrics.Float( "m_HorizontalAdvance" ),
				rect.Int( "m_X" ), rect.Int( "m_Y" ), rect.Int( "m_Width" ), rect.Int( "m_Height" ), glyph.Float( "m_Scale" ) is > 0 and var scale ? scale : 1 );
		}
		foreach ( UnityStruct character in data.Array( "m_CharacterTable" ) )
			if ( glyphs.TryGetValue( character.Int( "m_GlyphIndex" ), out var glyph ) ) font.Glyphs[character.Int( "m_Unicode" )] = glyph;
		return font;
	}

	public static Look ReadLook( UnityAsset material )
	{
		var data = material.Read();
		var properties = data.Struct( "m_SavedProperties" );
		var floats = new Dictionary<string, float>();
		var colours = new Dictionary<string, Color>();
		foreach ( UnityStruct entry in properties.Array( "m_Floats" ) ) floats[entry.String( "first" )] = entry.Float( "second" );
		foreach ( UnityStruct entry in properties.Array( "m_Colors" ) ) colours[entry.String( "first" )] = entry.Rgba( "second" );
		bool outlined = false, underlaid = false;
		foreach ( var keyword in data.Array( "m_ValidKeywords" ) )
		{
			outlined |= keyword as string == "OUTLINE_ON";
			underlaid |= keyword as string == "UNDERLAY_ON";
		}
		if ( data.String( "m_ShaderKeywords" ) is { } keywords )
		{
			outlined |= keywords.Contains( "OUTLINE_ON" );
			underlaid |= keywords.Contains( "UNDERLAY_ON" );
		}
		float Of( string name, float otherwise ) => floats.TryGetValue( name, out float value ) ? value : otherwise;
		return new( colours.TryGetValue( "_FaceColor", out var face ) ? face : Color.White, colours.TryGetValue( "_OutlineColor", out var outline ) ? outline : Color.Black,
			outlined ? Of( "_OutlineWidth", 0 ) : 0, Of( "_FaceDilate", 0 ), underlaid, colours.TryGetValue( "_UnderlayColor", out var under ) ? under : Color.Black,
			Of( "_UnderlayOffsetX", 0 ), Of( "_UnderlayOffsetY", 0 ), Of( "_UnderlayDilate", 0 ), Of( "_UnderlaySoftness", 0 ), Of( "_ScaleRatioA", 1 ), Of( "_ScaleRatioC", 1 ), Of( "_GradientScale", 0 ) );
	}

	// How much smaller text is tried, a step at a time, to fit its box; and how far past its box text may
	// run, as a share of its size.
	const float Shrinks = 0.94f, Runs = 0.35f;

	static readonly Regex Tags = new( "<[^<>]*>" );

	float Advance( string text, float scale )
	{
		float width = 0;
		foreach ( char c in text ) width += Glyphs.TryGetValue( c, out var glyph ) ? glyph.Advance * glyph.Scale * scale : 0;
		return width;
	}

	List<string> Wrap( string text, float scale, float within, out bool fits )
	{
		var lines = new List<string>();
		fits = true;
		foreach ( string paragraph in text.Split( '\n' ) )
		{
			string line = "";
			foreach ( string word in paragraph.Split( ' ' ) )
			{
				string longer = line.Length == 0 ? word : $"{line} {word}";
				if ( line.Length > 0 && Advance( longer, scale ) > within )
				{
					lines.Add( line );
					line = word;
				}
				else line = longer;
				fits &= Advance( word, scale ) <= within;
			}
			lines.Add( line );
		}
		return lines;
	}

	/// <summary>
	/// Draws text for a box, all in pixels: as large as asked, or, where it is to fit, the largest size
	/// down to the least at which it does. Across is 1 for the left, 2 the middle and 4 the right; down is
	/// 256 for the top, 512 the middle and 1024 the bottom.
	/// </summary>
	public Drawn Draw( string text, Look look, Color colour, float size, float least, bool fits, int boxWidth, int boxHeight, int across, int down )
	{
		text = Tags.Replace( text ?? "", "" ).TrimEnd( '\n', ' ' );
		float gradient = look.GradientScale > 0 ? look.GradientScale : Padding + 1;
		List<string> lines;
		float scale;
		while ( true )
		{
			scale = size / PointSize;
			lines = Wrap( text, scale, boxWidth, out bool whole );
			float tall = (lines.Count - 1) * LineHeight * scale + (Ascent - Descent) * scale;
			if ( !fits || size <= least || (whole && tall <= boxHeight + 1) ) break;
			size = MathF.Max( size * Shrinks, least );
		}

		int margin = (int)MathF.Ceiling( size * Runs );
		int width = boxWidth + margin * 2, height = boxHeight + margin * 2;
		var face = new float[width * height];
		var under = look.Underlaid ? new float[width * height] : null;
		float block = (lines.Count - 1) * LineHeight * scale + (Ascent - Descent) * scale;
		float top = down switch { 256 => 0, 1024 => boxHeight - block, _ => (boxHeight - block) / 2 };
		// What lies under the text is the text again, moved: the shader's up is the picture's down.
		float underX = look.UnderlayX * look.RatioC * gradient * scale, underY = -look.UnderlayY * look.RatioC * gradient * scale;
		for ( int l = 0; l < lines.Count; l++ )
		{
			float wide = Advance( lines[l], scale );
			float pen = margin + across switch { 1 or 8 => 0, 4 => boxWidth - wide, _ => (boxWidth - wide) / 2 };
			float baseline = margin + top + Ascent * scale + l * LineHeight * scale;
			foreach ( char c in lines[l] )
			{
				if ( !Glyphs.TryGetValue( c, out var glyph ) ) continue;
				float by = scale * glyph.Scale;
				if ( glyph.Width > 0 && glyph.Height > 0 )
				{
					float left = pen + (glyph.BearingX - Padding) * by, above = baseline - (glyph.BearingY + Padding) * by;
					Stamp( face, width, height, glyph, left, above, by );
					if ( under is not null ) Stamp( under, width, height, glyph, left + underX, above + underY, by );
				}
				pen += glyph.Advance * by;
			}
		}

		// Each pixel is as far inside a glyph as the nearest glyph has it: the face from an edge moved out
		// by the outline's half width, the outline as far outside the edge again.
		float sharp = MathF.Max( gradient * scale, 1 );
		float weight = look.Dilate * look.RatioA * 0.5f, outline = look.OutlineWidth * look.RatioA * 0.5f;
		float underEdge = 0.5f - look.UnderlayDilate * look.RatioC * 0.5f, underSharp = sharp / (1 + look.UnderlaySoftness * look.RatioC * sharp);
		var faceColour = look.Face * colour;
		var pixels = new byte[width * height * 4];
		for ( int i = 0; i < face.Length; i++ )
		{
			float d = face[i];
			float covered = Math.Clamp( (d - (0.5f - weight - outline)) * sharp + 0.5f, 0, 1 );
			float inside = outline > 0 ? Math.Clamp( (d - (0.5f - weight + outline)) * sharp + 0.5f, 0, 1 ) : 1;
			float r = look.Outline.r + (faceColour.r - look.Outline.r) * inside, g = look.Outline.g + (faceColour.g - look.Outline.g) * inside, b = look.Outline.b + (faceColour.b - look.Outline.b) * inside;
			float alpha = covered * (look.Outline.a + (faceColour.a - look.Outline.a) * inside) * (outline > 0 ? colour.a : 1);
			if ( under is not null )
			{
				float beneath = Math.Clamp( (under[i] - underEdge) * underSharp + 0.5f, 0, 1 ) * look.Underlay.a * colour.a * (1 - alpha);
				float both = alpha + beneath;
				if ( both > 0 )
				{
					r = (r * alpha + look.Underlay.r * beneath) / both;
					g = (g * alpha + look.Underlay.g * beneath) / both;
					b = (b * alpha + look.Underlay.b * beneath) / both;
				}
				alpha = both;
			}
			if ( alpha <= 0 ) continue;
			pixels[i * 4] = (byte)(Math.Clamp( r, 0, 1 ) * 255 + 0.5f);
			pixels[i * 4 + 1] = (byte)(Math.Clamp( g, 0, 1 ) * 255 + 0.5f);
			pixels[i * 4 + 2] = (byte)(Math.Clamp( b, 0, 1 ) * 255 + 0.5f);
			pixels[i * 4 + 3] = (byte)(Math.Clamp( alpha, 0, 1 ) * 255 + 0.5f);
		}
		return new( pixels, width, height, margin );
	}

	// Puts a glyph, with the padding about it, where it is drawn: each pixel keeps the most any glyph has it inside.
	void Stamp( float[] into, int width, int height, Glyph glyph, float left, float top, float scale )
	{
		int fromX = glyph.X - Padding, fromY = Height - (glyph.Y + glyph.Height) - Padding;
		int cellWidth = glyph.Width + Padding * 2, cellHeight = glyph.Height + Padding * 2;
		int x0 = Math.Max( (int)MathF.Floor( left ), 0 ), y0 = Math.Max( (int)MathF.Floor( top ), 0 );
		int x1 = Math.Min( (int)MathF.Ceiling( left + cellWidth * scale ), width ), y1 = Math.Min( (int)MathF.Ceiling( top + cellHeight * scale ), height );
		for ( int y = y0; y < y1; y++ )
		{
			float v = (y + 0.5f - top) / scale - 0.5f;
			int vy = (int)MathF.Floor( v );
			float fy = v - vy;
			for ( int x = x0; x < x1; x++ )
			{
				float u = (x + 0.5f - left) / scale - 0.5f;
				int ux = (int)MathF.Floor( u );
				float fx = u - ux;
				float d = (At( fromX, fromY, cellWidth, cellHeight, ux, vy ) * (1 - fx) + At( fromX, fromY, cellWidth, cellHeight, ux + 1, vy ) * fx) * (1 - fy)
					+ (At( fromX, fromY, cellWidth, cellHeight, ux, vy + 1 ) * (1 - fx) + At( fromX, fromY, cellWidth, cellHeight, ux + 1, vy + 1 ) * fx) * fy;
				int at = y * width + x;
				if ( d > into[at] ) into[at] = d;
			}
		}
	}

	float At( int fromX, int fromY, int cellWidth, int cellHeight, int x, int y )
	{
		if ( x < 0 || y < 0 || x >= cellWidth || y >= cellHeight ) return 0;
		x += fromX;
		y += fromY;
		return x < 0 || y < 0 || x >= Width || y >= Height ? 0 : Atlas[y * Width + x] / 255f;
	}
}
