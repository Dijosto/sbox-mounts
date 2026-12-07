using System;
using System.Collections.Generic;

namespace Unity.Formats;

/// <summary>
/// A Unity interface, as its prefab lays it out: rectangles placed against their parents', each with the
/// picture or the text it shows.
/// </summary>
internal sealed class UnityInterface
{
	public sealed class Node
	{
		public string Name;
		public bool Active;
		public Node Parent;
		public List<Node> Children = [];

		// Where it is against its parent: the part of the parent it is anchored to, how far its pivot is from
		// that, how much larger it is than that, and the point of itself it is placed and turned about.
		public Vector2 AnchorMin, AnchorMax, Anchored, SizeDelta, Pivot;
		public Vector3 Scale = Vector3.One;
		public float Turned;

		public Picture Image;
		public Words Text;
		public Group Lays;
		public float Alpha = 1;
		public bool Masks;

		/// <summary>
		/// The scripts on it, by their classes' names.
		/// </summary>
		public List<string> Scripts = [];

		public string Path => Parent is null ? Name : $"{Parent.Path}/{Name}";

		/// <summary>
		/// The first rectangle of a name in it, itself included, looking through each child's in turn.
		/// </summary>
		public Node Find( string name )
		{
			if ( Name == name ) return this;
			foreach ( var child in Children )
			{
				if ( child.Find( name ) is { } found ) return found;
			}
			return null;
		}
	}

	/// <summary>
	/// A picture: the sprite, the colour over it, and whether it is stretched whole, by its nine parts,
	/// tiled or filled part way.
	/// </summary>
	public sealed record Picture( UnityAsset Sprite, Color Colour, int Kind, bool KeepsShape, float Filled, int FillMethod, bool Shown )
	{
		/// <summary>
		/// How many of the sprite's pixels its corners are drawn a unit across by, over the sprite's own.
		/// </summary>
		public float Finer { get; init; } = 1;
	}

	/// <summary>
	/// Text: what it says, how large, its colour, where it sits in its rectangle, and how small and large
	/// it may be made to fit.
	/// </summary>
	public sealed record Words( string Says, float Size, Color Colour, int Across, int Down, bool Fits, float Least, float Most, int Style, string Font, bool Shown )
	{
		/// <summary>
		/// The font it is drawn from, and the material that says how.
		/// </summary>
		public UnityAsset Face { get; init; }
		public UnityAsset Material { get; init; }
	}

	/// <summary>
	/// How a rectangle lays out its children: in a row or a column, how far apart, and its padding.
	/// </summary>
	public sealed record Group( bool Row, float Spacing, int Left, int Right, int Top, int Bottom, int Aligned, bool SizesWidth, bool SizesHeight, bool FillsWidth, bool FillsHeight );

	public Node Root;

	public static UnityInterface Read( UnityAsset root )
	{
		var hierarchy = UnityHierarchy.FromGameObject( root );
		var nodes = new Node[hierarchy.Nodes.Count];
		for ( int i = 0; i < nodes.Length; i++ )
		{
			var from = hierarchy.Nodes[i];
			var node = nodes[i] = new Node { Name = from.Name, Active = from.Active };
			if ( from.Transform.ClassId == ClassId.RectTransform )
			{
				var placed = from.Transform.Read();
				node.AnchorMin = Vec2( placed, "m_AnchorMin" );
				node.AnchorMax = Vec2( placed, "m_AnchorMax" );
				node.Anchored = Vec2( placed, "m_AnchoredPosition" );
				node.SizeDelta = Vec2( placed, "m_SizeDelta" );
				node.Pivot = Vec2( placed, "m_Pivot" );
				node.Scale = placed.Vec3( "m_LocalScale" );
				var turn = placed.Vec4( "m_LocalRotation" );
				node.Turned = System.MathF.Atan2( 2 * (turn.w * turn.z + turn.x * turn.y), 1 - 2 * (turn.y * turn.y + turn.z * turn.z) ) * 180 / System.MathF.PI;
			}
			foreach ( var component in from.Components )
			{
				if ( component.ClassId == ClassId.CanvasGroup ) node.Alpha = component.Read().Float( "m_Alpha" );
				if ( component.ClassId != ClassId.MonoBehaviour ) continue;
				var data = component.Read();
				bool on = data.Bool( "m_Enabled" );
				string script = component.Resolve( data.Pointer( "m_Script" ) ) is { ClassId: ClassId.MonoScript } named ? named.Read().String( "m_ClassName" ) : null;
				if ( script is not null ) node.Scripts.Add( script );
				if ( data.ContainsKey( "m_Sprite" ) && data.ContainsKey( "m_FillAmount" ) )
				{
					node.Image = new( component.Resolve( data.Pointer( "m_Sprite" ) ), data.Rgba( "m_Color" ), data.Int( "m_Type" ), data.Bool( "m_PreserveAspect" ), data.Float( "m_FillAmount" ), data.Int( "m_FillMethod" ), on ) { Finer = data.Float( "m_PixelsPerUnitMultiplier" ) is > 0 and var finer ? finer : 1 };
				}
				else if ( data.ContainsKey( "m_text" ) && data.ContainsKey( "m_fontSize" ) )
				{
					var font = component.Resolve( data.Pointer( "m_sharedMaterial" ) );
					node.Text = new( data.String( "m_text" ), data.Float( "m_fontSize" ), data.Rgba( "m_fontColor" ), data.Int( "m_HorizontalAlignment" ), data.Int( "m_VerticalAlignment" ),
						data.Bool( "m_enableAutoSizing" ), data.Float( "m_fontSizeMin" ), data.Float( "m_fontSizeMax" ), data.Int( "m_fontStyle" ), font.ClassId != 0 ? font.Read().String( "m_Name" ) : null, on ) { Face = component.Resolve( data.Pointer( "m_fontAsset" ) ), Material = font };
				}
				else if ( on && data.ContainsKey( "m_ChildAlignment" ) && data.ContainsKey( "m_Spacing" ) && data.ContainsKey( "m_ChildControlWidth" ) )
				{
					var padding = data.Struct( "m_Padding" );
					node.Lays = new( script == "HorizontalLayoutGroup", data.Float( "m_Spacing" ), padding.Int( "m_Left" ), padding.Int( "m_Right" ), padding.Int( "m_Top" ), padding.Int( "m_Bottom" ), data.Int( "m_ChildAlignment" ),
						data.Bool( "m_ChildControlWidth" ), data.Bool( "m_ChildControlHeight" ), data.Bool( "m_ChildForceExpandWidth" ), data.Bool( "m_ChildForceExpandHeight" ) );
				}
				else if ( on && data.ContainsKey( "m_ShowMaskGraphic" ) ) node.Masks = true;
			}
		}
		for ( int i = 0; i < nodes.Length; i++ )
		{
			int parent = hierarchy.Nodes[i].Parent;
			if ( parent < 0 ) continue;
			nodes[i].Parent = nodes[parent];
			nodes[parent].Children.Add( nodes[i] );
		}
		return new UnityInterface { Root = nodes.Length > 0 ? nodes[0] : null };
	}

