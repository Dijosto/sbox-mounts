namespace RealVirtuality;

/// <summary>
/// A placed object with its own game object, which <see cref="RvWorldStreaming"/> switches on
/// and off with the cell it stands in. Its model isn't loaded until the cell is resident.
/// </summary>
public abstract class RvStreamedProp : Component
{
	[Property] public string StreamModel { get; set; }

	/// <summary>
	/// Whether the streamer has anything to manage for this object.
	/// </summary>
	internal virtual bool IsStreamed => !string.IsNullOrEmpty( StreamModel );

	/// <summary>
	/// The position that decides which cell the object belongs to.
	/// </summary>
	internal virtual Vector3 StreamPosition => WorldPosition;

	bool draw, collide;

	internal void SetVisual( bool value ) => SetResident( draw = value, collide );
	internal void SetSolid( bool value ) => SetResident( draw, collide = value );
	internal void ClearResidency() => SetResident( draw = false, collide = false );

	/// <param name="visible">The cell's visuals are loaded.</param>
	/// <param name="solid">The cell's collision is loaded.</param>
	internal abstract void SetResident( bool visible, bool solid );
}
