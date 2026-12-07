using Sandbox;
using Sandbox.UI;
using System;
using System.Collections.Generic;
using System.Linq;
using Unity.Formats;

namespace Unity.Base;

/// <summary>
/// A Unity interface as panels: each rectangle of a prefab a panel placed where the prefab has it, showing
/// the sprite or the text the prefab gives it, so many pixels to each of the prefab's units.
/// </summary>
internal sealed class UnityCanvas( float scale )
{
	public sealed class Element
	{
		public UnityInterface.Node Node;
		public Element Parent;
		public List<Element> Children = [];

		// Where it is in its parent, and its size, in the prefab's units.
		public float Left, Top, Width, Height;

		public Panel Panel, Lettering;
		public bool Shown = true;

		// What it was last given to show, so that the same again costs nothing.
		internal string Said;
		internal Color SaidIn;
		internal UnityAsset Pictured;
		internal Color? Tinted;
		internal byte[] Pixels;
		internal int PixelsWide, PixelsHigh;
		internal UnityFont.Drawn Words;

		public Element this[string path]
		{
			get
			{
				var at = this;
				foreach ( string name in path.Split( '/' ) )
				{
					at = at?.Children.Find( c => c.Node.Name == name );
				}
				return at;
			}
		}
	}

	public float Scale => scale;

	readonly Dictionary<UnityAsset, (byte[] Rgba, int Width, int Height)> pixels = [];
	readonly Dictionary<UnityAsset, UnitySprite.Cut> cuts = [];
	readonly Dictionary<UnityAsset, UnityFont> fonts = [];
	readonly Dictionary<UnityAsset, UnityFont.Look> looks = [];
	readonly Dictionary<UnityAsset, Texture> whole = [];
	readonly List<Texture> made = [];

	UnitySprite.Cut Cut( UnityAsset sprite )
	{
		lock ( cuts )
		{
			if ( cuts.TryGetValue( sprite, out var cut ) ) return cut;
			try
			{
				cut = sprite.ClassId == ClassId.Sprite ? UnitySprite.Pixels( sprite, pixels ) : null;
			}
			catch ( Exception e ) when ( e is System.IO.InvalidDataException or NotSupportedException )
			{
				cut = null;
			}
			return cuts[sprite] = cut;
		}
	}

	/// <summary>
	/// Lays out a prefab's rectangles, and reads the pictures and draws the text they start with. Those
	/// it is told not to show are left out, with all in them. Nothing here touches a panel, so it can be
	/// done away from the main thread.
	/// </summary>
	public Element Lay( UnityInterface.Node node, Func<UnityInterface.Node, bool> shown, Element parent = null, Action<Element> placed = null )
	{
		var element = new Element { Node = node, Parent = parent };
		if ( parent is null ) (element.Width, element.Height) = (node.SizeDelta.x, node.SizeDelta.y);
		else Place( element, parent );
		parent?.Children.Add( element );
		// What the game lays out as it runs has no place in the prefab: whoever shows it gives it one.
		placed?.Invoke( element );

		int width = (int)MathF.Round( element.Width * scale ), height = (int)MathF.Round( element.Height * scale );
		if ( node.Image is { Shown: true, Kind: 1 } sliced && width > 0 && height > 0 && Cut( sliced.Sprite ) is { } cut )
			(element.Pixels, element.PixelsWide, element.PixelsHigh) = (UnityInterface.Stretch( cut, width, height, scale / sliced.Finer, true ), width, height);
		else if ( node.Image is { Shown: true } plain ) Cut( plain.Sprite );
		if ( node.Text is { Shown: true } text )
		{
			element.Words = Draw( text, text.Says, text.Colour, width, height );
			(element.Said, element.SaidIn) = (text.Says, text.Colour);
		}

		foreach ( var child in node.Children )
		{
			if ( shown( child ) ) Lay( child, shown, element, placed );
		}
		// The prefab keeps where its row or column put each part with all of them in it: with some left out
		// here, those left are put in a row or column again as the game would.
		if ( node.Lays is { } group && element.Children.Count < node.Children.Count( c => c.Active ) ) Line( element, group );
		return element;
	}