	/// <summary>
	/// A sprite stretched to a size: its corners kept as they are, each of their pixels drawn so many
	/// across, and what is between them stretched. With no corners it is stretched whole.
	/// </summary>
	public static byte[] Stretch( UnitySprite.Cut cut, int width, int height, float corner, bool sliced )
	{
		var pixels = new byte[width * height * 4];
		float left = sliced ? cut.Left : 0, right = sliced ? cut.Right : 0, top = sliced ? cut.Top : 0, bottom = sliced ? cut.Bottom : 0;
		var across = new float[width];
		for ( int x = 0; x < width; x++ ) across[x] = Along( x + 0.5f, width, cut.Width, left * corner, right * corner, left, right ) - 0.5f;
		for ( int y = 0; y < height; y++ )
		{
			float v = Along( y + 0.5f, height, cut.Height, top * corner, bottom * corner, top, bottom ) - 0.5f;
			int y0 = Math.Clamp( (int)MathF.Floor( v ), 0, cut.Height - 1 ), y1 = Math.Min( y0 + 1, cut.Height - 1 );
			float fy = Math.Clamp( v - y0, 0, 1 );
			for ( int x = 0; x < width; x++ )
			{
				float u = across[x];
				int x0 = Math.Clamp( (int)MathF.Floor( u ), 0, cut.Width - 1 ), x1 = Math.Min( x0 + 1, cut.Width - 1 );
				float fx = Math.Clamp( u - x0, 0, 1 );
				int a = (y0 * cut.Width + x0) * 4, b = (y0 * cut.Width + x1) * 4, c = (y1 * cut.Width + x0) * 4, d = (y1 * cut.Width + x1) * 4, to = (y * width + x) * 4;
				// Weighed by how solid each is, so what is clear lends no colour.
				float wa = (1 - fx) * (1 - fy) * cut.Rgba[a + 3], wb = fx * (1 - fy) * cut.Rgba[b + 3], wc = (1 - fx) * fy * cut.Rgba[c + 3], wd = fx * fy * cut.Rgba[d + 3];
				float solid = wa + wb + wc + wd;
				if ( solid <= 0 ) continue;
				for ( int k = 0; k < 3; k++ ) pixels[to + k] = (byte)((cut.Rgba[a + k] * wa + cut.Rgba[b + k] * wb + cut.Rgba[c + k] * wc + cut.Rgba[d + k] * wd) / solid + 0.5f);
				pixels[to + 3] = (byte)(solid + 0.5f);
			}
		}
		return pixels;
	}

	// Where along a sprite a place along what it is stretched to is taken from: its ends as they are, the rest stretched.
	static float Along( float at, float size, float from, float nearEnd, float farEnd, float near, float far )
	{
		if ( nearEnd + farEnd > size )
		{
			float fits = size / (nearEnd + farEnd);
			(nearEnd, farEnd) = (nearEnd * fits, farEnd * fits);
		}
		if ( at < nearEnd ) return at / nearEnd * near;
		if ( at > size - farEnd ) return from - (size - at) / farEnd * far;
		float between = size - nearEnd - farEnd;
		return between <= 0 ? near : near + (at - nearEnd) / between * (from - near - far);
	}

	static Vector2 Vec2( UnityStruct data, string name ) => data.Struct( name ) is { } v ? new( v.Float( "x" ), v.Float( "y" ) ) : default;
}
