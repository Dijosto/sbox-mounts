using Cyberpunk2077.Red;

namespace Cyberpunk2077;

/// <summary>
/// The rooms behind a window, the game's window_parallax_interior: what
/// <c>shaders/cyberpunk2077_interior.shader</c> draws through the pane. Rooms tile the facade, each a box textured
/// with a picture of a room taken from in front of it. Lengths are in meters, as the game gives them.
/// </summary>
internal sealed record InteriorDescription
{
	/// <summary>
	/// The atlas of room pictures. Colour is a room in its own light; alpha is how brightly its lamps light each part
	/// of it, which is what's left of it at night.
	/// </summary>
	public RedResourceRef Rooms;

	/// <summary>
	/// Things standing in the rooms, on a plane part way in, cut out by alpha. Laid out like <see cref="Rooms"/>.
	/// Null for none.
	/// </summary>
	public RedResourceRef Furniture;

	/// <summary>
	/// Blinds just behind the pane, by alpha. Laid out like <see cref="Rooms"/>. Null for none.
	/// </summary>
	public RedResourceRef Curtains;

	/// <summary>
	/// Grime on the pane, by alpha, once across each room. Null for none.
	/// </summary>
	public RedResourceRef Glass;

	/// <summary>
	/// A map of the city tinting every window of a district. Null for none.
	/// </summary>
	public RedResourceRef Districts;

	public bool RoomsSrgb = true;
	public bool FurnitureSrgb = true;
	public bool CurtainsSrgb = true;
	public bool GlassSrgb = true;
	public bool DistrictsSrgb = true;

	/// <summary>
	/// A room's width, height and depth.
	/// </summary>
	public Vector3 RoomSize;

	/// <summary>
	/// Where the rooms start, in rooms across (x) and up (y); then how far each floor's rooms vary in width, in
	/// meters (z), and in where they start, in rooms (w).
	/// </summary>
	public Vector4 Layout;

	/// <summary>
	/// The atlas's columns and rows of pictures.
	/// </summary>
	public Vector2 Pictures = Vector2.One;

	/// <summary>
	/// The perspective the pictures were taken with: how deep the room is against how far off the camera stood (x),
	/// and the size its back wall has in the picture, 1 being the whole of it (y).
	/// </summary>
	public Vector2 Perspective = new( 1, 0.5f );

	/// <summary>
	/// How near the furniture's plane is to the pane: the reciprocal of its distance in meters.
	/// </summary>
	public float FurnitureNearness = 1;

	/// <summary>
	/// The blinds: how near their plane is, as <see cref="FurnitureNearness"/> (x); how far down a blind comes at
	/// most, 1 being the whole window (y); how much that varies from room to room (z); and how much of a room's light
	/// a blind stops (w).
	/// </summary>
	public Vector4 Blinds = new( 4, 0.4f, 0.5f, 0.9f );

	/// <summary>
	/// The colour and strength of the rooms' light at night.
	/// </summary>
	public Vector3 Emission;

	/// <summary>
	/// The share of rooms left dark at night (x), and how far the others' colour temperature varies (y).
	/// </summary>
	public Vector2 Lights;

	/// <summary>
	/// Every texture the built material samples.
	/// </summary>
	public IEnumerable<RedResourceRef> Textures()
	{
		RedResourceRef[] maps = [Rooms, Furniture, Curtains, Glass, Districts];
		foreach ( var map in maps )
			if ( map is not null ) yield return map;
	}
}