	// What a row or column of the game's does with parts it doesn't size: one after another, a gap apart,
	// the lot set against its edges, middle or far side as it is aligned, inside its padding.
	static void Line( Element element, UnityInterface.Group group )
	{
		if ( element.Children.Count == 0 || (group.Row ? group.SizesWidth || group.FillsWidth : group.SizesHeight || group.FillsHeight) ) return;
		float along = element.Children.Sum( c => group.Row ? c.Width : c.Height ) + group.Spacing * (element.Children.Count - 1);
		float room = group.Row ? element.Width - group.Left - group.Right : element.Height - group.Top - group.Bottom;
		float across = group.Row ? element.Height - group.Top - group.Bottom : element.Width - group.Left - group.Right;
		// The alignment is one of nine: upper, middle or lower, each left, centre or right.
		float column = group.Aligned % 3 / 2f, line = group.Aligned / 3 / 2f;
		float at = (group.Row ? group.Left : group.Top) + (room - along) * (group.Row ? column : line);
		foreach ( var child in element.Children )
		{
			if ( group.Row ) (child.Left, child.Top) = (at, group.Top + (across - child.Height) * line);
			else (child.Left, child.Top) = (group.Left + (across - child.Width) * column, at);
			at += (group.Row ? child.Width : child.Height) + group.Spacing;
		}
	}

	// A rectangle against its parent's: anchored to a part of it, its pivot so far from that, and so much larger than it.
	static void Place( Element element, Element parent )
	{
		var node = element.Node;
		var within = new Vector2( parent.Width, parent.Height );
		var size = node.SizeDelta + (node.AnchorMax - node.AnchorMin) * within;
		var min = node.AnchorMin * within + (node.AnchorMax - node.AnchorMin) * within * node.Pivot + node.Anchored - node.Pivot * size;
		(element.Left, element.Top, element.Width, element.Height) = (min.x, within.y - min.y - size.y, size.x, size.y);
	}

	UnityFont.Drawn Draw( UnityInterface.Words text, string says, Color colour, int width, int height )
	{
		if ( width <= 0 || height <= 0 || text.Face.ClassId != ClassId.MonoBehaviour || text.Material.ClassId != ClassId.Material ) return null;
		UnityFont font;
		UnityFont.Look look;
		lock ( fonts )
		{
			if ( !fonts.TryGetValue( text.Face, out font ) ) fonts[text.Face] = font = UnityFont.Read( text.Face );
			if ( !looks.TryGetValue( text.Material, out look ) ) looks[text.Material] = look = UnityFont.ReadLook( text.Material );
		}
		return font?.Draw( says, look, colour, text.Size * scale, text.Least * scale, text.Fits, width, height, text.Across, text.Down );
	}

	Texture Made( byte[] rgba, int width, int height )
	{
		var texture = Texture.Create( width, height, ImageFormat.RGBA8888 ).WithName( "unity/interface" ).WithData( rgba ).Finish();
		made.Add( texture );
		return texture;
	}

