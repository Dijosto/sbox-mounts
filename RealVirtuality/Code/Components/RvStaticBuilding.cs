namespace RealVirtuality;

/// <summary>
/// Streams the intact building model and its static collision independently.
/// </summary>
[Alias( "RealVirtuality.RvStructureBreak" )]
public sealed class RvStaticBuilding : RvStreamedProp
{
	ModelRenderer renderer;
	ModelCollider collider;

	internal override void SetResident( bool visible, bool solid )
	{
		if ( visible && !renderer.IsValid() )
		{
			renderer = GameObject.GetComponent<ModelRenderer>( true ) ?? GameObject.AddComponent<ModelRenderer>( false );
			renderer.Model = Model.Load( StreamModel );
		}
		if ( renderer.IsValid() )
			renderer.Enabled = visible;

		if ( solid && !collider.IsValid() )
		{
			collider = GameObject.GetComponent<ModelCollider>( true ) ?? GameObject.AddComponent<ModelCollider>( false );
			collider.Static = true;
			collider.Model = renderer.IsValid() ? renderer.Model : Model.Load( StreamModel );
		}
		if ( collider.IsValid() )
			collider.Enabled = solid;
	}
}