	/// <summary>
	/// Makes the panels of what was laid out, in a panel.
	/// </summary>
	public void Attach( Element element, Panel parent )
	{
		var panel = element.Panel = new Panel( parent );
		var style = panel.Style;
		style.Position = PositionMode.Absolute;
		style.Left = Length.Pixels( MathF.Round( element.Left * scale ) );
		style.Top = Length.Pixels( MathF.Round( element.Top * scale ) );
		style.Width = Length.Pixels( MathF.Round( element.Width * scale ) );
		style.Height = Length.Pixels( MathF.Round( element.Height * scale ) );
		style.BackgroundRepeat = BackgroundRepeat.NoRepeat;
		style.PointerEvents = PointerEvents.None;
		var node = element.Node;
		if ( node.Alpha < 1 ) style.Opacity = node.Alpha;
		if ( node.Scale.x != 1 || node.Scale.y != 1 || MathF.Abs( node.Turned ) > 0.01f )
		{
			var transform = new PanelTransform();
			transform.AddRotation( 0, 0, -node.Turned );
			transform.AddScale( new Vector3( node.Scale.x, node.Scale.y, 1 ) );
			style.Transform = transform;
			style.TransformOriginX = Length.Percent( node.Pivot.x * 100 );
			style.TransformOriginY = Length.Percent( (1 - node.Pivot.y) * 100 );
		}

		if ( node.Image is { Shown: true } image )
		{
			if ( element.Pixels is not null )
			{
				style.BackgroundImage = Made( element.Pixels, element.PixelsWide, element.PixelsHigh );
				style.BackgroundSizeX = Length.Percent( 100 );
				style.BackgroundSizeY = Length.Percent( 100 );
				style.BackgroundTint = image.Colour;
				element.Pixels = null;
			}
			else if ( image.Sprite.ClassId == ClassId.Sprite ) Picture( element, image.Sprite, image.Colour );
			else if ( image.Sprite.ClassId == 0 && image.Kind != 1 ) style.BackgroundColor = image.Colour;
		}
		if ( element.Words is not null ) Letter( element );
		foreach ( var child in element.Children ) Attach( child, panel );
	}

	/// <summary>
	/// Shows a sprite in a rectangle, whole: stretched to it, or as large as fits it where the prefab
	/// keeps the sprite's shape. No sprite shows nothing.
	/// </summary>
	public void Picture( Element element, UnityAsset sprite, Color? tint = null )
	{
		if ( element?.Panel is not { } panel || (element.Pictured == sprite && element.Tinted == tint) ) return;
		(element.Pictured, element.Tinted) = (sprite, tint);
		var style = panel.Style;
		style.BackgroundColor = null;
		if ( Cut( sprite ) is not { } cut )
		{
			style.BackgroundImage = null;
			return;
		}
		if ( !whole.TryGetValue( sprite, out var texture ) ) whole[sprite] = texture = Made( cut.Rgba, cut.Width, cut.Height );
		float width = MathF.Round( element.Width * scale ), height = MathF.Round( element.Height * scale );
		float fit = element.Node.Image is { KeepsShape: true } ? MathF.Min( width / cut.Width, height / cut.Height ) : 0;
		style.BackgroundImage = texture;
		style.BackgroundSizeX = fit > 0 ? Length.Pixels( cut.Width * fit ) : Length.Percent( 100 );
		style.BackgroundSizeY = fit > 0 ? Length.Pixels( cut.Height * fit ) : Length.Percent( 100 );
		style.BackgroundPositionX = Length.Pixels( fit > 0 ? (width - cut.Width * fit) / 2 : 0 );
		style.BackgroundPositionY = Length.Pixels( fit > 0 ? (height - cut.Height * fit) / 2 : 0 );
		style.BackgroundTint = tint ?? element.Node.Image?.Colour ?? Color.White;
	}

	/// <summary>
	/// Has a rectangle of text say something else, in the colour the prefab gives it or another.
	/// </summary>
	public void Say( Element element, string says, Color? colour = null )
	{
		if ( element?.Panel is null || element.Node.Text is not { } text ) return;
		var inColour = colour ?? text.Colour;
		if ( element.Said == says && element.SaidIn == inColour ) return;
		(element.Said, element.SaidIn) = (says, inColour);
		element.Words = Draw( text, says, inColour, (int)MathF.Round( element.Width * scale ), (int)MathF.Round( element.Height * scale ) );
		Letter( element );
	}

	// Text runs past its rectangle, so it is a panel of its own over it.
	void Letter( Element element )
	{
		if ( element.Words is not { } words ) return;
		if ( element.Lettering is null )
		{
			element.Lettering = new Panel( element.Panel );
			element.Lettering.Style.Position = PositionMode.Absolute;
			element.Lettering.Style.PointerEvents = PointerEvents.None;
			element.Lettering.Style.BackgroundRepeat = BackgroundRepeat.NoRepeat;
			element.Lettering.Style.BackgroundSizeX = Length.Percent( 100 );
			element.Lettering.Style.BackgroundSizeY = Length.Percent( 100 );
		}
		var style = element.Lettering.Style;
		if ( style.BackgroundImage is { } old )
		{
			made.Remove( old );
			old.Dispose();
		}
		style.Left = Length.Pixels( -words.Margin );
		style.Top = Length.Pixels( -words.Margin );
		style.Width = Length.Pixels( words.Width );
		style.Height = Length.Pixels( words.Height );
		style.BackgroundImage = Made( words.Rgba, words.Width, words.Height );
		element.Words = null;
	}

	/// <summary>
	/// Shows or hides a rectangle, with all in it.
	/// </summary>
	public static void Show( Element element, bool shown )
	{
		if ( element?.Panel is not { } panel || element.Shown == shown ) return;
		element.Shown = shown;
		panel.Style.Display = shown ? DisplayMode.Flex : DisplayMode.None;
	}

	/// <summary>
	/// Draws a rectangle, with all in it, without its colours, as the game draws what can't be used.
	/// </summary>
	public static void Grey( Element element, bool grey )
	{
		if ( element?.Panel is not { } panel ) return;
		panel.Style.FilterSaturate = grey ? Length.Percent( 0 ) : null;
	}

	/// <summary>
	/// Shows only so much of a picture from its left, as the game fills a bar: none of it to all of it.
	/// </summary>
	public void Fill( Element element, float amount )
	{
		if ( element?.Panel is not { } panel ) return;
		float width = MathF.Round( element.Width * scale );
		panel.Style.Width = Length.Pixels( MathF.Round( width * Math.Clamp( amount, 0, 1 ) ) );
		panel.Style.BackgroundSizeX = Length.Pixels( width );
		panel.Style.Overflow = OverflowMode.Hidden;
	}

	/// <summary>
	/// Moves a rectangle to another place in its parent, in the prefab's units.
	/// </summary>
	public void Move( Element element, float left, float top )
	{
		if ( element?.Panel is not { } panel ) return;
		(element.Left, element.Top) = (left, top);
		panel.Style.Left = Length.Pixels( MathF.Round( left * scale ) );
		panel.Style.Top = Length.Pixels( MathF.Round( top * scale ) );
	}

	readonly List<Panel> pressed = [];

	/// <summary>
	/// Has a rectangle do something when it is clicked, while the canvas is being pointed at.
	/// </summary>
	public void Pressed( Element element, Action does )
	{
		if ( element?.Panel is not { } panel ) return;
		panel.AddClass( "pressed" );
		panel.AddEventListener( "onclick", does );
		pressed.Add( panel );
	}

	/// <summary>
	/// Whether what can be clicked takes the pointer: while any does, the cursor is free.
	/// </summary>
	public void Pointing( bool pointing )
	{
		foreach ( var panel in pressed ) panel.Style.PointerEvents = pointing ? PointerEvents.All : PointerEvents.None;
	}

	/// <summary>
	/// Text of its own, drawn as a rectangle of the prefab draws its text, placed in a rectangle in the
	/// prefab's units.
	/// </summary>
	public Element Caption( Element parent, UnityInterface.Words like, string says, float left, float top, float width, float height )
	{
		var node = new UnityInterface.Node { Name = "Caption", Active = true, Text = like with { Says = says, Shown = true } };
		var element = new Element { Node = node, Parent = parent, Left = left, Top = top, Width = width, Height = height };
		element.Words = Draw( node.Text, says, node.Text.Colour, (int)MathF.Round( width * scale ), (int)MathF.Round( height * scale ) );
		(element.Said, element.SaidIn) = (says, node.Text.Colour);
		parent.Children.Add( element );
		Attach( element, parent.Panel );
		return element;
	}

	public void Dispose()
	{
		foreach ( var texture in made ) texture.Dispose();
		made.Clear();
		whole.Clear();
	}
}
